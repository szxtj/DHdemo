using System.Runtime.Loader;
using DH.Extensibility;

namespace DH.PluginHost;

public sealed record LoadedPlugin(
    PluginManifest Manifest,
    IPlugin Instance,
    AssemblyLoadContext LoadContext,
    IReadOnlyList<ViewContribution> Views,
    IReadOnlyList<CommandContribution> Commands
);

internal sealed class PluginContext(string pluginId, IServiceProvider services) : IPluginContext
{
    public string PluginId { get; } = pluginId;
    public IServiceProvider Services { get; } = services;
}
