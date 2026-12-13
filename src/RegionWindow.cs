using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Monocle;

/// <summary>Frozen, dimmed screen on which the user drags out a selection. One window per monitor.</summary>
// shortcut: a selection cannot span monitors; needs one shared selection across windows.
public class RegionWindow : Window
{
    readonly Bitmap image;
    readonly TaskCompletionSource<Bitmap?> result;
    readonly Surface surface;
    Rect selection, start;
    Grip grip;
    Point origin;

    public static async Task<Bitmap?> Select(Platform platform, IReadOnlyList<Screen> screens, bool pointer)
    {
        var result = new TaskCompletionSource<Bitmap?>();
        var windows = new List<RegionWindow>();
        var cursor = platform.Cursor;
        foreach (var s in screens.OrderBy(s => s.Bounds.Contains(cursor))) // pointer's monitor last, so it gets focus
            windows.Add(new RegionWindow(await platform.CaptureRect(s.Bounds, pointer), s, result));
        foreach (var w in windows) w.Show();
        windows[^1].Activate();
        try { return await result.Task; }
        finally { foreach (var w in windows) w.Close(); }
    }

    RegionWindow(Bitmap image, Screen screen, TaskCompletionSource<Bitmap?> result)
    {
        this.image = image;
        this.result = result;
        Title = "Select a region";
        WindowDecorations = WindowDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = screen.Bounds.Position;
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
        WindowState = WindowState.FullScreen;
        Cursor = new Cursor(StandardCursorType.Cross);
        Content = surface = new Surface(this);
        Closed += (_, _) => result.TrySetResult(null);
    }

    void Select(Rect r) { selection = r; surface.InvalidateVisual(); }

    void Accept()
    {
        double sx = image.PixelSize.Width / Bounds.Width, sy = image.PixelSize.Height / Bounds.Height;
        var px = PixelRect.FromRect(new Rect(selection.X * sx, selection.Y * sy, selection.Width * sx, selection.Height * sy), 1)
            .Intersect(new PixelRect(image.PixelSize));
        if (px.Width <= 0 || px.Height <= 0) return;
        var crop = new RenderTargetBitmap(px.Size);
        using (var ctx = crop.CreateDrawingContext())
            ctx.DrawImage(image, new Rect(px.X, px.Y, px.Width, px.Height), new Rect(0, 0, px.Width, px.Height));
        result.TrySetResult(crop);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            if (selection.Width > 0) Select(default); else result.TrySetResult(null);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        origin = point.Position;
        grip = Logic.HitTest(selection, origin, 8);
        if (e.ClickCount == 2 && grip == Grip.Move) { Accept(); return; }
        if (grip == Grip.None)
        {
            grip = Grip.Right | Grip.Bottom;
            Select(new Rect(origin, default(Size)));
        }
        start = selection;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (grip != Grip.None)
        {
            Select(Logic.Drag(start, grip, p - origin, Bounds.Size));
            return;
        }
        Cursor = new Cursor(Logic.HitTest(selection, p, 8) switch
        {
            Grip.Move => StandardCursorType.SizeAll,
            Grip.Left or Grip.Right => StandardCursorType.SizeWestEast,
            Grip.Top or Grip.Bottom => StandardCursorType.SizeNorthSouth,
            Grip.Left | Grip.Top => StandardCursorType.TopLeftCorner,
            Grip.Right | Grip.Bottom => StandardCursorType.BottomRightCorner,
            Grip.Right | Grip.Top => StandardCursorType.TopRightCorner,
            Grip.Left | Grip.Bottom => StandardCursorType.BottomLeftCorner,
            _ => StandardCursorType.Cross,
        });
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => grip = Grip.None;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : 10;
        Vector d = e.Key switch
        {
            Key.Left => new(-step, 0),
            Key.Right => new(step, 0),
            Key.Up => new(0, -step),
            Key.Down => new(0, step),
            _ => default,
        };
        if (e.Key == Key.Escape) result.TrySetResult(null);
        else if (e.Key == Key.Enter) Accept();
        else if (d != default && selection.Width > 0)
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt)) Select(Logic.Drag(selection, Grip.Move, d, Bounds.Size));
            else if (selection.Width + d.X >= 1 && selection.Height + d.Y >= 1)
                Select(Logic.Drag(selection, Grip.Right | Grip.Bottom, d, Bounds.Size));
        }
        else return;
        e.Handled = true;
    }

    class Surface(RegionWindow w) : Control
    {
        static readonly IBrush Dim = new SolidColorBrush(Colors.Black, 0.5), Accent = new SolidColorBrush(Color.Parse("#98A2FF"));

        public override void Render(DrawingContext ctx)
        {
            var all = new Rect(Bounds.Size);
            var sel = w.selection;
            ctx.DrawImage(w.image, all);
            ctx.FillRectangle(Dim, new Rect(0, 0, all.Width, sel.Top));
            ctx.FillRectangle(Dim, new Rect(0, sel.Bottom, all.Width, all.Height - sel.Bottom));
            ctx.FillRectangle(Dim, new Rect(0, sel.Top, sel.Left, sel.Height));
            ctx.FillRectangle(Dim, new Rect(sel.Right, sel.Top, all.Width - sel.Right, sel.Height));
            if (sel.Width <= 0 || sel.Height <= 0)
            {
                Label(ctx, "Drag to select. Enter or double-click captures, Esc cancels.", all.Center, true);
                return;
            }
            ctx.DrawRectangle(new Pen(Accent, 1.5), sel);
            foreach (var x in new[] { sel.Left, sel.Center.X, sel.Right })
                foreach (var y in new[] { sel.Top, sel.Center.Y, sel.Bottom })
                    if (x != sel.Center.X || y != sel.Center.Y) ctx.DrawEllipse(Accent, null, new Point(x, y), 5, 5);
            double s = w.image.PixelSize.Width / all.Width;
            Label(ctx, $"{sel.Width * s:0} × {sel.Height * s:0}", new Point(sel.Left + 8, sel.Top > 40 ? sel.Top - 32 : sel.Top + 12), false);
        }

        static void Label(DrawingContext ctx, string text, Point at, bool center)
        {
            var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 15, Brushes.White);
            if (center) at -= new Point(t.Width / 2, t.Height / 2);
            ctx.DrawRectangle(new SolidColorBrush(Colors.Black, 0.75), null, new Rect(at.X - 8, at.Y - 4, t.Width + 16, t.Height + 8), 5, 5);
            ctx.DrawText(t, at);
        }
    }
}
