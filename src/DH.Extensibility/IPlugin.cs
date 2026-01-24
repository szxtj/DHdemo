namespace DH.Extensibility;

public interface IPlugin
{
    void Register(IPluginRegistration registration);
    ValueTask StartAsync(IPluginContext context, CancellationToken ct = default);
    ValueTask StopAsync(IPluginContext context, CancellationToken ct = default);
}

public interface IPluginRegistration
{
    void AddView(ViewContribution view);
    void AddCommand(CommandContribution command);
}

public interface IPluginContext
{
    string PluginId { get; }
    IServiceProvider Services { get; }
}
