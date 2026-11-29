using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VocalB1.Setup;

public sealed class SetupOptions
{
    public bool AllUsers { get; set; } = true;
    public string InstallDir { get; set; } = DefaultDir(allUsers: true);
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool AutoStartOnBoot { get; set; } = false;
    public bool LaunchAfterInstall { get; set; } = true;
    public bool UninstallMode { get; set; } = false;
    public bool KeepUserDataOnUninstall { get; set; } = true;
    public bool AutoRunOnStartup { get; set; } = false;

    public static string DefaultDir(bool allUsers) => allUsers
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VocalB1-beta")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "VocalB1-beta");
}

public sealed class RemotePackageInfo
{
    public string AssetName { get; init; } = "vocalb1-beta-win-x64.zip";
    public string DownloadUrl { get; init; } = string.Empty;
    public string ShaSumsUrl { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
}

public static class SetupService
{
    private const string RepoOwner = "Luo-Jacob";
    private const string RepoName = "VocalB1-beta";
    private const string ReleaseTag = "VocalB1-beta";
    private const string ZipAssetName = "vocalb1-beta-win-x64.zip";
    private const string AppDisplayName = "VocalB1-beta";
    private const string UninstallRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VocalB1-beta";
    private const string RunRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("VocalB1-beta-Setup/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool NeedsElevation(string installDir, bool allUsers)
    {
        if (allUsers) return !IsAdministrator();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if ((!string.IsNullOrEmpty(pf) && installDir.StartsWith(pf, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(pfx86) && installDir.StartsWith(pfx86, StringComparison.OrdinalIgnoreCase)))
        {
            return !IsAdministrator();
        }
        return false;
    }

    public static SetupOptions ParseArgs(string[] args)
    {
        var opts = new SetupOptions();
        var exeName = Path.GetFileName(Environment.ProcessPath ?? string.Empty);
        if (string.Equals(exeName, "Uninstall.exe", StringComparison.OrdinalIgnoreCase))
            opts.UninstallMode = true;

        // If previously installed in HKLM or HKCU, detect previous location
        if (TryReadExistingInstall(out var prevDir, out var prevAllUsers))
        {
            opts.AllUsers = prevAllUsers;
            opts.InstallDir = prevDir;
        }

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--uninstall": opts.UninstallMode = true; break;
                case "--all-users":
                    opts.AllUsers = true;
                    opts.InstallDir = SetupOptions.DefaultDir(true);
                    break;
                case "--per-user":
                    opts.AllUsers = false;
                    opts.InstallDir = SetupOptions.DefaultDir(false);
                    break;
                case "--dir" when i + 1 < args.Length:
                    opts.InstallDir = args[++i];
                    break;
                case "--desktop": opts.CreateDesktopShortcut = true; break;
                case "--no-desktop": opts.CreateDesktopShortcut = false; break;
                case "--startmenu": opts.CreateStartMenuShortcut = true; break;
                case "--no-startmenu": opts.CreateStartMenuShortcut = false; break;
                case "--startup": opts.AutoStartOnBoot = true; break;
                case "--no-startup": opts.AutoStartOnBoot = false; break;
                case "--launch": opts.LaunchAfterInstall = true; break;
                case "--no-launch": opts.LaunchAfterInstall = false; break;
                case "--autorun": opts.AutoRunOnStartup = true; break;
                case "--wipe-user-data": opts.KeepUserDataOnUninstall = false; break;
            }
        }
        return opts;
    }

    public static string BuildCliArgs(SetupOptions opts, bool autoRun)
    {
        var list = new List<string>
        {
            opts.UninstallMode ? "--uninstall" : (opts.AllUsers ? "--all-users" : "--per-user"),
            $"--dir \"{opts.InstallDir}\"",
            opts.CreateDesktopShortcut ? "--desktop" : "--no-desktop",
            opts.CreateStartMenuShortcut ? "--startmenu" : "--no-startmenu",
            opts.AutoStartOnBoot ? "--startup" : "--no-startup",
            opts.LaunchAfterInstall ? "--launch" : "--no-launch",
        };
        if (!opts.KeepUserDataOnUninstall) list.Add("--wipe-user-data");
        if (autoRun) list.Add("--autorun");
        return string.Join(" ", list);
    }

