using DH.Extensibility;
using Avalonia.Controls;

namespace DH.CppCompilerPlugin;

public sealed class CppCompilerPlugin : IPlugin
{
    public void Register(IPluginRegistration registration)
    {
        registration.AddView(new ViewContribution(
            ViewId: "cpp-compiler-view",
            Title: "C++ Compiler",
            CreateView: (sp) => new CompilerView()
        ));
    }

    public ValueTask StartAsync(IPluginContext context, CancellationToken ct = default)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync(IPluginContext context, CancellationToken ct = default)
    {
        return ValueTask.CompletedTask;
    }
}
