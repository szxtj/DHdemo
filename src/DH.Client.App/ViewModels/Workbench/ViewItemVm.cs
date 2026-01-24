using DH.Extensibility;

namespace DH.Client.App.ViewModels.Workbench;

public sealed class ViewItemVm
{
    public ViewItemVm(string sourcePluginId, ViewContribution contribution)
    {
        SourcePluginId = sourcePluginId;
        Contribution = contribution;
    }

    public string SourcePluginId { get; }
    public ViewContribution Contribution { get; }
    public string Title => Contribution.Title;
    public string Key => $"{SourcePluginId}:{Contribution.ViewId}";
}
