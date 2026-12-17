using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using AriaDownloader.Shared;
using Microsoft.Win32;

namespace AriaDownloader.Setup;

public sealed record InstallerOptions(string InstallDir, bool DesktopShortcut)
{
    public static InstallerOptions Default => new(ExistingInstallDir() ?? InstallInfo.DefaultInstallDir, true);

    public static string? ExistingInstallDir()
    {
        using var key = Registry.CurrentUser.OpenSubKey(InstallInfo.UninstallKey);
        var dir = key?.GetValue("InstallLocation") as string;
        return dir is not null && File.Exists(Path.Combine(dir, InstallInfo.ExeName)) ? dir : null;
    }

    public static string? InstalledVersion()
    {
        using var key = Registry.CurrentUser.OpenSubKey(InstallInfo.UninstallKey);
        return ExistingInstallDir() is null ? null : key?.GetValue("DisplayVersion") as string;
    }
}

public readonly record struct InstallProgress(double Fraction, string Message);

public static class Installer
{
    public static string Version =>
        typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public static bool HasPayload =>
        typeof(Installer).Assembly.GetManifestResourceInfo("payload.zip") is not null;

    public static void Install(InstallerOptions o, IProgress<InstallProgress>? progress)
    {
        var dir = Path.GetFullPath(o.InstallDir);
        var exe = Path.Combine(dir, InstallInfo.ExeName);

        progress?.Report(new(0, "Closing Aria Downloads if it's open…"));
        CloseRunningApp();

        Directory.CreateDirectory(dir);
        using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
                            ?? throw new InvalidOperationException("This setup file is damaged (no payload). Download it again.");
        using var zip = new ZipArchive(payload, ZipArchiveMode.Read);

        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        long total = entries.Sum(e => e.Length), done = 0;
        var installed = new List<string>(entries.Count);

        foreach (var entry in entries)
        {
            var target = Path.GetFullPath(Path.Combine(dir, entry.FullName));
            if (!target.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue; // never write outside the install folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retry(() => entry.ExtractToFile(target, overwrite: true));
            installed.Add(entry.FullName.Replace('/', '\\'));
            done += entry.Length;
            progress?.Report(new(total == 0 ? 1 : 0.95 * done / total, $"Copying files… {installed.Count} of {entries.Count}"));
        }

        // Remove files from an older version that the new one no longer ships.
        var manifest = Path.Combine(dir, InstallInfo.ManifestName);
        if (File.Exists(manifest))
        {
            foreach (var old in File.ReadAllLines(manifest).Except(installed, StringComparer.OrdinalIgnoreCase))
            {
                if (old.Contains("..")) continue;
                try { File.Delete(Path.Combine(dir, old)); } catch { }
            }
        }
        File.WriteAllLines(manifest, installed);

        progress?.Report(new(0.97, "Adding shortcuts…"));
        CreateShortcut(InstallInfo.StartMenuShortcut, exe, dir);
        if (o.DesktopShortcut) CreateShortcut(InstallInfo.DesktopShortcut, exe, dir);
        else if (File.Exists(InstallInfo.DesktopShortcut)) File.Delete(InstallInfo.DesktopShortcut);

        progress?.Report(new(0.99, "Registering with Windows…"));
        Register(dir, exe, total);

        progress?.Report(new(1, "Done"));
    }

    static void Register(string dir, string exe, long totalBytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(InstallInfo.UninstallKey);
        key.SetValue("DisplayName", InstallInfo.ProductName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", InstallInfo.Publisher);
        key.SetValue("DisplayIcon", $"\"{exe}\",0");
        key.SetValue("InstallLocation", dir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
        key.SetValue("EstimatedSize", (int)(totalBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void CreateShortcut(string lnk, string target, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = target;
            sc.WorkingDirectory = workDir;
            sc.IconLocation = target + ",0";
            sc.Description = "Download files with aria2";
            sc.Save();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    static void CloseRunningApp()
    {
        foreach (var p in Process.GetProcessesByName(InstallInfo.ProcessName))
        {
            try
            {
                p.CloseMainWindow(); // lets the app save its download session
                if (!p.WaitForExit(5000)) { p.Kill(true); p.WaitForExit(3000); }
            }
            catch { }
        }
    }

    static void Retry(Action a)
    {
        for (var i = 0; ; i++)
        {
            try { a(); return; }
            catch (IOException) when (i < 10) { Thread.Sleep(300); } // file still locked by a closing process
        }
    }

    public static void Launch(string dir) =>
        Process.Start(new ProcessStartInfo(Path.Combine(dir, InstallInfo.ExeName)) { UseShellExecute = true, WorkingDirectory = dir });
}
