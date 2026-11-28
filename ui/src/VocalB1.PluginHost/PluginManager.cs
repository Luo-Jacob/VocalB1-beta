using System.IO;
using System.Reflection;
using System.Text.Json;
using VocalB1.Core.Models;
using VocalB1.PluginSdk;

namespace VocalB1.PluginHost;

public sealed record LoadedPluginNodeItem(
    string PluginId,
    string PluginName,
    PluginNodeDescriptor Descriptor);

public sealed record LoadedScoreActionItem(
    string PluginId,
    string PluginName,
    IScoreProcessorPlugin Plugin,
    ScoreActionDescriptor Descriptor);

public sealed record LoadedMenuItem(
    string PluginId,
    string PluginName,
    IUiExtensionPlugin Plugin,
    PluginMenuItemDescriptor Descriptor);

public sealed record LoadedWorkspaceViewItem(
    string PluginId,
    string PluginName,
    IWorkspaceViewPlugin Plugin,
    WorkspaceViewDescriptor Descriptor);

public sealed record LoadedEffectItem(
    string PluginId,
    string PluginName,
    IAudioEffectPlugin Plugin,
    AudioEffectDescriptor Descriptor);

public sealed record LoadedInstrumentItem(
    string PluginId,
    string PluginName,
    IInstrumentPlugin Plugin,
    InstrumentDescriptor Descriptor);

public sealed record LoadedImportFormatItem(
    string PluginId,
    string PluginName,
    IProjectImporterPlugin Plugin,
    FileFormatDescriptor Descriptor);

public sealed record LoadedExportFormatItem(
    string PluginId,
    string PluginName,
    IProjectExporterPlugin Plugin,
    FileFormatDescriptor Descriptor);

/// <summary>Represents one discovered plugin folder and its live load status.</summary>
public sealed class LoadedPluginEntry
{
    public PluginManifest Manifest { get; init; } = new();

    public PluginOrigin Origin { get; init; } = PluginOrigin.Community;

    public string FolderPath { get; init; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public bool IsLoaded { get; set; }

    public string ErrorMessage { get; set; } = string.Empty;

    public IVocalPlugin? Instance { get; set; }

    public string CapabilitiesSummary { get; set; } = string.Empty;

    internal PluginLoadContext? LoadContext { get; set; }
}

/// <summary>
/// Discovers, isolates, loads, enables/disables, and queries official and community plugins
/// under <c>plugins/</c>. Also acts as <see cref="IPluginNodeRuntime"/> for Core graph evaluation.
/// </summary>
public sealed class PluginManager : IPluginNodeRuntime, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    private readonly List<LoadedPluginEntry> _entries = [];
    private readonly Dictionary<string, bool> _disabledStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private bool _disposed;

