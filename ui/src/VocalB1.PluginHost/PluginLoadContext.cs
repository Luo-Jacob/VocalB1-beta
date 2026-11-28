using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace VocalB1.PluginHost;

/// <summary>
/// Collectible isolated load context for one plugin assembly and its private dependencies.
/// Shared host contracts and framework/WPF assemblies always resolve through the default context
/// so type identity matches across host and plugin.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private static readonly string[] SharedAssemblies =
    [
        "VocalB1.Core",
        "VocalB1.Engine",
        "VocalB1.PluginSdk",
        "Microsoft.VisualBasic",
        "Microsoft.VisualBasic.Core",
        "Microsoft.VisualBasic.Forms",
    ];

    private readonly AssemblyDependencyResolver _resolver;

    public PluginLoadContext(string pluginAssemblyPath)
        : base($"VocalB1Plugin:{Path.GetFileNameWithoutExtension(pluginAssemblyPath)}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(pluginAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (SharedAssemblies.Contains(name, StringComparer.OrdinalIgnoreCase)
            || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase)
            || name.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase)
            || name.Equals("UIAutomationTypes", StringComparison.OrdinalIgnoreCase)
            || name.Equals("UIAutomationProvider", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ReachFramework", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        return assemblyPath is not null ? LoadFromAssemblyPath(assemblyPath) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return libraryPath is not null ? LoadUnmanagedDllFromPath(libraryPath) : IntPtr.Zero;
    }
}
