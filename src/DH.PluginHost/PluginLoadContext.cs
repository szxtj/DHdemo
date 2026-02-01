using System.Reflection;
using System.Runtime.Loader;

namespace DH.PluginHost;

internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    // Assemblies that must be shared with the host (default) context.
    // This avoids type-identity problems and prevents plugins from accidentally overriding
    // host-provided UI/contracts with a bundled copy.
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.Ordinal)
    {
        "DH.Extensibility",
        "DH.Contracts",
        "NewAvalonia",
        "AlgorithmModule",
    };

    public PluginLoadContext(string mainAssemblyPath)
        : base(isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Share a small set of host assemblies from the default context.
        // Returning null lets the runtime resolve them from the default ALC.
        if (assemblyName.Name is not null && SharedAssemblies.Contains(assemblyName.Name))
            return null;

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path is null)
            return null;

        return LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path is null)
            return IntPtr.Zero;

        return LoadUnmanagedDllFromPath(path);
    }
}
