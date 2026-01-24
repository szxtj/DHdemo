using System.Reflection;
using System.Text.Json;
using DH.Extensibility;

namespace DH.PluginHost;

public sealed class PluginManager
{
    private readonly IServiceProvider _services;
    private readonly PluginStateStore _state;

    public PluginManager(IServiceProvider services, PluginStateStore state)
    {
        _services = services;
        _state = state;
    }

    public async Task<IReadOnlyList<LoadedPlugin>> LoadAllAsync(string pluginsRootDir, CancellationToken ct = default)
    {
        if (!Directory.Exists(pluginsRootDir))
            return Array.Empty<LoadedPlugin>();

        var disabled = await _state.LoadDisabledAsync(ct);

        var loaded = new List<LoadedPlugin>();
        foreach (var pluginDir in Directory.EnumerateDirectories(pluginsRootDir))
        {
            ct.ThrowIfCancellationRequested();

            var manifestPath = Path.Combine(pluginDir, "plugin.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var manifest = await ReadManifestAsync(manifestPath, ct);
                if (disabled.Contains(manifest.Id))
                    continue;

                loaded.Add(LoadOne(pluginDir, manifest));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PluginHost] Failed to load plugin from '{pluginDir}': {ex.Message}");
            }
        }

        return loaded;
    }

    public Task DisableAsync(string pluginId, string pluginsRootDir, CancellationToken ct = default)
        => SetDisabledAsync(pluginId, pluginsRootDir, disabled: true, ct);

    public Task EnableAsync(string pluginId, string pluginsRootDir, CancellationToken ct = default)
        => SetDisabledAsync(pluginId, pluginsRootDir, disabled: false, ct);

    private async Task SetDisabledAsync(string pluginId, string pluginsRootDir, bool disabled, CancellationToken ct)
    {
        var set = await _state.LoadDisabledAsync(ct);
        if (disabled) set.Add(pluginId);
        else set.Remove(pluginId);
        await _state.SaveDisabledAsync(set, ct);
    }

    private LoadedPlugin LoadOne(string pluginDir, PluginManifest manifest)
    {
        var entryAssemblyPath = Path.Combine(pluginDir, manifest.EntryAssembly);
        if (!File.Exists(entryAssemblyPath))
            throw new FileNotFoundException($"Plugin entry assembly not found: {entryAssemblyPath}");

        var alc = new PluginLoadContext(entryAssemblyPath);
        var asm = alc.LoadFromAssemblyPath(entryAssemblyPath);

        var type = asm.GetType(manifest.EntryType, throwOnError: true);
        if (type is null)
            throw new InvalidOperationException($"Entry type not found: {manifest.EntryType}");

        if (!typeof(IPlugin).IsAssignableFrom(type))
            throw new InvalidOperationException($"Entry type does not implement IPlugin: {manifest.EntryType}");

        var instance = (IPlugin?)Activator.CreateInstance(type);
        if (instance is null)
            throw new InvalidOperationException($"Failed to create plugin instance: {manifest.EntryType}");

        var registry = new PluginRegistry();
        instance.Register(registry);

        return new LoadedPlugin(
            Manifest: manifest,
            Instance: instance,
            LoadContext: alc,
            Views: registry.Views,
            Commands: registry.Commands
        );
    }

    private static async Task<PluginManifest> ReadManifestAsync(string manifestPath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(manifestPath);
        var manifest = await JsonSerializer.DeserializeAsync<PluginManifest>(stream, cancellationToken: ct);
        if (manifest is null)
            throw new InvalidOperationException($"Invalid plugin manifest: {manifestPath}");

        if (string.IsNullOrWhiteSpace(manifest.Id) ||
            string.IsNullOrWhiteSpace(manifest.EntryAssembly) ||
            string.IsNullOrWhiteSpace(manifest.EntryType))
            throw new InvalidOperationException($"Plugin manifest missing required fields: {manifestPath}");

        return manifest;
    }

    public async Task StartAllAsync(IEnumerable<LoadedPlugin> plugins, CancellationToken ct = default)
    {
        foreach (var plugin in plugins)
        {
            ct.ThrowIfCancellationRequested();
            await plugin.Instance.StartAsync(new PluginContext(plugin.Manifest.Id, _services), ct);
        }
    }

    public async Task StopAllAsync(IEnumerable<LoadedPlugin> plugins, CancellationToken ct = default)
    {
        foreach (var plugin in plugins.Reverse())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await plugin.Instance.StopAsync(new PluginContext(plugin.Manifest.Id, _services), ct);
            }
            catch
            {
                // stop must be best-effort
            }
        }
    }
}
