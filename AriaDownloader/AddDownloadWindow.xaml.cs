using System.IO;
using System.Windows;
using System.Windows.Controls;
using AriaDownloader.Services;
using Microsoft.Win32;

namespace AriaDownloader;

public sealed record AddRequest(
    IReadOnlyList<string> Uris, string? File, string Folder, string? FileName, int Connections, bool StartPaused);

public partial class AddDownloadWindow : Window
{
    string? _file;
    public AddRequest? Request { get; private set; }

    public AddDownloadWindow(AppSettings settings, string? urls, string? file)
    {
        InitializeComponent();
        FolderBox.Text = settings.DownloadFolder;
        for (var i = 1; i <= 16; i++) ConnectionsBox.Items.Add(i);
        ConnectionsBox.SelectedItem = Math.Clamp(settings.ConnectionsPerServer, 1, 16);
        if (urls is not null) UrlBox.Text = urls.Trim() + Environment.NewLine;
        SetFile(file);
        Loaded += (_, _) => { UrlBox.Focus(); UrlBox.CaretIndex = UrlBox.Text.Length; };
    }

    public static bool IsSupportedUri(string s) =>
        s.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase) ||
        (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ftp" or "sftp");

    List<string> Lines() => UrlBox.Text
        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToList();

    void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (OkButton is null) return; // still inside InitializeComponent
        UrlHint.Visibility = UrlBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var lines = Lines();
        var valid = lines.All(IsSupportedUri);
        OkButton.IsEnabled = (lines.Count > 0 || _file is not null) && valid && FolderBox.Text.Trim().Length > 0;
        UrlBox.ToolTip = valid ? null : "One of the links isn't a supported HTTP, FTP, SFTP or magnet link.";
        if (NameBox is not null) NameBox.IsEnabled = lines.Count <= 1 && _file is null;
    }

    void SetFile(string? file)
    {
        _file = file;
        TorrentLabel.Text = file is null ? "" : Path.GetFileName(file);
        ClearTorrent.Visibility = file is null ? Visibility.Collapsed : Visibility.Visible;
        Input_Changed(UrlBox, null!);
    }

    void BrowseTorrent_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Torrent and Metalink files|*.torrent;*.metalink;*.meta4|All files|*.*" };
        if (dlg.ShowDialog(this) == true) SetFile(dlg.FileName);
    }

    void ClearTorrent_Click(object sender, RoutedEventArgs e) => SetFile(null);

    void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose where to save downloads" };
        if (Directory.Exists(FolderBox.Text)) dlg.InitialDirectory = FolderBox.Text;
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim();
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Can't use this folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var name = NameBox.IsEnabled ? NameBox.Text.Trim() : "";
        Request = new AddRequest(Lines(), _file, folder, name.Length > 0 ? name : null,
            (int)ConnectionsBox.SelectedItem, StartBox.IsChecked != true);
        DialogResult = true;
    }
}
