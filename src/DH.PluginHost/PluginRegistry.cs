using DH.Extensibility;

namespace DH.PluginHost;

internal sealed class PluginRegistry : IPluginRegistration
{
    private readonly List<ViewContribution> _views = new();
    private readonly List<CommandContribution> _commands = new();

    public IReadOnlyList<ViewContribution> Views => _views;
    public IReadOnlyList<CommandContribution> Commands => _commands;

    public void AddView(ViewContribution view)
    {
        if (string.IsNullOrWhiteSpace(view.ViewId))
            throw new ArgumentException("ViewId is required", nameof(view));

        _views.Add(view);
    }

    public void AddCommand(CommandContribution command)
    {
        if (string.IsNullOrWhiteSpace(command.CommandId))
            throw new ArgumentException("CommandId is required", nameof(command));

        _commands.Add(command);
    }
}
