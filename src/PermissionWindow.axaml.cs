using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Monocle;

/// <summary>Takes the place of every other window while macOS does not let Monocle see the screen.</summary>
public partial class PermissionWindow : Window
{
    readonly App app;

    public PermissionWindow() : this((App)Application.Current!) { } // for the XAML loader

    public PermissionWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        // Some macOS versions only tell a restarted app, others at once.
        Activated += (_, _) => { if (Platform.Current.CanCapture) { Close(); app.Start(); } };
    }

    void OnAllow(object? sender, RoutedEventArgs e) => Platform.Current.AskToCapture();
    void OnRestart(object? sender, RoutedEventArgs e) => app.Restart();
}
