using System.Diagnostics;
using System.IO;
using System.Text;
using AriaDownloader.Shared;
using Microsoft.Win32;

namespace AriaDownloader.Services;

/// <summary>
/// Runs when Windows' "Uninstall" calls <c>AriaDownloader.exe --uninstall</c>.
/// Removes shortcuts and the Apps list entry, then hands file deletion to a small
/// batch script that waits for this process to exit (an exe can't delete itself).
/// Only files listed in install.manifest are deleted, so nothing the user put in
/// the folder is touched.
/// </summary>
public static class Uninstaller
{
    public static void Run(bool removeUserData)
    {
        var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var self = Environment.ProcessId;

        // Stop other running copies (and the aria2 they started from this folder).
        foreach (var p in Process.GetProcessesByName(InstallInfo.ProcessName).Where(p => p.Id != self))
            Stop(p);
        foreach (var p in Process.GetProcessesByName("aria2c"))
        {
            try
            {
                if (p.MainModule?.FileName?.StartsWith(installDir, StringComparison.OrdinalIgnoreCase) == true) Stop(p);
            }
            catch { }
        }

        TryDelete(InstallInfo.StartMenuShortcut);
        TryDelete(InstallInfo.DesktopShortcut);
        try { Registry.CurrentUser.DeleteSubKeyTree(InstallInfo.UninstallKey, false); } catch { }

        if (removeUserData)
        {
            try { Directory.Delete(InstallInfo.DataDir, true); } catch { }
        }

        var manifest = Path.Combine(installDir, InstallInfo.ManifestName);
        if (!File.Exists(manifest)) return; // not an installed copy: nothing more to remove

        var files = File.ReadAllLines(manifest)
            .Where(l => l.Length > 0 && !l.Contains(".."))
            .Select(l => Path.Combine(installDir, l))
            .Append(manifest)
            .ToList();
        var dirs = files.Select(Path.GetDirectoryName).OfType<string>()
            .Where(d => d.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(d => d.Length) // deepest first
            .ToList();

        var script = new StringBuilder();
        script.AppendLine("@echo off");
        script.AppendLine(":wait");
        script.AppendLine($"tasklist /fi \"PID eq {self}\" 2>nul | find \"{self}\" >nul && (ping -n 2 127.0.0.1 >nul & goto wait)");
        script.AppendLine("ping -n 2 127.0.0.1 >nul");
        foreach (var f in files) script.AppendLine($"del /f /q \"{f}\" >nul 2>&1");
        foreach (var d in dirs) script.AppendLine($"rmdir \"{d}\" >nul 2>&1"); // only removes empty folders
        script.AppendLine("(goto) 2>nul & del \"%~f0\"");

        var bat = Path.Combine(Path.GetTempPath(), $"AriaDownloads-uninstall-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(bat, script.ToString(), Encoding.Default);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{bat}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    static void Stop(Process p)
    {
        try
        {
            p.CloseMainWindow();
            if (!p.WaitForExit(4000)) { p.Kill(true); p.WaitForExit(3000); }
        }
        catch { }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
