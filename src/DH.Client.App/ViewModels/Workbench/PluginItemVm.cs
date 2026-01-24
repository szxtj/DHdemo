using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DH.Extensibility;

namespace DH.Client.App.ViewModels.Workbench;

public sealed partial class PluginItemVm : ObservableObject
{
    private readonly Func<string, bool, Task> _setEnabledAsync;
    private readonly Func<string, Task> _uninstallAsync;

    public string Id { get; }
    public string Name { get; }
    public string Version { get; }

    [ObservableProperty]
    private bool _isEnabled;

    public IAsyncRelayCommand UninstallCommand { get; }

    public PluginItemVm(
        PluginManifest manifest,
        bool isEnabled,
        Func<string, bool, Task> setEnabledAsync,
        Func<string, Task> uninstallAsync)
    {
        Id = manifest.Id;
        Name = string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Id : manifest.Name;
        Version = manifest.Version;

        _isEnabled = isEnabled;
        _setEnabledAsync = setEnabledAsync;
        _uninstallAsync = uninstallAsync;

        UninstallCommand = new AsyncRelayCommand(() => _uninstallAsync(Id));
    }
}
