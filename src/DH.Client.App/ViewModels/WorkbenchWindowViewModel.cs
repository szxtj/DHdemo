using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DH.Extensibility;
using DH.PluginHost;
using DH.Client.App.ViewModels.Workbench;

namespace DH.Client.App.ViewModels;

public sealed partial class WorkbenchWindowViewModel : ObservableObject
{
    private static bool EnableLegacyWindow { get; set; } = true;
    public ObservableCollection<ViewItemVm> Views { get; } = new();
    public ObservableCollection<TabVm> OpenTabs { get; } = new();

    [ObservableProperty] private ViewItemVm? _selectedView;
    [ObservableProperty] private TabVm? _selectedTab;
    [ObservableProperty] private string _statusText = "Ready";

    public IRelayCommand ReloadPluginsCommand { get; }
    public IRelayCommand OpenSelectedViewCommand { get; }
    public IRelayCommand OpenLegacyMainWindowCommand { get; }
    public IRelayCommand ExitCommand { get; }

    private readonly IServiceProvider _services;
    private readonly PluginManager _pluginManager;
    private readonly string _pluginsRoot;

    private IReadOnlyList<LoadedPlugin> _loadedPlugins = Array.Empty<LoadedPlugin>();

    public WorkbenchWindowViewModel()
        : this(services: new DefaultServiceProvider())
    {
    }

    public WorkbenchWindowViewModel(IServiceProvider services)
    {
        _services = services;

        _pluginsRoot = Path.Combine(AppContext.BaseDirectory, "Plugins");
        var stateFile = Path.Combine(_pluginsRoot, "plugins.state.json");

        _pluginManager = new PluginManager(_services, new PluginStateStore(stateFile));

        ReloadPluginsCommand = new AsyncRelayCommand(ReloadPluginsAsync);
        OpenSelectedViewCommand = new RelayCommand(OpenSelectedView, () => SelectedView is not null);
        OpenLegacyMainWindowCommand = new RelayCommand(OpenLegacyMainWindow);
        ExitCommand = new RelayCommand(Exit);

        _ = ReloadPluginsAsync();
    }

    private async Task ReloadPluginsAsync()
    {
        try
        {
            StatusText = $"Loading plugins from: {_pluginsRoot}";
            Console.WriteLine($"[Workbench] Loading plugins from: {_pluginsRoot}");
            Directory.CreateDirectory(_pluginsRoot);

            _loadedPlugins = await _pluginManager.LoadAllAsync(_pluginsRoot, CancellationToken.None);
            await _pluginManager.StartAllAsync(_loadedPlugins, CancellationToken.None);

            Views.Clear();
            foreach (var plugin in _loadedPlugins)
            {
                foreach (var view in plugin.Views)
                {
                    Views.Add(new ViewItemVm(plugin.Manifest.Id, view));
                }
            }

            StatusText = $"Loaded {_loadedPlugins.Count} plugin(s), {Views.Count} view(s).";
            Console.WriteLine($"[Workbench] Loaded {_loadedPlugins.Count} plugin(s), {Views.Count} view(s).");
        }
        catch (Exception ex)
        {
            StatusText = "Plugin load failed: " + ex.Message;
            Console.WriteLine("[Workbench] Plugin load failed: " + ex);
        }
    }

    partial void OnSelectedViewChanged(ViewItemVm? value)
    {
        OpenSelectedViewCommand.NotifyCanExecuteChanged();
    }

    private void OpenSelectedView()
    {
        if (SelectedView is null)
            return;

        var existing = OpenTabs.FirstOrDefault(t => t.Key == SelectedView.Key);
        if (existing is not null)
        {
            SelectedTab = existing;
            return;
        }

        object viewObj;
        try
        {
            viewObj = SelectedView.Contribution.CreateView(_services);
        }
        catch (Exception ex)
        {
            StatusText = "CreateView failed: " + ex.Message;
            return;
        }

        if (viewObj is not Control control)
        {
            StatusText = "Plugin view is not an Avalonia Control.";
            return;
        }

        var tab = new TabVm(SelectedView.Key, SelectedView.Title, control);
        OpenTabs.Add(tab);
        SelectedTab = tab;
    }

    private void OpenLegacyMainWindow()
    {
        if (!EnableLegacyWindow)
        {
            StatusText = "Legacy window is disabled in this POC.";
            return;
        }

        var win = new DH.Client.App.Views.MainWindow
        {
            DataContext = new DH.Client.App.ViewModels.MainWindowViewModel()
        };
        win.Show();
    }

    private void Exit()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private sealed class DefaultServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