    public PluginManager(string pluginsDirectory, string? stateFilePath = null)
    {
        PluginsDirectory = pluginsDirectory;
        var envState = Environment.GetEnvironmentVariable("VOCALB1_PLUGIN_STATE_PATH");
        StateFilePath = stateFilePath
            ?? (!string.IsNullOrWhiteSpace(envState) ? envState : null)
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "VocalB1",
                "plugins-state.json");
        LoadDisabledState();
    }

    public string PluginsDirectory { get; }

    public string StateFilePath { get; }

    public IReadOnlyList<LoadedPluginEntry> Entries
    {
        get
        {
            lock (_sync)
                return _entries.ToList();
        }
    }

    public event EventHandler? PluginsChanged;

    public static string DiscoverPluginsDirectory(string repositoryRoot)
    {
        var baseCandidate = Path.Combine(AppContext.BaseDirectory, "plugins");
        var repoCandidate = Path.Combine(repositoryRoot, "plugins");
        if (Directory.Exists(repoCandidate))
            return repoCandidate;
        if (Directory.Exists(baseCandidate))
            return baseCandidate;
        return repoCandidate;
    }

    public void DiscoverAndLoadAll(IPluginHostContext? hostContext, Action<string, string>? log = null)
    {
        lock (_sync)
        {
            UnloadAllInternal(log);
            EnsurePluginFolders();

            foreach (var (folder, inferredOrigin) in EnumeratePluginFolders())
            {
                var entry = LoadSingleFolder(folder, inferredOrigin, hostContext, log);
                if (entry is not null)
                    _entries.Add(entry);
            }

            PluginNodeRegistry.Current = this;
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReloadAll(IPluginHostContext? hostContext, Action<string, string>? log = null) =>
        DiscoverAndLoadAll(hostContext, log);

    public bool IsPluginActive(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return false;
        lock (_sync)
        {
            return _entries.Any(e =>
                e.Enabled
                && e.IsLoaded
                && e.Instance is not null
                && string.Equals(e.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void SetPluginEnabled(string pluginId, bool enabled, IPluginHostContext? hostContext, Action<string, string>? log = null)
    {
        lock (_sync)
        {
            _disabledStates[pluginId] = !enabled;
            SaveDisabledState();
        }
        DiscoverAndLoadAll(hostContext, log);
    }

    public string InstallCommunityPluginFolder(string sourceDirectory, IPluginHostContext? hostContext, Action<string, string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
            throw new DirectoryNotFoundException($"插件目录不存在：{sourceDirectory}");

        var manifestPath = Path.Combine(sourceDirectory, "plugin.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("所选文件夹缺少 plugin.json 清单文件。", manifestPath);

        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), JsonOptions)
            ?? throw new InvalidDataException("无法解析 plugin.json。");

        var folderName = string.IsNullOrWhiteSpace(manifest.Id)
            ? new DirectoryInfo(sourceDirectory).Name
            : SanitizeFolderName(manifest.Id);

        var communityRoot = Path.Combine(PluginsDirectory, "community");
        Directory.CreateDirectory(communityRoot);
        var destination = Path.Combine(communityRoot, folderName);

        if (string.Equals(Path.GetFullPath(sourceDirectory), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
        {
            DiscoverAndLoadAll(hostContext, log);
            return destination;
        }

        lock (_sync)
            UnloadAllInternal(log);

        if (Directory.Exists(destination))
            Directory.Delete(destination, recursive: true);

        CopyDirectory(sourceDirectory, destination);
        DiscoverAndLoadAll(hostContext, log);
        return destination;
    }

    // ------------------------------------------------------------------
    // Capability queries
    // ------------------------------------------------------------------
    public IReadOnlyList<LoadedPluginNodeItem> GetNodeItems() =>
        QueryCapabilities<INodePlugin, LoadedPluginNodeItem>((entry, plugin) =>
            plugin.GetNodes().Select(d => new LoadedPluginNodeItem(entry.Manifest.Id, entry.Manifest.Name, d)));

    public IReadOnlyList<LoadedScoreActionItem> GetScoreActions() =>
        QueryCapabilities<IScoreProcessorPlugin, LoadedScoreActionItem>((entry, plugin) =>
            plugin.GetScoreActions().Select(d => new LoadedScoreActionItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedMenuItem> GetMenuItems() =>
        QueryCapabilities<IUiExtensionPlugin, LoadedMenuItem>((entry, plugin) =>
            plugin.GetMenuItems().Select(d => new LoadedMenuItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedWorkspaceViewItem> GetWorkspaceViews() =>
        QueryCapabilities<IWorkspaceViewPlugin, LoadedWorkspaceViewItem>((entry, plugin) =>
            plugin.GetWorkspaceViews().Select(d => new LoadedWorkspaceViewItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedEffectItem> GetEffects() =>
        QueryCapabilities<IAudioEffectPlugin, LoadedEffectItem>((entry, plugin) =>
            plugin.GetEffects().Select(d => new LoadedEffectItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedInstrumentItem> GetInstruments() =>
        QueryCapabilities<IInstrumentPlugin, LoadedInstrumentItem>((entry, plugin) =>
            plugin.GetInstruments().Select(d => new LoadedInstrumentItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedImportFormatItem> GetImportFormats() =>
        QueryCapabilities<IProjectImporterPlugin, LoadedImportFormatItem>((entry, plugin) =>
            plugin.GetImportFormats().Select(d => new LoadedImportFormatItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IReadOnlyList<LoadedExportFormatItem> GetExportFormats() =>
        QueryCapabilities<IProjectExporterPlugin, LoadedExportFormatItem>((entry, plugin) =>
            plugin.GetExportFormats().Select(d => new LoadedExportFormatItem(entry.Manifest.Id, entry.Manifest.Name, plugin, d)));

    public IAudioEffectPlugin? FindEffectPlugin(string? pluginId) =>
        FindActivePlugin<IAudioEffectPlugin>(pluginId);

    public IInstrumentPlugin? FindInstrumentPlugin(string? pluginId) =>
        FindActivePlugin<IInstrumentPlugin>(pluginId);

    // ------------------------------------------------------------------
    // IPluginNodeRuntime implementation
    // ------------------------------------------------------------------
    public bool TryGetDefinition(string pluginId, string nodeTypeId, out PluginNodeRuntimeDefinition? definition)
    {
        definition = null;
        if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(nodeTypeId))
            return false;

        var plugin = FindActivePlugin<INodePlugin>(pluginId);
        if (plugin is null)
            return false;

        try
        {
            var desc = plugin.GetNodes().FirstOrDefault(n =>
                string.Equals(n.NodeTypeId, nodeTypeId, StringComparison.OrdinalIgnoreCase));
            if (desc is null)
                return false;

            definition = new PluginNodeRuntimeDefinition
            {
                PluginId = pluginId,
                NodeTypeId = desc.NodeTypeId,
                Title = desc.Title,
                Category = desc.Category,
                Color = desc.Color,
                Inputs = desc.Inputs,
                Outputs = desc.Outputs,
            };
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryEvaluate(
        ParameterNode node,
        int outputSocket,
        FrameGlobals globals,
        double[] inputs,
        out double result,
        out string? warning)
    {
        result = 0;
        warning = null;

        var plugin = FindActivePlugin<INodePlugin>(node.PluginId);
        if (plugin is null)
            return false;

        try
        {
            result = plugin.EvaluateNode(node.PluginNodeTypeId, outputSocket, globals, inputs, node.PluginConfigJson);
            return true;
        }
        catch (Exception ex)
        {
            warning = $"插件节点「{node.PluginId}/{node.PluginNodeTypeId}」求值失败（{ex.Message}），已按直通处理。";
            result = inputs.Length > 0 ? inputs[0] : 0.0;
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        lock (_sync)
        {
            UnloadAllInternal(null);
            if (ReferenceEquals(PluginNodeRegistry.Current, this))
                PluginNodeRegistry.Current = null;
        }
    }

    // ------------------------------------------------------------------
    // Internals
    // ------------------------------------------------------------------
    private void EnsurePluginFolders()
    {
        Directory.CreateDirectory(PluginsDirectory);
        Directory.CreateDirectory(Path.Combine(PluginsDirectory, "official"));
        Directory.CreateDirectory(Path.Combine(PluginsDirectory, "community"));
    }

    private IEnumerable<(string Folder, PluginOrigin Origin)> EnumeratePluginFolders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<(string, PluginOrigin)> ScanSubdir(string root, PluginOrigin origin)
        {
            if (!Directory.Exists(root))
                yield break;

            foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var full = Path.GetFullPath(dir);
                if (seen.Add(full))
                    yield return (full, origin);
            }
        }

        foreach (var item in ScanSubdir(Path.Combine(PluginsDirectory, "official"), PluginOrigin.Official))
            yield return item;
        foreach (var item in ScanSubdir(Path.Combine(PluginsDirectory, "community"), PluginOrigin.Community))
            yield return item;

        if (!Directory.Exists(PluginsDirectory))
            yield break;

        foreach (var dir in Directory.EnumerateDirectories(PluginsDirectory).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (string.Equals(name, "official", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "community", StringComparison.OrdinalIgnoreCase))
                continue;
            var full = Path.GetFullPath(dir);
            if (seen.Add(full))
                yield return (full, PluginOrigin.Community);
        }
    }

    private LoadedPluginEntry? LoadSingleFolder(
        string folder,
        PluginOrigin inferredOrigin,
        IPluginHostContext? hostContext,
        Action<string, string>? log)
    {
        var manifestPath = Path.Combine(folder, "plugin.json");
        if (!File.Exists(manifestPath))
            return null;

        PluginManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), JsonOptions)
                ?? throw new InvalidDataException("plugin.json 解析结果为空。");
        }
        catch (Exception ex)
        {
            var broken = new LoadedPluginEntry
            {
                Manifest = new PluginManifest
                {
                    Id = Path.GetFileName(folder),
                    Name = Path.GetFileName(folder),
                    Origin = inferredOrigin,
                },
                Origin = inferredOrigin,
                FolderPath = folder,
                Enabled = false,
                IsLoaded = false,
                ErrorMessage = $"读取 plugin.json 失败：{ex.Message}",
            };
            log?.Invoke("warn", $"插件「{broken.Manifest.Id}」清单无效：{ex.Message}");
            return broken;
        }

        if (string.IsNullOrWhiteSpace(manifest.Id))
            manifest.Id = Path.GetFileName(folder);
        if (string.IsNullOrWhiteSpace(manifest.Name))
            manifest.Name = manifest.Id;

        var parentName = Path.GetFileName(Path.GetDirectoryName(folder) ?? string.Empty);
        var origin = string.Equals(parentName, "official", StringComparison.OrdinalIgnoreCase)
            ? PluginOrigin.Official
            : string.Equals(parentName, "community", StringComparison.OrdinalIgnoreCase)
                ? PluginOrigin.Community
                : manifest.Origin;
        manifest.Origin = origin;

        var enabled = !(_disabledStates.TryGetValue(manifest.Id, out var disabled) && disabled);
        var entry = new LoadedPluginEntry
        {
            Manifest = manifest,
            Origin = origin,
            FolderPath = folder,
            Enabled = enabled,
        };

        if (!enabled)
        {
            entry.CapabilitiesSummary = "已禁用";
            return entry;
        }

        try
        {
            var assemblyFile = string.IsNullOrWhiteSpace(manifest.EntryAssembly)
                ? Directory.EnumerateFiles(folder, "*.dll").FirstOrDefault()
                : Path.Combine(folder, manifest.EntryAssembly);

            if (string.IsNullOrWhiteSpace(assemblyFile))
                throw new FileNotFoundException($"找不到入口程序集：{manifest.EntryAssembly}", assemblyFile);

            var fullFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullAssembly = Path.GetFullPath(assemblyFile);
            if (!fullAssembly.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"插件清单 entryAssembly 越界：{manifest.EntryAssembly}");

            if (!File.Exists(fullAssembly))
                throw new FileNotFoundException($"找不到入口程序集：{manifest.EntryAssembly}", fullAssembly);

            var alc = new PluginLoadContext(fullAssembly);
            entry.LoadContext = alc;
            var assembly = alc.LoadFromAssemblyPath(fullAssembly);

            Type? pluginType = null;
            if (!string.IsNullOrWhiteSpace(manifest.EntryType))
                pluginType = assembly.GetType(manifest.EntryType, throwOnError: false);

            pluginType ??= assembly.GetExportedTypes()
                .FirstOrDefault(t => !t.IsAbstract && !t.IsInterface && typeof(IVocalPlugin).IsAssignableFrom(t));

            if (pluginType is null)
                throw new InvalidOperationException("程序集中未找到实现 IVocalPlugin 的公共类型。");

            if (Activator.CreateInstance(pluginType) is not IVocalPlugin instance)
                throw new InvalidOperationException($"无法实例化插件类型：{pluginType.FullName}");

            if (hostContext is not null)
                instance.Initialize(hostContext);

            entry.Instance = instance;
            entry.IsLoaded = true;
            entry.CapabilitiesSummary = BuildCapabilitiesSummary(instance);
            log?.Invoke("info", $"已加载{(origin == PluginOrigin.Official ? "官方" : "民间")}插件：{manifest.Name} v{manifest.Version}（{entry.CapabilitiesSummary}）");
        }
        catch (Exception ex)
        {
            entry.IsLoaded = false;
            entry.ErrorMessage = ex.Message;
            entry.CapabilitiesSummary = "加载失败";
            log?.Invoke("warn", $"加载插件「{manifest.Name}」失败：{ex.Message}");
        }

        return entry;
    }

    private void UnloadAllInternal(Action<string, string>? log)
    {
        foreach (var entry in _entries)
        {
            try
            {
                entry.Instance?.Shutdown();
            }
            catch (Exception ex)
            {
                log?.Invoke("warn", $"关闭插件「{entry.Manifest.Name}」时出错：{ex.Message}");
            }

            try
            {
                entry.LoadContext?.Unload();
            }
            catch
            {
                // Best-effort unload
            }
        }
        _entries.Clear();
    }

    private TPlugin? FindActivePlugin<TPlugin>(string? pluginId) where TPlugin : class, IVocalPlugin
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return null;
        lock (_sync)
        {
            return _entries
                .Where(e => e.Enabled && e.IsLoaded && string.Equals(e.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Instance as TPlugin)
                .FirstOrDefault(p => p is not null);
        }
    }

    private IReadOnlyList<TOut> QueryCapabilities<TPlugin, TOut>(Func<LoadedPluginEntry, TPlugin, IEnumerable<TOut>> selector)
        where TPlugin : class, IVocalPlugin
    {
        List<LoadedPluginEntry> snapshot;
        lock (_sync)
            snapshot = _entries.Where(e => e.Enabled && e.IsLoaded && e.Instance is TPlugin).ToList();

        var items = new List<TOut>();
        foreach (var entry in snapshot)
        {
            if (entry.Instance is not TPlugin plugin)
                continue;
            try
            {
                items.AddRange(selector(entry, plugin));
            }
            catch
            {
                // Ignore misbehaving plugin enumeration
            }
        }
        return items;
    }

    private static string BuildCapabilitiesSummary(IVocalPlugin plugin)
    {
        var tags = new List<string>();
        if (plugin is IScoreProcessorPlugin) tags.Add("乐谱处理");
        if (plugin is INodePlugin) tags.Add("节点");
        if (plugin is IAudioEffectPlugin) tags.Add("音频效果");
        if (plugin is IInstrumentPlugin) tags.Add("虚拟乐器");
        if (plugin is IUiExtensionPlugin) tags.Add("工具窗口");
        if (plugin is IWorkspaceViewPlugin) tags.Add("扩展视图");
        if (plugin is IProjectImporterPlugin) tags.Add("导入");
        if (plugin is IProjectExporterPlugin) tags.Add("导出");
        return tags.Count == 0 ? "基础插件" : string.Join(" / ", tags);
    }

    private void LoadDisabledState()
    {
        try
        {
            if (!File.Exists(StateFilePath))
                return;
            var map = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(StateFilePath), JsonOptions);
            if (map is null)
                return;
            foreach (var (k, v) in map)
                _disabledStates[k] = v;
        }
        catch
        {
            // Keep default enabled state
        }
    }

    private void SaveDisabledState()
    {
        try
        {
            var dir = Path.GetDirectoryName(StateFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(StateFilePath, JsonSerializer.Serialize(_disabledStates, JsonOptions));
        }
        catch
        {
            // Non-fatal
        }
    }

    private static string SanitizeFolderName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
}
