using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace VocalB1.Setup;

public partial class MainWindow : Window
{
    private SetupOptions _opts;
    private RemotePackageInfo? _remotePkg;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        _opts = SetupService.ParseArgs(App.LaunchArgs);
        ApplyOptionsToUi();
        Loaded += OnWindowLoaded;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_opts.UninstallMode)
        {
            if (_opts.AutoRunOnStartup)
                await RunUninstallAsync();
            return;
        }

        await RefreshRemoteInfoAsync();
        if (_opts.AutoRunOnStartup && _remotePkg is not null)
        {
            await RunInstallAsync();
        }
    }

    private void ApplyOptionsToUi()
    {
        AllUsersRadio.IsChecked = _opts.AllUsers;
        PerUserRadio.IsChecked = !_opts.AllUsers;
        InstallDirBox.Text = _opts.InstallDir;
        DesktopChk.IsChecked = _opts.CreateDesktopShortcut;
        StartMenuChk.IsChecked = _opts.CreateStartMenuShortcut;
        AutoStartChk.IsChecked = _opts.AutoStartOnBoot;
        LaunchChk.IsChecked = _opts.LaunchAfterInstall;
        KeepDataChk.IsChecked = _opts.KeepUserDataOnUninstall;

        if (_opts.UninstallMode)
        {
            TitleText.Text = "VocalB1-beta 卸载程序";
            SubtitleText.Text = "移除已安装的 VocalB1-beta 程序、快捷方式与系统集成";
            InstallPanel.Visibility = Visibility.Collapsed;
            UninstallPanel.Visibility = Visibility.Visible;
            UninstallPathText.Text = $"安装目录：{_opts.InstallDir}";
            ActionBtn.Content = "确认卸载";
            SwitchUninstallBtn.Content = "切换到安装";
            StatusText.Text = "准备卸载 VocalB1-beta。";
        }
        else
        {
            TitleText.Text = "VocalB1-beta 在线安装程序";
            SubtitleText.Text = "每次安装均从 GitHub 自动拉取最新版并校验完整性";
            InstallPanel.Visibility = Visibility.Visible;
            UninstallPanel.Visibility = Visibility.Collapsed;
            ActionBtn.Content = "立即安装 / 更新";
            SwitchUninstallBtn.Content = "切换到卸载";
        }
    }

    private void ReadOptionsFromUi()
    {
        _opts.AllUsers = AllUsersRadio.IsChecked == true;
        _opts.InstallDir = InstallDirBox.Text.Trim();
        _opts.CreateDesktopShortcut = DesktopChk.IsChecked == true;
        _opts.CreateStartMenuShortcut = StartMenuChk.IsChecked == true;
        _opts.AutoStartOnBoot = AutoStartChk.IsChecked == true;
        _opts.LaunchAfterInstall = LaunchChk.IsChecked == true;
        _opts.KeepUserDataOnUninstall = KeepDataChk.IsChecked == true;
    }

    private void OnScopeChanged(object sender, RoutedEventArgs e)
    {
        if (InstallDirBox is null) return;
        var allUsers = AllUsersRadio.IsChecked == true;
        InstallDirBox.Text = SetupOptions.DefaultDir(allUsers);
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择 VocalB1-beta 安装目录",
            InitialDirectory = Directory.Exists(InstallDirBox.Text) ? InstallDirBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dlg.ShowDialog() == true)
        {
            var picked = dlg.FolderName;
            if (!picked.EndsWith("VocalB1-beta", StringComparison.OrdinalIgnoreCase))
                picked = Path.Combine(picked, "VocalB1-beta");
            InstallDirBox.Text = picked;
        }
    }

    private async void OnSwitchModeClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _opts.UninstallMode = !_opts.UninstallMode;
        ApplyOptionsToUi();
        if (!_opts.UninstallMode && _remotePkg is null)
            await RefreshRemoteInfoAsync();
    }

    private async Task RefreshRemoteInfoAsync()
    {
        StatusText.Text = "正在连接 GitHub 获取最新版 VocalB1-beta 信息…";
        ActionBtn.IsEnabled = false;
        try
        {
            _remotePkg = await SetupService.FetchLatestPackageInfoAsync();
            var timeStr = _remotePkg.UpdatedAtUtc != DateTimeOffset.MinValue
                ? _remotePkg.UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : "最新";
            var sizeStr = _remotePkg.SizeBytes > 0 ? $"{_remotePkg.SizeBytes / 1048576.0:0.1} MB" : "在线包";
            StatusText.Text = $"已就绪：GitHub 最新构建（{timeStr} · {sizeStr}）";
            ActionBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"获取更新失败：{ex.Message}";
            ActionBtn.IsEnabled = true;
        }
    }

    private async void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ReadOptionsFromUi();

        if (SetupService.NeedsElevation(_opts.InstallDir, _opts.AllUsers))
        {
            if (SetupService.TryRelaunchElevated(_opts))
            {
                Application.Current.Shutdown();
                return;
            }
            MessageBox.Show("安装到 Program Files 或修改系统级配置需要管理员权限。您可以改选“仅为我安装”或授予 UAC 权限。",
                "需要管理员权限", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_opts.UninstallMode)
            await RunUninstallAsync();
        else
            await RunInstallAsync();
    }

    private async Task RunInstallAsync()
    {
        _busy = true;
        SetControlsEnabled(false);
        try
        {
            _remotePkg ??= await SetupService.FetchLatestPackageInfoAsync();
            var prog = new Progress<(int Percent, string Status)>(p =>
            {
                ProgressBar.Value = p.Percent;
                StatusText.Text = p.Status;
            });
            await SetupService.InstallAsync(_opts, _remotePkg, prog);

            if (_opts.LaunchAfterInstall)
            {
                var exe = Path.Combine(_opts.InstallDir, "VocalB1.exe");
                if (File.Exists(exe))
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _opts.InstallDir, UseShellExecute = true });
            }
            else
            {
                MessageBox.Show($"VocalB1-beta 已成功安装至：\n{_opts.InstallDir}", "安装完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"安装失败：{ex.Message}";
            MessageBox.Show($"安装失败：\n{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            SetControlsEnabled(true);
        }
    }

    private async Task RunUninstallAsync()
    {
        _busy = true;
        SetControlsEnabled(false);
        try
        {
            var prog = new Progress<(int Percent, string Status)>(p =>
            {
                ProgressBar.Value = p.Percent;
                StatusText.Text = p.Status;
            });
            await Task.Run(() => SetupService.Uninstall(_opts, prog));
            MessageBox.Show("VocalB1-beta 已卸载完成。", "卸载完成", MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"卸载失败：{ex.Message}";
            MessageBox.Show($"卸载失败：\n{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            SetControlsEnabled(true);
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        InstallPanel.IsEnabled = enabled;
        UninstallPanel.IsEnabled = enabled;
        ActionBtn.IsEnabled = enabled;
        SwitchUninstallBtn.IsEnabled = enabled;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (!_busy) Application.Current.Shutdown();
    }
}
