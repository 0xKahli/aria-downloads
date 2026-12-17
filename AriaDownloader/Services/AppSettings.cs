using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AriaDownloader.Services;

public sealed class AppSettings
{
    public string DownloadFolder { get; set; } = GetDownloadsFolder();
    public int MaxConcurrentDownloads { get; set; } = 3;
    public int ConnectionsPerServer { get; set; } = 16;
    /// <summary>Overall download limit in KiB/s, 0 = unlimited.</summary>
    public int SpeedLimitKiB { get; set; }
    public bool SeedTorrents { get; set; }
    public string? Aria2Path { get; set; }

    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AriaDownloader");

    static string FilePath => Path.Combine(DataFolder, "settings.json");
    public static string SessionFile => Path.Combine(DataFolder, "session.txt");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* corrupt settings: fall back to defaults */ }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out string path);

    static string GetDownloadsFolder()
    {
        try
        {
            if (SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out var p) == 0) return p;
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
}
