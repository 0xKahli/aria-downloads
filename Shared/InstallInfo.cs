using System.IO;

namespace AriaDownloader.Shared;

/// <summary>Install layout shared by the app (for uninstall) and the setup program.</summary>
public static class InstallInfo
{
    public const string ProductName = "Aria Downloads";
    public const string Publisher = "Aria Downloads";
    public const string ExeName = "AriaDownloader.exe";
    public const string ProcessName = "AriaDownloader";
    public const string ManifestName = "install.manifest";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AriaDownloader";

    /// <summary>Per-user install: no admin rights or UAC prompt needed.</summary>
    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Aria Downloads");

    public static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductName + ".lnk");

    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ProductName + ".lnk");

    /// <summary>Where the app keeps its settings and download session.</summary>
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AriaDownloader");
}
