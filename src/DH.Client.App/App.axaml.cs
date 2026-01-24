using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace DH.Client.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Console.WriteLine("[Workbench] Starting WorkbenchWindow...");
            desktop.MainWindow = new Views.WorkbenchWindow
            {
                DataContext = new ViewModels.WorkbenchWindowViewModel()
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}