using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Monocle;

/// <summary>Shown once after each install.</summary>
public partial class WelcomeWindow : Window
{
    readonly App app;

    public WelcomeWindow() : this((App)Application.Current!) { } // for the XAML loader

    public WelcomeWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        Where.Text = $"It waits in the {(OperatingSystem.IsMacOS() ? "menu bar" : "system tray")}. Press these keys in any app.";
        UpdateBox.IsChecked = Settings.Current.WelcomedInstall == null || Settings.Current.CheckUpdates;
        foreach (var (action, label) in SettingsWindow.Labels)
        {
            if (Settings.Current.ShortcutName(action) is not { } name) continue;
            var keys = new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(keys, Dock.Right);
            if (Keys.Children.Count > 0) Keys.Children.Add(new Rectangle());
            Keys.Children.Add(new DockPanel { Children = { keys, new TextBlock { Text = label } } });
        }
    }

    // Only the buttons count as an answer: closing the window leaves the update check as it was.
    void Finish()
    {
        Settings.Current.CheckUpdates = UpdateBox.IsChecked == true;
        Close();
        app.CheckForUpdates();
    }

    void OnDone(object? sender, RoutedEventArgs e) => Finish();
    void OnChange(object? sender, RoutedEventArgs e) { Finish(); app.ShowSettings(); }
}
