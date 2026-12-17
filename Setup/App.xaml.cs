using System.Windows;

namespace AriaDownloader.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeMode = ThemeMode.System;
        base.OnStartup(e);

        var args = e.Args.Select(a => a.ToLowerInvariant()).ToArray();
        var quiet = args.Any(a => a is "/s" or "/quiet" or "--quiet" or "/silent");
        var noShortcut = args.Contains("--no-desktop-shortcut");

        if (quiet)
        {
            // Silent install for scripted deployment: default location, no UI.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Task.Run(() => Installer.Install(InstallerOptions.Default with { DesktopShortcut = !noShortcut }, null))
                .ContinueWith(t => Dispatcher.Invoke(() => Shutdown(t.IsFaulted ? 1 : 0)));
            return;
        }

        new SetupWindow().Show();
    }
}
