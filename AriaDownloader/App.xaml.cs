using System.Windows;
using AriaDownloader.Services;
using AriaDownloader.Shared;

namespace AriaDownloader;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Built-in WPF Fluent (Windows 11) theme: follows the system light/dark
        // setting and accent colour.
        ThemeMode = ThemeMode.System;
        base.OnStartup(e);

        var args = e.Args.Select(a => a.ToLowerInvariant()).ToList();
        if (args.Contains("--uninstall"))
        {
            var quiet = args.Contains("--quiet") || args.Contains("/s");
            var removeData = args.Contains("--remove-data");
            if (!quiet)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var dlg = new ConfirmDialog(
                    $"Uninstall {InstallInfo.ProductName}?",
                    "The app will be removed from this PC. Files you downloaded stay where they are.",
                    "Also remove settings and the download list",
                    "Uninstall");
                if (dlg.ShowDialog() != true) { Shutdown(); return; }
                removeData = dlg.IsChecked;
            }
            Uninstaller.Run(removeData);
            Shutdown();
            return;
        }

        new MainWindow().Show();
    }
}
