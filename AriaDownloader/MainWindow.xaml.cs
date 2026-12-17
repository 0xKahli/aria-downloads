using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using AriaDownloader.Models;
using AriaDownloader.Services;
using Microsoft.Win32;

namespace AriaDownloader;

public partial class MainWindow : Window
{
    readonly ObservableCollection<DownloadItem> _items = [];
    readonly Dictionary<string, DownloadItem> _byGid = [];
    /// <summary>Downloads the user removed while they were running: purge once aria2 has stopped them.</summary>
    readonly Dictionary<string, List<string>?> _pendingRemoval = [];
    readonly ListCollectionView _view;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly List<NavItem> _nav =
    [
        new("all", "All downloads", ""),
        new("downloading", "Downloading", ""),
        new("paused", "Paused", ""),
        new("completed", "Completed", ""),
        new("failed", "Failed", ""),
    ];

    AppSettings _settings = AppSettings.Load();
    Aria2Host? _host;
    string _category = "all";
    string _search = "";
    bool _polling;
    Action? _infoAction1, _infoAction2;

    Aria2Client? Rpc => _host?.Client;

    public MainWindow()
    {
        InitializeComponent();

        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_items);
        _view.Filter = o => o is DownloadItem d
                            && (_category == "all" || d.Category == _category)
                            && (_search.Length == 0 || d.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase));
        _view.IsLiveFiltering = true;
        _view.LiveFilteringProperties.Add(nameof(DownloadItem.Category));
        DownloadList.ItemsSource = _view;

        NavList.ItemsSource = _nav;
        NavList.SelectedIndex = 0;

        _timer.Tick += async (_, _) => await PollAsync();
        Loaded += async (_, _) => await StartAria2Async();
        Closing += (_, _) => { _timer.Stop(); _host?.Dispose(); };
        UpdateUiState();
    }

    // ===================================================================== aria2 lifecycle

    async Task StartAria2Async()
    {
        _timer.Stop();
        _host?.Dispose();
        _host = null;
        _items.Clear();
        _byGid.Clear();
        UpdateUiState();

        var exe = Aria2Host.FindExecutable(_settings.Aria2Path);
        if (exe is null)
        {
            ShowInfo("aria2 wasn't found.", "This app uses aria2c.exe to download. Install it, or tell the app where it is.",
                "Locate aria2c.exe…", LocateAria2,
                "Get aria2", () => OpenUrl("https://github.com/aria2/aria2/releases/latest"));
            VersionText.Text = "aria2 not running";
            return;
        }

        try
        {
            Directory.CreateDirectory(_settings.DownloadFolder);
            _host = new Aria2Host();
            await _host.StartAsync(exe, _settings);
            HideInfo();
            VersionText.Text = $"aria2 {_host.Version}";
            await PollAsync();
            _timer.Start();
        }
        catch (Exception ex)
        {
            _host?.Dispose();
            _host = null;
            ShowInfo("aria2 couldn't start.", ex.Message, "Try again", () => _ = StartAria2Async(), "Settings", OpenSettings);
            VersionText.Text = "aria2 not running";
        }
    }

    void LocateAria2()
    {
        var dlg = new OpenFileDialog { Title = "Locate aria2c.exe", Filter = "aria2c|aria2c.exe|Programs|*.exe", FileName = "aria2c.exe" };
        if (dlg.ShowDialog(this) != true) return;
        _settings.Aria2Path = dlg.FileName;
        _settings.Save();
        _ = StartAria2Async();
    }

    async Task PollAsync()
    {
        if (_polling || Rpc is null) return;
        _polling = true;
        try
        {
            var rpc = Rpc;
            var active = rpc.CallAsync("aria2.tellActive", (object)DownloadItem.Keys); // cast: don't spread into params
            var waiting = rpc.CallAsync("aria2.tellWaiting", 0, 1000, DownloadItem.Keys);
            var stopped = rpc.CallAsync("aria2.tellStopped", 0, 1000, DownloadItem.Keys);
            var stat = rpc.CallAsync("aria2.getGlobalStat");
            await Task.WhenAll(active, waiting, stopped, stat);

            var seen = new HashSet<string>();
            foreach (var (list, isStopped) in new[] { (active.Result, false), (waiting.Result, false), (stopped.Result, true) })
            {
                foreach (var e in list.EnumerateArray())
                {
                    var gid = e.GetProperty("gid").GetString()!;
                    if (_pendingRemoval.TryGetValue(gid, out var files))
                    {
                        if (isStopped)
                        {
                            _pendingRemoval.Remove(gid);
                            _ = SafeCall("aria2.removeDownloadResult", gid);
                            if (files is not null) DeleteFilesInBackground(files);
                        }
                        continue;
                    }
                    seen.Add(gid);
                    if (!_byGid.TryGetValue(gid, out var item))
                    {
                        item = new DownloadItem(gid);
                        _byGid[gid] = item;
                        item.Update(e);
                        _items.Insert(0, item);
                    }
                    else item.Update(e);
                }
            }
            foreach (var gone in _byGid.Keys.Where(g => !seen.Contains(g)).ToList())
            {
                _items.Remove(_byGid[gone]);
                _byGid.Remove(gone);
            }

            var s = stat.Result;
            DownSpeedText.Text = Format.Bytes(long.Parse(s.GetProperty("downloadSpeed").GetString()!)) + "/s";
            UpSpeedText.Text = Format.Bytes(long.Parse(s.GetProperty("uploadSpeed").GetString()!)) + "/s";
            UpdateUiState();
        }
        catch (Exception ex)
        {
            if (_host is null || _host.HasExited)
            {
                _timer.Stop();
                ShowInfo("aria2 stopped unexpectedly.", "", "Restart", () => _ = StartAria2Async(), null, null);
                VersionText.Text = "aria2 not running";
            }
            else Debug.WriteLine(ex);
        }
        finally { _polling = false; }
    }

    async Task<bool> SafeCall(string method, params object[] args)
    {
        if (Rpc is null) return false;
        try { await Rpc.CallAsync(method, args); return true; }
        catch (Exception ex) { Debug.WriteLine($"{method}: {ex.Message}"); return false; }
    }

    // ===================================================================== UI state

    void UpdateUiState()
    {
        foreach (var n in _nav)
            n.Count = n.Key == "all" ? _items.Count : _items.Count(i => i.Category == n.Key);

        var running = _items.Count(i => i.IsRunning);
        var active = _items.Where(i => i.Status == "active" && !i.IsSeeding).ToList();
        SummaryText.Text = running switch
        {
            0 => _items.Count == 0 ? "" : "Nothing downloading",
            1 => "1 download in progress",
            _ => $"{running} downloads in progress",
        };

        // Taskbar progress, like Explorer's copy dialog.
        var total = active.Sum(i => i.TotalLength);
        if (active.Count == 0) Taskbar.ProgressState = TaskbarItemProgressState.None;
        else if (total == 0) Taskbar.ProgressState = TaskbarItemProgressState.Indeterminate;
        else
        {
            Taskbar.ProgressState = TaskbarItemProgressState.Normal;
            Taskbar.ProgressValue = active.Sum(i => i.CompletedLength) / (double)total;
        }

        var connected = Rpc is not null;
        var visibleCount = _view.Count;
        EmptyState.Visibility = visibleCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_search.Length > 0) { EmptyTitle.Text = "No results"; EmptyText.Text = $"Nothing matches \"{_search}\"."; }
        else if (_category == "all") { EmptyTitle.Text = "No downloads yet"; EmptyText.Text = "Select New download, paste a link with Ctrl+V, or drop a link or .torrent file here."; }
        else { EmptyTitle.Text = $"No {_nav.First(n => n.Key == _category).Title.ToLowerInvariant()} downloads"; EmptyText.Text = ""; }

        AddButton.IsEnabled = connected;
        PauseAllButton.IsEnabled = connected && running > 0;
        ResumeAllButton.IsEnabled = connected && _items.Any(i => i.IsPaused);
        ClearButton.IsEnabled = connected && _items.Any(i => i.IsComplete || i.IsError);
        UpdateSelectionCommands();
    }

    List<DownloadItem> Selected => DownloadList.SelectedItems.Cast<DownloadItem>().ToList();

    void UpdateSelectionCommands()
    {
        var sel = Selected;
        var connected = Rpc is not null;
        ResumeButton.IsEnabled = connected && sel.Any(i => i.IsPaused || i.CanRetry);
        PauseButton.IsEnabled = connected && sel.Any(i => i.IsRunning);
        RemoveButton.IsEnabled = connected && sel.Count > 0;
        FolderButton.IsEnabled = sel.Count == 1;
    }

    void ShowInfo(string title, string message, string? action1, Action? onAction1, string? action2, Action? onAction2)
    {
        InfoTitle.Text = title;
        InfoMessage.Text = message;
        InfoAction1.Content = action1;
        InfoAction1.Visibility = action1 is null ? Visibility.Collapsed : Visibility.Visible;
        InfoAction2.Content = action2;
        InfoAction2.Visibility = action2 is null ? Visibility.Collapsed : Visibility.Visible;
        _infoAction1 = onAction1;
        _infoAction2 = onAction2;
        InfoBar.Visibility = Visibility.Visible;
        UpdateUiState();
    }

    void HideInfo() => InfoBar.Visibility = Visibility.Collapsed;
    void InfoAction1_Click(object sender, RoutedEventArgs e) => _infoAction1?.Invoke();
    void InfoAction2_Click(object sender, RoutedEventArgs e) => _infoAction2?.Invoke();

    void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not NavItem n) return;
        _category = n.Key;
        PageTitle.Text = n.Title;
        _view.Refresh();
        UpdateUiState();
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        _view?.Refresh();
        if (IsLoaded) UpdateUiState();
    }

    void DownloadList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionCommands();

    // ===================================================================== adding

    void Add_Click(object sender, RoutedEventArgs e) => ShowAddDialog(null, null);

    void ShowAddDialog(string? urls, string? file)
    {
        if (Rpc is null) return;
        var dlg = new AddDownloadWindow(_settings, urls, file) { Owner = this };
        if (dlg.ShowDialog() == true) _ = AddAsync(dlg.Request!);
    }

    async Task AddAsync(AddRequest r)
    {
        if (Rpc is null) return;
        var options = new Dictionary<string, string>
        {
            ["dir"] = r.Folder,
            ["split"] = r.Connections.ToString(),
            ["max-connection-per-server"] = r.Connections.ToString(),
        };
        if (r.StartPaused) options["pause"] = "true";

        var errors = new List<string>();
        try
        {
            if (r.File is not null)
            {
                var bytes = await File.ReadAllBytesAsync(r.File);
                var ext = Path.GetExtension(r.File).ToLowerInvariant();
                if (ext is ".metalink" or ".meta4") await Rpc.AddMetalinkAsync(bytes, options);
                else await Rpc.AddTorrentAsync(bytes, options);
            }
            foreach (var uri in r.Uris)
            {
                var o = new Dictionary<string, string>(options);
                if (r.Uris.Count == 1 && !string.IsNullOrWhiteSpace(r.FileName)) o["out"] = r.FileName!;
                try { await Rpc.AddUriAsync([uri], o); }
                catch (Exception ex) { errors.Add($"{uri}: {ex.Message}"); }
            }
        }
        catch (Exception ex) { errors.Add(ex.Message); }

        if (errors.Count > 0)
            ShowInfo("Some downloads couldn't be added.", string.Join("  ", errors), "Dismiss", HideInfo, null, null);
        await PollAsync();
    }

    void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            var f = files.FirstOrDefault(p => Path.GetExtension(p).ToLowerInvariant() is ".torrent" or ".metalink" or ".meta4");
            if (f is not null) ShowAddDialog(null, f);
        }
        else if (e.Data.GetData(DataFormats.Text) is string text)
            ShowAddDialog(text, null);
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrl && e.Key == Key.N) { ShowAddDialog(ClipboardUrls(), null); e.Handled = true; }
        else if (ctrl && e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (ctrl && e.Key == Key.V && !(Keyboard.FocusedElement is TextBox))
        {
            var urls = ClipboardUrls();
            if (urls is not null) { ShowAddDialog(urls, null); e.Handled = true; }
        }
        else if (e.Key == Key.Delete && DownloadList.IsKeyboardFocusWithin && Selected.Count > 0)
        {
            Remove_Click(this, new RoutedEventArgs()); e.Handled = true;
        }
    }

    static string? ClipboardUrls()
    {
        try
        {
            if (!Clipboard.ContainsText()) return null;
            var lines = Clipboard.GetText().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(AddDownloadWindow.IsSupportedUri).ToList();
            return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
        }
        catch { return null; }
    }

    // ===================================================================== item actions

    async void Pause_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in Selected.Where(i => i.IsRunning)) await SafeCall("aria2.forcePause", i.Gid);
        await PollAsync();
    }

    async void Resume_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in Selected)
        {
            if (i.IsPaused) await SafeCall("aria2.unpause", i.Gid);
            else if (i.CanRetry && Rpc is not null)
            {
                // Re-add with the same name/folder so aria2 continues from its .aria2 control file.
                var o = new Dictionary<string, string> { ["dir"] = i.Dir };
                if (i.TargetPath.Length > 0) o["out"] = Path.GetFileName(i.TargetPath);
                try
                {
                    await Rpc.AddUriAsync(i.Uris, o);
                    await SafeCall("aria2.removeDownloadResult", i.Gid);
                }
                catch (Exception ex) { ShowInfo("Couldn't retry.", ex.Message, "Dismiss", HideInfo, null, null); }
            }
        }
        await PollAsync();
    }

    async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var sel = Selected;
        if (sel.Count == 0 || Rpc is null) return;

        var anyOnDisk = sel.Any(i => i.Files.Any(File.Exists));
        var dlg = new ConfirmDialog(
            sel.Count == 1 ? "Remove download?" : $"Remove {sel.Count} downloads?",
            sel.Count == 1 ? $"\"{sel[0].Name}\" will be removed from the list." : "They will be removed from the list.",
            anyOnDisk ? "Also delete the downloaded files" : null,
            "Remove") { Owner = this };
        if (dlg.ShowDialog() != true) return;

        foreach (var i in sel)
        {
            var files = dlg.IsChecked ? FilesToDelete(i) : null;
            _items.Remove(i);
            _byGid.Remove(i.Gid);
            if (i.IsRunning || i.IsPaused)
            {
                _pendingRemoval[i.Gid] = files;
                await SafeCall("aria2.forceRemove", i.Gid);
            }
            else
            {
                await SafeCall("aria2.removeDownloadResult", i.Gid);
                if (files is not null) DeleteFilesInBackground(files);
            }
        }
        UpdateUiState();
    }

    static List<string> FilesToDelete(DownloadItem i)
    {
        var list = new List<string>();
        foreach (var f in i.Files) { list.Add(f); list.Add(f + ".aria2"); }
        if (i.TorrentName is { Length: > 0 } && i.Dir.Length > 0)
        {
            list.Add(Path.Combine(i.Dir, i.TorrentName + ".aria2"));
            if (i.Files.Count > 1) list.Add(Path.Combine(i.Dir, i.TorrentName) + Path.DirectorySeparatorChar); // dir marker
        }
        return list;
    }

    /// <summary>Deletes only the files aria2 reported, then the torrent folder if it is left empty.</summary>
    static void DeleteFilesInBackground(List<string> paths) => Task.Run(async () =>
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var remaining = false;
            foreach (var p in paths.Where(p => !p.EndsWith(Path.DirectorySeparatorChar)))
            {
                try { if (File.Exists(p)) File.Delete(p); }
                catch { remaining = true; } // still locked by aria2
            }
            if (!remaining) break;
            await Task.Delay(500);
        }
        foreach (var dir in paths.Where(p => p.EndsWith(Path.DirectorySeparatorChar)))
            DeleteEmptyDirs(dir.TrimEnd(Path.DirectorySeparatorChar));
    });

    static void DeleteEmptyDirs(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var sub in Directory.GetDirectories(dir)) DeleteEmptyDirs(sub);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch { }
    }

    async void PauseAll_Click(object sender, RoutedEventArgs e) { await SafeCall("aria2.forcePauseAll"); await PollAsync(); }
    async void ResumeAll_Click(object sender, RoutedEventArgs e) { await SafeCall("aria2.unpauseAll"); await PollAsync(); }
    async void ClearFinished_Click(object sender, RoutedEventArgs e) { await SafeCall("aria2.purgeDownloadResult"); await PollAsync(); }

    void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Selected.FirstOrDefault() is { } i) OpenItem(i);
    }

    void DownloadList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>()?.DataContext is DownloadItem i) OpenItem(i);
    }

    void OpenItem(DownloadItem i)
    {
        if (!i.IsComplete && !i.IsSeeding) return;
        var p = i.TargetPath;
        if (File.Exists(p) || Directory.Exists(p))
            Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
        else
            ShowInfo("The file is gone.", "It may have been moved or deleted.", "Dismiss", HideInfo, null, null);
    }

    void ShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Selected.FirstOrDefault() is not { } i) return;
        if (File.Exists(i.TargetPath))
            Process.Start("explorer.exe", $"/select,\"{i.TargetPath}\"");
        else if (Directory.Exists(i.TargetPath))
            Process.Start("explorer.exe", $"\"{i.TargetPath}\"");
        else if (Directory.Exists(i.Dir))
            Process.Start("explorer.exe", $"\"{i.Dir}\"");
    }

    void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        var links = Selected.SelectMany(i => i.Uris.Take(1)).ToList();
        if (links.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, links));
    }

    void DownloadList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var sel = Selected;
        if (sel.Count == 0) { e.Handled = true; return; }
        MenuOpen.IsEnabled = sel.Count == 1 && (sel[0].IsComplete || sel[0].IsSeeding);
        MenuCopy.IsEnabled = sel.Any(i => i.Uris.Count > 0);
        MenuResume.IsEnabled = ResumeButton.IsEnabled;
        MenuResume.Header = sel.All(i => i.CanRetry) ? "Retry" : "Resume";
        MenuPause.IsEnabled = PauseButton.IsEnabled;
    }

    // ===================================================================== settings

    void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    async void OpenSettings()
    {
        var dlg = new SettingsWindow(_settings.Clone(), _host?.Version) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var old = _settings;
        _settings = dlg.Settings;
        _settings.Save();

        if (Rpc is null || old.Aria2Path != _settings.Aria2Path)
        {
            await StartAria2Async();
            return;
        }

        try
        {
            Directory.CreateDirectory(_settings.DownloadFolder);
            await Rpc.ChangeGlobalOptionAsync(new()
            {
                ["dir"] = _settings.DownloadFolder,
                ["max-concurrent-downloads"] = _settings.MaxConcurrentDownloads.ToString(),
                ["max-connection-per-server"] = _settings.ConnectionsPerServer.ToString(),
                ["split"] = _settings.ConnectionsPerServer.ToString(),
                ["max-overall-download-limit"] = $"{_settings.SpeedLimitKiB}K",
                ["seed-time"] = _settings.SeedTorrents ? "999999" : "0",
            });
        }
        catch (Exception ex)
        {
            ShowInfo("Some settings couldn't be applied.", ex.Message, "Dismiss", HideInfo, null, null);
        }
    }

    static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}

static class VisualTreeExtensions
{
    public static T? FindAncestor<T>(this DependencyObject d) where T : DependencyObject
    {
        while (d is not null and not T)
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
