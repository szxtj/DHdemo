using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DH.Client.App.ViewModels;
using DH.Client.App.ViewModels.Workbench;

namespace DH.Client.App.Views;

public partial class WorkbenchWindow : Window
{
    private WorkbenchWindowViewModel? _vm;

    public WorkbenchWindow()
    {
        Console.WriteLine("[Workbench] WorkbenchWindow created");
        InitializeComponent();

        DataContextChanged += (_, __) => AttachVm();
        AttachVm();
    }

    private void AttachVm()
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = DataContext as WorkbenchWindowViewModel;
        if (_vm is null)
        {
            ApplyBusyState(false);
            return;
        }

        _vm.PropertyChanged += OnVmPropertyChanged;
        ApplyBusyState(_vm.IsBusy);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkbenchWindowViewModel.IsBusy))
            ApplyBusyState(_vm?.IsBusy == true);
    }

    private void ApplyBusyState(bool isBusy)
    {
        // Overlay blocks input; this adds blur + disables keyboard interaction.
        MainContent.IsEnabled = !isBusy;
        MainContent.Effect = isBusy ? new BlurEffect { Radius = 8 } : null;
        MainContent.Opacity = isBusy ? 0.55 : 1.0;
    }

    private async void OnInstallFromFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not WorkbenchWindowViewModel vm)
            return;

        var options = new FolderPickerOpenOptions
        {
            Title = "选择插件文件夹（包含 plugin.json）",
            AllowMultiple = false,
        };

        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        var folder = folders.FirstOrDefault();
        if (folder is null)
            return;

        await vm.InstallFromDirectoryAsync(folder.Path.LocalPath);
    }

    private async void OnInstallFromZipClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not WorkbenchWindowViewModel vm)
            return;

        var options = new FilePickerOpenOptions
        {
            Title = "选择插件 Zip 包",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Zip") { Patterns = ["*.zip"] },
                FilePickerFileTypes.All
            ]
        };

        var files = await StorageProvider.OpenFilePickerAsync(options);
        var file = files.FirstOrDefault();
        if (file is null)
            return;

        await vm.InstallFromZipAsync(file.Path.LocalPath);
    }

    private void OnOpenPluginsFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var pluginsDir = Path.Combine(AppContext.BaseDirectory, "Plugins");
        Directory.CreateDirectory(pluginsDir);

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = pluginsDir,
                UseShellExecute = true,
            });
        }
        catch
        {
            // ignore
        }
    }

    private async void OnPluginEnabledClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not WorkbenchWindowViewModel vm)
            return;

        if (sender is not CheckBox cb)
            return;

        if (cb.DataContext is not PluginItemVm plugin)
            return;

        await vm.SetPluginEnabledFromUiAsync(plugin.Id, cb.IsChecked == true);
    }
}
