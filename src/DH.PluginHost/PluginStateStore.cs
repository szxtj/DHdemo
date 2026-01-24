using System.Text.Json;

namespace DH.PluginHost;

public sealed class PluginStateStore
{
    private readonly string _stateFilePath;

    public PluginStateStore(string stateFilePath)
    {
        _stateFilePath = stateFilePath;
    }

    public async Task<HashSet<string>> LoadDisabledAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_stateFilePath))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using var stream = File.OpenRead(_stateFilePath);
        var doc = await JsonSerializer.DeserializeAsync<StateDoc>(stream, cancellationToken: ct);
        return new HashSet<string>(doc?.Disabled ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task SaveDisabledAsync(IEnumerable<string> disabled, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(_stateFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var doc = new StateDoc { Disabled = disabled.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray() };
        await using var stream = File.Create(_stateFilePath);
        await JsonSerializer.SerializeAsync(stream, doc, new JsonSerializerOptions { WriteIndented = true }, ct);
    }

    private sealed class StateDoc
    {
        public string[] Disabled { get; set; } = Array.Empty<string>();
    }
}
