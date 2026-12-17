using System.Windows;

namespace AriaDownloader;

public partial class ConfirmDialog : Window
{
    public bool IsChecked => Option.IsChecked == true;

    public ConfirmDialog(string title, string message, string? checkbox, string okText)
    {
        InitializeComponent();
        Title = title;
        HeaderText.Text = title;
        BodyText.Text = message;
        OkButton.Content = okText;
        if (checkbox is null) Option.Visibility = Visibility.Collapsed;
        else Option.Content = checkbox;

        // Shown on its own (e.g. the uninstall prompt): behave like a normal window.
        Loaded += (_, _) =>
        {
            if (Owner is not null) return;
            ShowInTaskbar = true;
            Left = (SystemParameters.WorkArea.Width - ActualWidth) / 2;
            Top = (SystemParameters.WorkArea.Height - ActualHeight) / 2;
            Activate();
        };
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