    public static bool TryRelaunchElevated(SetupOptions opts)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            return false;

        try
        {
            Process.Start(new ProcessStartInfo(exePath, BuildCliArgs(opts, autoRun: true))
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadExistingInstall(out string installDir, out bool allUsers)
    {
        foreach (var scope in new[] { (Hive: RegistryHive.LocalMachine, All: true), (Hive: RegistryHive.CurrentUser, All: false) })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(scope.Hive, RegistryView.Registry64);
                using var sub = baseKey.OpenSubKey(UninstallRegPath);
                var loc = sub?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(loc))
                {
                    installDir = loc;
                    allUsers = scope.All;
                    return true;
                }
            }
            catch { }
        }
        installDir = string.Empty;
        allUsers = true;
        return false;
    }

    public static async Task<RemotePackageInfo> FetchLatestPackageInfoAsync(CancellationToken ct = default)
    {
        var info = await TryApiAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/tags/{ReleaseTag}", ct)
            ?? await TryApiAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest", ct)
            ?? await TryHtmlScrapeAsync(ct);

        if (info is null || string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("无法从 GitHub 获取最新 VocalB1-beta 安装包，请检查网络连接。");

        return info;
    }

    private static async Task<RemotePackageInfo?> TryApiAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("assets", out var assets)) return null;

