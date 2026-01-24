using System;
using System.IO;
using System.Threading;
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

            // Ensure last run shadow cache is removed on startup.
            var pluginsRoot = Path.Combine(AppContext.BaseDirectory, "Plugins");
            var shadowRoot = Path.Combine(pluginsRoot, ".shadow");
            TryDeleteDirectoryWithRetries(shadowRoot);

            var vm = new ViewModels.WorkbenchWindowViewModel();
            desktop.MainWindow = new Views.WorkbenchWindow
            {
                DataContext = vm
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void TryDeleteDirectoryWithRetries(string dir, int maxAttempts = 6, int initialDelayMs = 30)
    {
        if (!Directory.Exists(dir))
            return;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
            }
            catch (UnauthorizedAccessException) when (attempt < maxAttempts)
            {
            }

            Thread.Sleep(initialDelayMs * attempt * attempt);
        }

        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}