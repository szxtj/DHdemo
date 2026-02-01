using System.Reflection;
using System.Runtime.Loader;

namespace DH.PluginHost;

internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    public PluginLoadContext(string mainAssemblyPath)
        : base(isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Share DH.Extensibility from the host application to ensure type identity
        if (assemblyName.Name == "DH.Extensibility")
        {
            return null; // Return null to use the default context's assembly
        }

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
