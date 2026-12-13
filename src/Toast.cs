using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Monocle;

/// <summary>Small notice in the screen corner. Clicking it shows the file in its folder.</summary>
public class Toast : Window
{
    static Toast? current;

    public static void CloseCurrent() { current?.Close(); current = null; }

    public static void Show(string text, string? path)
    {
        CloseCurrent();
        current = new Toast(text, path);
        current.Show();
    }

    Toast(string text, string? path)
    {
        Title = "Monocle";
        WindowDecorations = WindowDecorations.None;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 400;
        Height = 100;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Content = new Border
        {
            Classes = { "panel" },
            Child = new TextBlock { Text = text, Margin = new Thickness(20, 12), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        if (Screens.Primary is { } screen)
        {
            var corner = screen.WorkingArea.BottomRight;
            Position = new PixelPoint(corner.X - (int)((Width + 16) * DesktopScaling), corner.Y - (int)((Height + 16) * DesktopScaling));
        }
        PointerPressed += (_, _) => { if (path != null) Platform.Current.ShowInFolder(path); Close(); };
        DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(4));
    }
}
