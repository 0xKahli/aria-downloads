using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AriaDownloader.Models;

public sealed class DownloadItem(string gid) : INotifyPropertyChanged
{
    public static readonly string[] Keys =
    [
        "gid", "status", "totalLength", "completedLength", "downloadSpeed", "uploadSpeed",
        "connections", "numSeeders", "errorMessage", "dir", "files", "bittorrent",
    ];

    public string Gid { get; } = gid;
    public DateTime Added { get; } = DateTime.Now;

    public string Status { get; private set; } = "waiting";
    public string Name { get; private set; } = "";
    public long TotalLength { get; private set; }
    public long CompletedLength { get; private set; }
    public long DownloadSpeed { get; private set; }
    public long UploadSpeed { get; private set; }
    public int Connections { get; private set; }
    public string ErrorMessage { get; private set; } = "";
    public string Dir { get; private set; } = "";
    /// <summary>The file (or, for multi-file torrents, the folder) that was downloaded.</summary>
    public string TargetPath { get; private set; } = "";
    public IReadOnlyList<string> Files { get; private set; } = [];
    public IReadOnlyList<string> Uris { get; private set; } = [];
    public bool IsTorrent { get; private set; }
    public string? TorrentName { get; private set; }

    // ---- derived, bound in the UI ----
    public bool IsComplete => Status == "complete";
    public bool IsError => Status is "error" or "removed";
    public bool IsPaused => Status == "paused";
    public bool IsRunning => Status is "active" or "waiting";
    public bool IsSeeding => Status == "active" && IsTorrent && TotalLength > 0 && CompletedLength >= TotalLength;
    public bool CanRetry => IsError && !IsTorrent && Uris.Count > 0;

    public string Category => Status switch
    {
        "active" or "waiting" => "downloading",
        "paused" => "paused",
        "complete" => "completed",
        _ => "failed",
    };

    public double Progress => TotalLength > 0 ? CompletedLength * 100.0 / TotalLength : (IsComplete ? 100 : 0);
    public bool IsIndeterminate => Status == "active" && TotalLength == 0;

    public string StatusText => Status switch
    {
        "active" when IsSeeding => "Seeding",
        "active" when TotalLength == 0 => "Connecting…",
        "active" => $"{Progress:0}%",
        "waiting" => "Queued",
        "paused" => "Paused",
        "complete" => "Completed",
        "removed" => "Cancelled",
        _ => "Failed",
    };

    public string SpeedText => Status == "active"
        ? (IsSeeding ? $"↑ {Format.Bytes(UploadSpeed)}/s" : $"{Format.Bytes(DownloadSpeed)}/s")
        : "";

    public string DetailText
    {
        get
        {
            if (IsComplete) return $"{Format.Bytes(TotalLength)} • {Dir}";
            if (IsError) return string.IsNullOrEmpty(ErrorMessage) ? "The download stopped." : ErrorMessage;
            var size = TotalLength > 0
                ? $"{Format.Bytes(CompletedLength)} of {Format.Bytes(TotalLength)}"
                : Format.Bytes(CompletedLength);
            if (Status != "active" || IsSeeding) return size;
            var eta = DownloadSpeed > 0 && TotalLength > 0
                ? Format.Duration(TimeSpan.FromSeconds((TotalLength - CompletedLength) / (double)DownloadSpeed)) + " left"
                : "";
            var conns = Connections == 1 ? "1 connection" : $"{Connections} connections";
            return string.Join(" • ", new[] { size, eta, conns }.Where(s => s.Length > 0));
        }
    }

    public string Glyph
    {
        get
        {
            if (IsTorrent && Files.Count > 1) return ""; // folder
            var ext = Path.GetExtension(Name).ToLowerInvariant();
            return ext switch
            {
                ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" or ".wmv" or ".m4v" or ".flv" => "",
                ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg" or ".aac" or ".opus" or ".wma" => "",
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".svg" or ".heic" => "",
                ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".xz" or ".bz2" or ".zst" => "",
                ".exe" or ".msi" or ".msix" or ".appx" or ".msixbundle" => "",
                ".iso" or ".img" or ".vhd" or ".vhdx" => "",
                ".pdf" => "",
                ".doc" or ".docx" or ".txt" or ".rtf" or ".md" => "",
                _ => IsTorrent ? "" : "",
            };
        }
    }

    public void Update(JsonElement e)
    {
        Status = Str(e, "status");
        TotalLength = Num(e, "totalLength");
        CompletedLength = Num(e, "completedLength");
        DownloadSpeed = Num(e, "downloadSpeed");
        UploadSpeed = Num(e, "uploadSpeed");
        Connections = (int)Num(e, "connections");
        ErrorMessage = Str(e, "errorMessage");
        Dir = Str(e, "dir");

        var files = new List<string>();
        var uris = new List<string>();
        if (e.TryGetProperty("files", out var fs) && fs.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fs.EnumerateArray())
            {
                var p = Str(f, "path");
                if (p.Length > 0) files.Add(p.Replace('/', '\\'));
                if (f.TryGetProperty("uris", out var us) && us.ValueKind == JsonValueKind.Array)
                    foreach (var u in us.EnumerateArray())
                    {
                        var uri = Str(u, "uri");
                        if (uri.Length > 0 && !uris.Contains(uri)) uris.Add(uri);
                    }
            }
        }
        Files = files;
        Uris = uris;

        TorrentName = null;
        IsTorrent = e.TryGetProperty("bittorrent", out var bt);
        if (IsTorrent && bt.TryGetProperty("info", out var info))
            TorrentName = Str(info, "name");

        var first = files.FirstOrDefault() ?? "";
        if (!string.IsNullOrEmpty(TorrentName))
        {
            Name = TorrentName;
            TargetPath = files.Count > 1 ? Path.Combine(Dir, TorrentName) : first;
        }
        else if (first.Length > 0)
        {
            Name = Path.GetFileName(first);
            TargetPath = first;
        }
        else
        {
            Name = NameFromUri(uris.FirstOrDefault()) ?? (IsTorrent ? "Fetching torrent metadata…" : Gid);
            TargetPath = "";
        }
        if (Name.StartsWith("[METADATA]", StringComparison.Ordinal)) Name = "Fetching torrent metadata…";

        OnPropertyChanged(string.Empty); // refresh every binding
        OnPropertyChanged(nameof(Category)); // explicit, for live filtering
    }

    static string? NameFromUri(string? uri)
    {
        if (uri is null || !Uri.TryCreate(uri, UriKind.Absolute, out var u)) return null;
        var last = Uri.UnescapeDataString(u.Segments.LastOrDefault() ?? "").Trim('/');
        return last.Length > 0 ? last : u.Host;
    }

    static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static long Num(JsonElement e, string key) => long.TryParse(Str(e, key), out var n) ? n : 0;

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class Format
{
    static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(long bytes)
    {
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < Units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{v:0} {Units[i]}" : $"{v:0.#} {Units[i]}";
    }

    public static string Duration(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return $"{Math.Max(1, (int)t.TotalSeconds)} sec";
        if (t.TotalMinutes < 60) return $"{(int)t.TotalMinutes} min";
        if (t.TotalHours < 24) return $"{(int)t.TotalHours} hr {t.Minutes} min";
        return $"{(int)t.TotalDays} days";
    }
}
