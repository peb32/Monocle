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
        foreach (var (action, label) in SettingsWindow.Labels)
        {
            var keys = new TextBlock { Text = Settings.Current.ShortcutName(action) ?? "Off", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(keys, Dock.Right);
            if (Keys.Children.Count > 0) Keys.Children.Add(new Rectangle());
            Keys.Children.Add(new DockPanel { Children = { keys, new TextBlock { Text = label } } });
        }
    }

    void OnDone(object? sender, RoutedEventArgs e) => Close();
    void OnChange(object? sender, RoutedEventArgs e) { Close(); app.ShowSettings(); }
}
