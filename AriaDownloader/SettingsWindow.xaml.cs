using System.IO;
using System.Windows;
using System.Windows.Input;
using AriaDownloader.Services;
using Microsoft.Win32;

namespace AriaDownloader;

public partial class SettingsWindow : Window
{
    public AppSettings Settings { get; }

    public SettingsWindow(AppSettings settings, string? aria2Version)
    {
        InitializeComponent();
        Settings = settings;

        for (var i = 1; i <= 10; i++) ConcurrentBox.Items.Add(i);
        for (var i = 1; i <= 16; i++) ConnectionsBox.Items.Add(i);
        ConcurrentBox.SelectedItem = Math.Clamp(settings.MaxConcurrentDownloads, 1, 10);
        ConnectionsBox.SelectedItem = Math.Clamp(settings.ConnectionsPerServer, 1, 16);
        LimitBox.Text = settings.SpeedLimitKiB.ToString();
        SeedBox.IsChecked = settings.SeedTorrents;
        FolderText.Text = settings.DownloadFolder;
        ShowAria2Path();

        var version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3);
        AboutText.Text = $"Downloads {version} • " +
                         (aria2Version is { Length: > 0 } ? $"aria2 {aria2Version}" : "aria2 is not running") +
                         $"\nSettings and session are stored in {AppSettings.DataFolder}";
    }

    void ShowAria2Path()
    {
        var found = Aria2Host.FindExecutable(Settings.Aria2Path);
        Aria2Text.Text = Settings.Aria2Path is { Length: > 0 }
            ? Settings.Aria2Path
            : found is not null ? $"Automatic — {found}" : "Automatic — not found";
    }

    void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose where to save downloads" };
        if (Directory.Exists(Settings.DownloadFolder)) dlg.InitialDirectory = Settings.DownloadFolder;
        if (dlg.ShowDialog(this) != true) return;
        Settings.DownloadFolder = dlg.FolderName;
        FolderText.Text = dlg.FolderName;
    }

    void BrowseAria2_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Locate aria2c.exe", Filter = "aria2c|aria2c.exe|Programs|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        Settings.Aria2Path = dlg.FileName;
        ShowAria2Path();
    }

    void AutoAria2_Click(object sender, RoutedEventArgs e)
    {
        Settings.Aria2Path = null;
        ShowAria2Path();
    }

    void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    void Save_Click(object sender, RoutedEventArgs e)
    {
        Settings.MaxConcurrentDownloads = (int)ConcurrentBox.SelectedItem;
        Settings.ConnectionsPerServer = (int)ConnectionsBox.SelectedItem;
        Settings.SpeedLimitKiB = int.TryParse(LimitBox.Text, out var l) && l > 0 ? l : 0;
        Settings.SeedTorrents = SeedBox.IsChecked == true;
        DialogResult = true;
    }
}
