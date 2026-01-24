using DH.Extensibility;
using NewAvalonia.Views;

namespace DH.GuiDesignerPlugin;

public sealed class GuiDesignerPlugin : IPlugin
{
    public void Register(IPluginRegistration registration)
    {
        registration.AddView(new ViewContribution(
            ViewId: "dh.guiDesigner",
            Title: "GUI设计",
            CreateView: _ => new DesignerWorkbenchView()
        ));
    }

    public ValueTask StartAsync(IPluginContext context, CancellationToken ct = default) => ValueTask.CompletedTask;
    public ValueTask StopAsync(IPluginContext context, CancellationToken ct = default) => ValueTask.CompletedTask;
}
