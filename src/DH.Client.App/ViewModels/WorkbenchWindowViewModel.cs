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
    private const double PluginPanelExpandedWidth = 320;

    public ObservableCollection<PluginItemVm> Plugins { get; } = new();
    public ObservableCollection<ViewItemVm> Views { get; } = new();
    public ObservableCollection<TabVm> OpenTabs { get; } = new();

    [ObservableProperty] private ViewItemVm? _selectedView;
    [ObservableProperty] private TabVm? _selectedTab;
    [ObservableProperty] private string _statusText = "Ready";

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = string.Empty;

    [ObservableProperty] private bool _isPluginPanelVisible = true;
    [ObservableProperty] private GridLength _pluginPanelWidth = new(PluginPanelExpandedWidth);

    public IRelayCommand ReloadPluginsCommand { get; }
    public IRelayCommand OpenSelectedViewCommand { get; }
    public IRelayCommand OpenLegacyMainWindowCommand { get; }
    public IRelayCommand ExitCommand { get; }
    public IRelayCommand TogglePluginPanelCommand { get; }

    private readonly IServiceProvider _services;
    private readonly PluginManager _pluginManager;
    private readonly string _pluginsRoot;
    private readonly SemaphoreSlim _reloadGate = new(1, 1);

    private int _busyFlag;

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
        TogglePluginPanelCommand = new RelayCommand(() => IsPluginPanelVisible = !IsPluginPanelVisible);

        _ = ReloadPluginsAsync();
    }

    private async Task ReloadPluginsAsync()
    {
        await RunPluginOperationAsync("正在加载插件...", ReloadPluginsInternalAsync);
    }

    public Task InstallFromDirectoryAsync(string sourceDir)
        => RunPluginOperationAsync("正在安装插件...", () => InstallFromDirectoryInternalAsync(sourceDir));

    public Task InstallFromZipAsync(string zipPath)
        => RunPluginOperationAsync("正在安装插件...", () => InstallFromZipInternalAsync(zipPath));

    public Task UninstallPluginAsync(string pluginId)
        => RunPluginOperationAsync("正在卸载插件...", () => UninstallPluginInternalAsync(pluginId));

    public Task SetPluginEnabledFromUiAsync(string pluginId, bool enabled)
        => SetPluginEnabledAsync(pluginId, enabled);

    private async Task RunPluginOperationAsync(string busyText, Func<Task> action)
    {
        // Block (do not queue) while another plugin operation is running.
        if (Interlocked.CompareExchange(ref _busyFlag, 1, 0) != 0)
        {
            StatusText = "Busy: " + BusyText;
            return;
        }

        IsBusy = true;
        BusyText = busyText;

        await _reloadGate.WaitAsync();
        try
        {
            await action();
        }
        finally
        {
            _reloadGate.Release();

            BusyText = string.Empty;
            IsBusy = false;
            Interlocked.Exchange(ref _busyFlag, 0);
        }
    }

    private async Task ReloadPluginsInternalAsync()
    {
        try
        {
            StatusText = $"Loading plugins from: {_pluginsRoot}";
            Console.WriteLine($"[Workbench] Loading plugins from: {_pluginsRoot}");
            Directory.CreateDirectory(_pluginsRoot);

            await UnloadCurrentPluginsInternalAsync();
            await RefreshPluginListAsync();

            _loadedPlugins = await _pluginManager.LoadAllAsync(_pluginsRoot, CancellationToken.None);
            await _pluginManager.StartAllAsync(_loadedPlugins, CancellationToken.None);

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

    public async Task ShutdownCleanupAsync()
    {
        // Best-effort; not relied upon for cleanup because process exit may not await async handlers.
        try
        {
            await UnloadCurrentPluginsInternalAsync();
            await _pluginManager.CleanupShadowCacheAsync(_pluginsRoot, CancellationToken.None);
        }
        catch
        {
        }
    }

    private async Task UnloadCurrentPluginsInternalAsync()
    {
        // Release UI references to plugin types before attempting to unload.
        SelectedView = null;
        Views.Clear();
        SelectedTab = null;
        OpenTabs.Clear();

        if (_loadedPlugins.Count == 0)
            return;

        await _pluginManager.StopAllAsync(_loadedPlugins, CancellationToken.None);
        foreach (var p in _loadedPlugins)
        {
            try { p.LoadContext.Unload(); } catch { }
        }

        _loadedPlugins = Array.Empty<LoadedPlugin>();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private async Task RefreshPluginListAsync()
    {
        IReadOnlyList<DiscoveredPlugin> discovered;
        try
        {
            discovered = await _pluginManager.DiscoverAsync(_pluginsRoot, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Workbench] Discover failed: {ex}");
            discovered = Array.Empty<DiscoveredPlugin>();
        }

        Plugins.Clear();
        foreach (var p in discovered.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase))
        {
            Plugins.Add(new PluginItemVm(
                manifest: p.Manifest,
                isEnabled: p.IsEnabled,
                setEnabledAsync: SetPluginEnabledAsync,
                uninstallAsync: UninstallPluginAsync));
        }
    }

    private async Task SetPluginEnabledAsync(string pluginId, bool enabled)
    {
        await RunPluginOperationAsync(
            enabled ? "正在启用插件..." : "正在禁用插件...",
            async () =>
            {
                try
                {
                    if (enabled)
                        await _pluginManager.EnableAsync(pluginId, _pluginsRoot, CancellationToken.None);
                    else
                        await _pluginManager.DisableAsync(pluginId, _pluginsRoot, CancellationToken.None);

                    await ReloadPluginsInternalAsync();
                }
                catch (Exception ex)
                {
                    StatusText = $"Failed to {(enabled ? "enable" : "disable")} '{pluginId}': {ex.Message}";
                }
            });
    }

    private async Task InstallFromDirectoryInternalAsync(string sourceDir)
    {
        try
        {
            StatusText = $"Installing plugin from folder: {sourceDir}";
            await UnloadCurrentPluginsInternalAsync();
            var manifest = await _pluginManager.InstallFromDirectoryAsync(sourceDir, _pluginsRoot, overwrite: true, CancellationToken.None);
            StatusText = $"Installed: {manifest.Id} ({manifest.Version})";
            await ReloadPluginsInternalAsync();
        }
        catch (Exception ex)
        {
            StatusText = "Install failed: " + ex.Message;
        }
    }

    private async Task InstallFromZipInternalAsync(string zipPath)
    {
        try
        {
            StatusText = $"Installing plugin from zip: {zipPath}";
            await UnloadCurrentPluginsInternalAsync();
            var manifest = await _pluginManager.InstallFromZipAsync(zipPath, _pluginsRoot, overwrite: true, CancellationToken.None);
            StatusText = $"Installed: {manifest.Id} ({manifest.Version})";
            await ReloadPluginsInternalAsync();
        }
        catch (Exception ex)
        {
            StatusText = "Install failed: " + ex.Message;
        }
    }

    private async Task UninstallPluginInternalAsync(string pluginId)
    {
        try
        {
            StatusText = $"Uninstalling: {pluginId}";
            await UnloadCurrentPluginsInternalAsync();
            await _pluginManager.UninstallAsync(pluginId, _pluginsRoot, CancellationToken.None);
            StatusText = $"Uninstalled: {pluginId}";
            await ReloadPluginsInternalAsync();
        }
        catch (Exception ex)
        {
            StatusText = "Uninstall failed: " + ex.Message;
        }
    }

    partial void OnIsPluginPanelVisibleChanged(bool value)
    {
        PluginPanelWidth = value ? new GridLength(PluginPanelExpandedWidth) : new GridLength(0);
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