            string dl = string.Empty, shaUrl = string.Empty, assetName = ZipAssetName;
            long size = 0;
            DateTimeOffset updated = DateTimeOffset.MinValue;
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? string.Empty;
                var browserUrl = a.GetProperty("browser_download_url").GetString() ?? string.Empty;
                if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    shaUrl = browserUrl;
                }
                else if (name.Equals(ZipAssetName, StringComparison.OrdinalIgnoreCase) ||
                         (string.IsNullOrEmpty(dl) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                {
                    assetName = name;
                    dl = browserUrl;
                    if (a.TryGetProperty("size", out var sz)) size = sz.GetInt64();
                    if (a.TryGetProperty("updated_at", out var ua) && DateTimeOffset.TryParse(ua.GetString(), out var dto))
                        updated = dto.ToUniversalTime();
                }
            }

            return string.IsNullOrWhiteSpace(dl)
                ? null
                : new RemotePackageInfo { AssetName = assetName, DownloadUrl = dl, ShaSumsUrl = shaUrl, SizeBytes = size, UpdatedAtUtc = updated };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<RemotePackageInfo?> TryHtmlScrapeAsync(CancellationToken ct)
    {
        try
        {
            var url = $"https://github.com/{RepoOwner}/{RepoName}/releases/expanded_assets/{ReleaseTag}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.Clear();
            req.Headers.Accept.ParseAdd("text/html");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            var mZip = Regex.Match(html, $@"href=""([^""]*?/releases/download/[^""]*?{Regex.Escape(ZipAssetName)})""", RegexOptions.IgnoreCase);
            if (!mZip.Success)
                mZip = Regex.Match(html, @"href=""([^""]*?/releases/download/[^""]*?\.zip)""", RegexOptions.IgnoreCase);
            if (!mZip.Success) return null;

            var dl = mZip.Groups[1].Value;
            if (dl.StartsWith('/')) dl = "https://github.com" + dl;

            var shaUrl = string.Empty;
            var mSha = Regex.Match(html, @"href=""([^""]*?/releases/download/[^""]*?SHA256SUMS\.txt)""", RegexOptions.IgnoreCase);
            if (mSha.Success)
            {
                shaUrl = mSha.Groups[1].Value;
                if (shaUrl.StartsWith('/')) shaUrl = "https://github.com" + shaUrl;
            }

            var updated = DateTimeOffset.MinValue;
            var mTime = Regex.Match(html, @"<relative-time[^>]*datetime=""([^""]+)""", RegexOptions.IgnoreCase);
            if (mTime.Success && DateTimeOffset.TryParse(mTime.Groups[1].Value, out var dto))
                updated = dto.ToUniversalTime();

            return new RemotePackageInfo { AssetName = Path.GetFileName(dl), DownloadUrl = dl, ShaSumsUrl = shaUrl, UpdatedAtUtc = updated };
        }
        catch
        {
            return null;
        }
    }

    public static async Task InstallAsync(
        SetupOptions opts,
        RemotePackageInfo pkg,
        IProgress<(int Percent, string Status)> progress,
        CancellationToken ct = default)
    {
        KillRunningApp();

        var tempDir = Path.Combine(Path.GetTempPath(), $"VocalB1_Setup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var zipPath = Path.Combine(tempDir, pkg.AssetName);
            progress.Report((2, "正在从 GitHub 下载最新 VocalB1-beta 安装包…"));

            using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
            {
                dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("VocalB1-beta-Setup/1.0");
                using var resp = await dlClient.GetAsync(pkg.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? pkg.SizeBytes;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(zipPath);
                var buf = new byte[81920];
                long readTotal = 0;
                while (true)
                {
                    var n = await src.ReadAsync(buf, ct).ConfigureAwait(false);
                    if (n <= 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    readTotal += n;
                    if (total > 0)
                    {
                        var pct = (int)Math.Clamp(5 + readTotal * 70L / total, 5, 75);
                        progress.Report((pct, $"正在下载最新安装包… {readTotal / 1048576.0:0.1} / {total / 1048576.0:0.1} MB"));
                    }
                }
            }

            progress.Report((78, "正在校验安装包完整性 (SHA256)…"));
            if (!string.IsNullOrWhiteSpace(pkg.ShaSumsUrl))
            {
                string actualHash;
                using (var sha = SHA256.Create())
                await using (var fs = File.OpenRead(zipPath))
                    actualHash = Convert.ToHexString(await sha.ComputeHashAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();

                try
                {
                    var sums = await Http.GetStringAsync(pkg.ShaSumsUrl, ct).ConfigureAwait(false);
                    var m = Regex.Match(sums, $@"([0-9a-fA-F]{{64}})\s+\*?{Regex.Escape(pkg.AssetName)}");
                    if (m.Success && !string.Equals(m.Groups[1].Value, actualHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("安装包 SHA256 校验失败，请重试。");
                }
                catch (InvalidDataException) { throw; }
                catch { }
            }

            progress.Report((82, $"正在解压并安装至 {opts.InstallDir}…"));
            var extractDir = Path.Combine(tempDir, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            var exeFound = Directory.GetFiles(extractDir, "VocalB1.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidDataException("下载的压缩包内未找到 VocalB1.exe。");
            var payloadDir = Path.GetDirectoryName(exeFound)!;

            Directory.CreateDirectory(opts.InstallDir);
            CopyDirectory(payloadDir, opts.InstallDir);

            // Install Uninstaller as <InstallDir>\Uninstall.exe
            var selfExe = Environment.ProcessPath;
            var uninstallExe = Path.Combine(opts.InstallDir, "Uninstall.exe");
            if (!string.IsNullOrEmpty(selfExe) && File.Exists(selfExe) && !string.Equals(selfExe, uninstallExe, StringComparison.OrdinalIgnoreCase))
                File.Copy(selfExe, uninstallExe, overwrite: true);

            progress.Report((92, "正在创建快捷方式与注册卸载信息…"));
            var appExe = Path.Combine(opts.InstallDir, "VocalB1.exe");
            var iconPath = Path.Combine(opts.InstallDir, "VocalB1_Version_1.0.ico");
            if (!File.Exists(iconPath)) iconPath = appExe;

            if (opts.CreateDesktopShortcut)
            {
                var desktop = opts.AllUsers
                    ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
                    : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktop, "VocalB1-beta.lnk"), appExe, "", opts.InstallDir, iconPath);
            }

            if (opts.CreateStartMenuShortcut)
            {
                var startMenu = opts.AllUsers
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppDisplayName)
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppDisplayName);
                Directory.CreateDirectory(startMenu);
                CreateShortcut(Path.Combine(startMenu, "VocalB1-beta.lnk"), appExe, "", opts.InstallDir, iconPath);
                CreateShortcut(Path.Combine(startMenu, "卸载 VocalB1-beta.lnk"), uninstallExe, "--uninstall", opts.InstallDir, iconPath);
            }

            SetAutoStart(opts.AllUsers, opts.AutoStartOnBoot, appExe);
            RegisterUninstallEntry(opts.AllUsers, opts.InstallDir, appExe, uninstallExe, iconPath);

            progress.Report((100, "安装完成！"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public static void Uninstall(SetupOptions opts, IProgress<(int Percent, string Status)> progress)
    {
        KillRunningApp();
        progress.Report((20, "正在移除快捷方式与启动项…"));

        // Clean shortcuts in both user & common locations (whichever exist and are accessible)
        foreach (var desk in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        })
        {
            TryDeleteFile(Path.Combine(desk, "VocalB1-beta.lnk"));
            TryDeleteFile(Path.Combine(desk, "VocalB1.lnk"));
        }

        foreach (var sm in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppDisplayName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppDisplayName)
        })
        {
            TryDeleteDir(sm);
        }

        SetAutoStart(false, false, "");
        if (IsAdministrator()) SetAutoStart(true, false, "");

        RemoveUninstallEntry(false);
        if (IsAdministrator()) RemoveUninstallEntry(true);

        progress.Report((65, "正在清理程序文件…"));
        var dir = opts.InstallDir;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                if (Path.GetFileName(file).Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase))
                    continue;
                TryDeleteFile(file);
            }
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (opts.KeepUserDataOnUninstall && (name.Equals("voicebank", StringComparison.OrdinalIgnoreCase) || name.Equals("out", StringComparison.OrdinalIgnoreCase)))
                    continue;
                TryDeleteDir(sub);
            }
        }

        progress.Report((100, "卸载完成，正在退出卸载程序…"));

        // Self-delete Uninstall.exe if not keeping user data or if folder is now empty
        if (!opts.KeepUserDataOnUninstall && !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            var ps = $"Start-Sleep -Seconds 1; Remove-Item -LiteralPath '{dir.Replace("'", "''")}' -Recurse -Force -ErrorAction SilentlyContinue";
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{ps}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
    }

    private static void KillRunningApp()
    {
        foreach (var p in Process.GetProcessesByName("VocalB1"))
        {
            try { p.Kill(entireProcessTree: true); p.WaitForExit(3000); } catch { }
        }
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(targetDir, rel));
        }
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string args, string workDir, string iconPath)
    {
        var ps = new StringBuilder();
        ps.Append($"$ws = New-Object -ComObject WScript.Shell; ");
        ps.Append($"$sc = $ws.CreateShortcut('{lnkPath.Replace("'", "''")}'); ");
        ps.Append($"$sc.TargetPath = '{targetPath.Replace("'", "''")}'; ");
        if (!string.IsNullOrEmpty(args)) ps.Append($"$sc.Arguments = '{args.Replace("'", "''")}'; ");
        ps.Append($"$sc.WorkingDirectory = '{workDir.Replace("'", "''")}'; ");
        ps.Append($"$sc.IconLocation = '{iconPath.Replace("'", "''")},0'; ");
        ps.Append("$sc.Save()");

        using var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{ps}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
        proc?.WaitForExit(5000);
    }

    private static void SetAutoStart(bool allUsers, bool enable, string appExe)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(allUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RunRegPath, writable: true) ?? baseKey.CreateSubKey(RunRegPath);
            if (enable)
                key?.SetValue(AppDisplayName, $"\"{appExe}\"");
            else
                key?.DeleteValue(AppDisplayName, throwOnMissingValue: false);
        }
        catch { }
    }

    private static void RegisterUninstallEntry(bool allUsers, string installDir, string appExe, string uninstallExe, string iconPath)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(allUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(UninstallRegPath);
            if (key is null) return;
            key.SetValue("DisplayName", AppDisplayName);
            key.SetValue("DisplayIcon", iconPath);
            key.SetValue("Publisher", "Luo-Jacob (orig. cc-shortwave)");
            key.SetValue("URLInfoAbout", "https://github.com/Luo-Jacob/VocalB1-beta");
            key.SetValue("InstallLocation", installDir);
            key.SetValue("UninstallString", $"\"{uninstallExe}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{uninstallExe}\" --uninstall --autorun");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    private static void RemoveUninstallEntry(bool allUsers)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(allUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
            baseKey.DeleteSubKeyTree(UninstallRegPath, throwOnMissingSubKey: false);
        }
        catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
