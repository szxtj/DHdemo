using System.Reflection;
using System.IO.Compression;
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

    public static string GetShadowRootDir(string pluginsRootDir)
        => Path.Combine(pluginsRootDir, ".shadow");

    public async Task CleanupShadowCacheAsync(string pluginsRootDir, CancellationToken ct = default)
    {
        var shadowRootDir = GetShadowRootDir(pluginsRootDir);
        if (!Directory.Exists(shadowRootDir))
            return;

        try
        {
            await DeleteDirectoryWithRetriesAsync(shadowRootDir, ct: ct);
        }
        catch (Exception ex)
        {
            // best-effort
            Console.WriteLine($"[PluginHost] Shadow cache cleanup failed: {ex.Message}");
        }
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

            var dirName = Path.GetFileName(pluginDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (dirName.StartsWith('.'))
                continue;

            var manifestPath = Path.Combine(pluginDir, "plugin.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var manifest = await ReadManifestAsync(manifestPath, ct);
                if (disabled.Contains(manifest.Id))
                    continue;

                var shadowRoot = GetShadowRootDir(pluginsRootDir);
                loaded.Add(LoadOne(pluginDir, manifest, shadowRoot));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PluginHost] Failed to load plugin from '{pluginDir}': {ex.Message}");
            }
        }

        return loaded;
    }

    public async Task<IReadOnlyList<DiscoveredPlugin>> DiscoverAsync(string pluginsRootDir, CancellationToken ct = default)
    {
        if (!Directory.Exists(pluginsRootDir))
            return Array.Empty<DiscoveredPlugin>();

        var disabled = await _state.LoadDisabledAsync(ct);
        var result = new List<DiscoveredPlugin>();

        foreach (var pluginDir in Directory.EnumerateDirectories(pluginsRootDir))
        {
            ct.ThrowIfCancellationRequested();

            var dirName = Path.GetFileName(pluginDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (dirName.StartsWith('.'))
                continue;

            var manifestPath = Path.Combine(pluginDir, "plugin.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var manifest = await ReadManifestAsync(manifestPath, ct);
                var isEnabled = !disabled.Contains(manifest.Id);
                result.Add(new DiscoveredPlugin(pluginDir, manifest, isEnabled));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PluginHost] Failed to discover plugin from '{pluginDir}': {ex.Message}");
            }
        }

        return result;
    }

    public Task DisableAsync(string pluginId, string pluginsRootDir, CancellationToken ct = default)
        => SetDisabledAsync(pluginId, pluginsRootDir, disabled: true, ct);

    public Task EnableAsync(string pluginId, string pluginsRootDir, CancellationToken ct = default)
        => SetDisabledAsync(pluginId, pluginsRootDir, disabled: false, ct);

    public async Task<PluginManifest> InstallFromDirectoryAsync(
        string sourceDir,
        string pluginsRootDir,
        bool overwrite = true,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(sourceDir))
            throw new DirectoryNotFoundException(sourceDir);

        Directory.CreateDirectory(pluginsRootDir);

        var manifestPath = Path.Combine(sourceDir, "plugin.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("plugin.json not found in source directory", manifestPath);

        var manifest = await ReadManifestAsync(manifestPath, ct);
        var destDir = Path.Combine(pluginsRootDir, manifest.Id);

        if (Directory.Exists(destDir))
        {
            if (!overwrite)
                throw new IOException($"Plugin already exists: {manifest.Id}");

            // Ensure state doesn't keep stale entries.
            await SetDisabledAsync(manifest.Id, pluginsRootDir, disabled: false, ct);

            // Best-effort cleanup. Caller should unload the plugin first to avoid file locks.
            await DeleteDirectoryWithRetriesAsync(destDir, ct: ct);
        }

        CopyDirectoryRecursive(sourceDir, destDir);
        return manifest;
    }

    public async Task<PluginManifest> InstallFromZipAsync(
        string zipPath,
        string pluginsRootDir,
        bool overwrite = true,
        CancellationToken ct = default)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException(zipPath);

        var tempRoot = Path.Combine(Path.GetTempPath(), "DH.PluginInstall", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, tempRoot);

            // Support both layouts:
            // 1) plugin.json at zip root
            // 2) single top-level folder containing plugin.json
            var rootManifest = Path.Combine(tempRoot, "plugin.json");
            if (File.Exists(rootManifest))
                return await InstallFromDirectoryAsync(tempRoot, pluginsRootDir, overwrite, ct);

            var topDirs = Directory.GetDirectories(tempRoot);
            if (topDirs.Length == 1 && File.Exists(Path.Combine(topDirs[0], "plugin.json")))
                return await InstallFromDirectoryAsync(topDirs[0], pluginsRootDir, overwrite, ct);

            throw new InvalidOperationException("Zip does not contain a plugin.json at root or in a single top-level folder.");
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    public async Task UninstallAsync(string pluginId, string pluginsRootDir, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            throw new ArgumentException("pluginId is required", nameof(pluginId));

        var dir = Path.Combine(pluginsRootDir, pluginId);
        if (Directory.Exists(dir))
        {
            // With shadow-copy loading, installed files should not be locked by this process.
            await DeleteDirectoryWithRetriesAsync(dir, ct: ct);
        }

        // Remove state entry if present.
        await SetDisabledAsync(pluginId, pluginsRootDir, disabled: false, ct);
    }

    private async Task SetDisabledAsync(string pluginId, string pluginsRootDir, bool disabled, CancellationToken ct)
    {
        var set = await _state.LoadDisabledAsync(ct);
        if (disabled) set.Add(pluginId);
        else set.Remove(pluginId);
        await _state.SaveDisabledAsync(set, ct);
    }

    private LoadedPlugin LoadOne(string pluginDir, PluginManifest manifest, string shadowRootDir)
    {
        // Shadow-copy to avoid locking the installed plugin dll on Windows.
        var shadowDir = CreateShadowCopy(pluginDir, manifest, shadowRootDir);
        var entryAssemblyPath = Path.Combine(shadowDir, manifest.EntryAssembly);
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

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(destDir, rel));
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(destDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static string CreateShadowCopy(string pluginDir, PluginManifest manifest, string shadowRootDir)
    {
        var version = string.IsNullOrWhiteSpace(manifest.Version) ? "0.0.0" : manifest.Version;
        var nonce = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString() + "-" + Guid.NewGuid().ToString("n");
        var shadowDir = Path.Combine(shadowRootDir, manifest.Id, version, nonce);
        CopyDirectoryRecursive(pluginDir, shadowDir);
        return shadowDir;
    }

    private static async Task DeleteDirectoryWithRetriesAsync(
        string dir,
        int maxAttempts = 8,
        int initialDelayMs = 50,
        CancellationToken ct = default)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
            }
            catch (UnauthorizedAccessException) when (attempt < maxAttempts)
            {
            }

            var delay = initialDelayMs * attempt * attempt;
            await Task.Delay(delay, ct);
        }

        Directory.Delete(dir, recursive: true);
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
