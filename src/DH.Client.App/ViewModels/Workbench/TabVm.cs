using Avalonia.Controls;

namespace DH.Client.App.ViewModels.Workbench;

public sealed class TabVm
{
    public TabVm(string key, string title, Control content)
    {
        Key = key;
        Title = title;
        Content = content;
    }

    public string Key { get; }
    public string Title { get; }
    public Control Content { get; }
}
