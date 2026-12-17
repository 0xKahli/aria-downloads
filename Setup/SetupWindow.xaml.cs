using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Shell;
using AriaDownloader.Shared;
using Microsoft.Win32;

namespace AriaDownloader.Setup;

public partial class SetupWindow : Window
{
    enum Page { Welcome, Progress, Done, Error }

    Page _page = Page.Welcome;
    string _dir;
    readonly string? _existingDir = InstallerOptions.ExistingInstallDir();

    public SetupWindow()
    {
        InitializeComponent();
        TaskbarItemInfo = new TaskbarItemInfo();
        _dir = _existingDir ?? InstallInfo.DefaultInstallDir;
        DirText.Text = _dir;

        if (_existingDir is not null)
        {
            var current = InstallerOptions.InstalledVersion();
            WelcomeTitle.Text = "Update Aria Downloads";
            WelcomeSubtitle.Text = current is null
                ? $"Version {Installer.Version} will replace the installed copy. Your downloads and settings are kept."
                : $"Installed: {current}  →  New: {Installer.Version}. Your downloads and settings are kept.";
            PrimaryButton.Content = "Update";
            ChangeButton.IsEnabled = false; // keep updates in the same place
            DesktopBox.IsChecked = File.Exists(InstallInfo.DesktopShortcut);
            UninstallLink.Visibility = Visibility.Visible;
        }

        if (!Installer.HasPayload)
            ShowError("This setup file is damaged or incomplete. Download it again.");
    }

    void Show(Page p)
    {
        _page = p;
        WelcomePage.Visibility = p == Page.Welcome ? Visibility.Visible : Visibility.Collapsed;
        ProgressPage.Visibility = p == Page.Progress ? Visibility.Visible : Visibility.Collapsed;
        DonePage.Visibility = p == Page.Done ? Visibility.Visible : Visibility.Collapsed;
        ErrorPage.Visibility = p == Page.Error ? Visibility.Visible : Visibility.Collapsed;
        UninstallLink.Visibility = p == Page.Welcome && _existingDir is not null ? Visibility.Visible : Visibility.Collapsed;

        switch (p)
        {
            case Page.Progress:
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.IsEnabled = false;
                break;
            case Page.Done:
                PrimaryButton.Visibility = Visibility.Visible;
                PrimaryButton.Content = LaunchBox.IsChecked == true ? "Open Aria Downloads" : "Finish";
                SecondaryButton.Visibility = LaunchBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                SecondaryButton.IsEnabled = true;
                SecondaryButton.Content = "Close";
                break;
            case Page.Error:
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.IsEnabled = true;
                SecondaryButton.Content = "Close";
                break;
        }
    }

    void ShowError(string message)
    {
        ErrorText.Text = message;
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Error;
        Show(Page.Error);
    }

    void Change_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose where to install Aria Downloads" };
        var parent = Path.GetDirectoryName(_dir);
        if (parent is not null && Directory.Exists(parent)) dlg.InitialDirectory = parent;
        if (dlg.ShowDialog(this) != true) return;

        // Always install into our own subfolder so uninstalling never touches anything else.
        _dir = Path.GetFileName(dlg.FolderName).Equals("Aria Downloads", StringComparison.OrdinalIgnoreCase)
            ? dlg.FolderName
            : Path.Combine(dlg.FolderName, "Aria Downloads");
        DirText.Text = _dir;
    }

    async void Primary_Click(object sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case Page.Welcome:
                await InstallAsync();
                break;
            case Page.Done:
                if (LaunchBox.IsChecked == true)
                {
                    try { Installer.Launch(_dir); } catch { }
                }
                Close();
                break;
        }
    }

    void Secondary_Click(object sender, RoutedEventArgs e) => Close();

    async Task InstallAsync()
    {
        Show(Page.Progress);
        ProgressTitle.Text = _existingDir is null ? "Installing Aria Downloads…" : "Updating Aria Downloads…";
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;

        var progress = new Progress<InstallProgress>(p =>
        {
            Bar.Value = p.Fraction;
            ProgressText.Text = p.Message;
            TaskbarItemInfo.ProgressValue = p.Fraction;
        });
        var options = new InstallerOptions(_dir, DesktopBox.IsChecked == true);

        try
        {
            await Task.Run(() => Installer.Install(options, progress));
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
            DoneTitle.Text = _existingDir is null ? "Aria Downloads is ready" : "Aria Downloads is up to date";
            Show(Page.Done);
        }
        catch (UnauthorizedAccessException)
        {
            ShowError($"Setup doesn't have permission to write to {_dir}. Pick a different location, such as the default one.");
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_existingDir is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(_existingDir, InstallInfo.ExeName), "--uninstall") { UseShellExecute = true });
            Close();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_page == Page.Progress) e.Cancel = true; // don't leave a half-installed app
        base.OnClosing(e);
    }
}
