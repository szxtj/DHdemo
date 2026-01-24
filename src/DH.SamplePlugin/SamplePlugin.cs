using DH.Extensibility;

namespace DH.SamplePlugin;

public sealed class SamplePlugin : IPlugin
{
    public void Register(IPluginRegistration registration)
    {
        registration.AddView(new ViewContribution(
            ViewId: "sample.hello",
            Title: "示例插件 - Hello",
            CreateView: _ => new SampleView()
        ));

        registration.AddCommand(new CommandContribution(
            CommandId: "sample.hello.open",
            Title: "打开：示例插件 - Hello",
            ExecuteAsync: (_, __) => Task.CompletedTask
        ));
    }

    public ValueTask StartAsync(IPluginContext context, CancellationToken ct = default) => ValueTask.CompletedTask;
    public ValueTask StopAsync(IPluginContext context, CancellationToken ct = default) => ValueTask.CompletedTask;
}
