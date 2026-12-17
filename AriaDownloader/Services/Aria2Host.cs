using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace AriaDownloader.Services;

/// <summary>Starts a private aria2c instance with RPC enabled and owns its lifetime.</summary>
public sealed class Aria2Host : IDisposable
{
    Process? _process;
    public Aria2Client? Client { get; private set; }
    public string Version { get; private set; } = "";
    public bool HasExited => _process is null || _process.HasExited;

    public static string? FindExecutable(string? configured)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured)) candidates.Add(configured);

        var appDir = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(appDir, "aria2c.exe"));
        candidates.Add(Path.Combine(appDir, "aria2", "aria2c.exe"));

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), "aria2c.exe")); } catch { }
        }

        // winget / scoop / chocolatey install locations (PATH may be stale for this process)
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        candidates.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "aria2c.exe"));
        candidates.Add(Path.Combine(profile, "scoop", "shims", "aria2c.exe"));
        candidates.Add(@"C:\ProgramData\chocolatey\bin\aria2c.exe");
        var wingetPackages = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            try
            {
                candidates.AddRange(Directory.EnumerateDirectories(wingetPackages, "aria2*")
                    .SelectMany(d => Directory.EnumerateFiles(d, "aria2c.exe", SearchOption.AllDirectories)));
            }
            catch { }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task StartAsync(string exe, AppSettings settings)
    {
        Directory.CreateDirectory(AppSettings.DataFolder);
        var port = GetFreePort();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        var args = new List<string>
        {
            "--enable-rpc=true",
            "--rpc-listen-all=false",
            $"--rpc-listen-port={port}",
            $"--rpc-secret={secret}",
            $"--stop-with-process={Environment.ProcessId}",
            $"--dir={settings.DownloadFolder}",
            "--continue=true",
            "--auto-file-renaming=true",
            "--allow-overwrite=false",
            $"--max-concurrent-downloads={settings.MaxConcurrentDownloads}",
            $"--max-connection-per-server={settings.ConnectionsPerServer}",
            $"--split={settings.ConnectionsPerServer}",
            "--min-split-size=1M",
            $"--max-overall-download-limit={settings.SpeedLimitKiB}K",
            "--file-allocation=none",
            "--disk-cache=32M",
            $"--save-session={AppSettings.SessionFile}",
            "--save-session-interval=15",
            "--summary-interval=0",
            "--console-log-level=error",
        };
        if (!settings.SeedTorrents) args.Add("--seed-time=0");
        if (File.Exists(AppSettings.SessionFile)) args.Add($"--input-file={AppSettings.SessionFile}");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppSettings.DataFolder,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        _process = Process.Start(psi) ?? throw new InvalidOperationException("aria2c could not be started.");
        Client = new Aria2Client(port, secret);

        // Wait until the RPC server is accepting requests.
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (true)
        {
            if (_process.HasExited)
                throw new InvalidOperationException($"aria2c exited immediately (code {_process.ExitCode}). Check that the download folder exists and the settings are valid.");
            try
            {
                var v = await Client.CallAsync("aria2.getVersion");
                Version = v.GetProperty("version").GetString() ?? "";
                return;
            }
            catch when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(150);
            }
        }
    }

    /// <summary>Saves the session (so unfinished downloads come back next launch) and stops aria2.</summary>
    public void Shutdown()
    {
        if (Client is null || HasExited) return;
        try
        {
            Task.Run(async () =>
            {
                await Client.CallAsync("aria2.saveSession").ConfigureAwait(false);
                await Client.CallAsync("aria2.forceShutdown").ConfigureAwait(false);
            }).Wait(TimeSpan.FromSeconds(3));
            _process?.WaitForExit(3000);
        }
        catch { }
    }

    static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public void Dispose()
    {
        Shutdown();
        try { if (_process is { HasExited: false }) _process.Kill(); } catch { }
        _process?.Dispose();
        Client?.Dispose();
    }
}
