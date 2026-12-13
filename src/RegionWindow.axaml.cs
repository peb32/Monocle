using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace Monocle;

/// <summary>What the user cut out, with the drawings in it. Open asks for the full window.</summary>
public record Selection(Bitmap Image, bool Open);

/// <summary>Frozen, dimmed screen on which the user drags out a selection and draws on it. One window per monitor.</summary>
// shortcut: a selection cannot span monitors; needs one shared selection across windows.
public partial class RegionWindow : Window
{
    const double Edge = 6;

    readonly TaskCompletionSource<Selection?> result = new();
    readonly List<RegionWindow> all = [];
    readonly Surface surface;
    readonly IReadOnlyList<PixelRect> windows = [];
    readonly PixelRect screen;
    Rect selection, start;
    Rect window; // under the pointer while nothing is selected, a click selects it
    Grip grip, hover;
    Point origin;

    /// <summary>Null when the user cancels.</summary>
    public static async Task<Selection?> Select(Platform platform, IReadOnlyList<Screen> screens, bool pointer, bool canOpen)
    {
        var result = new TaskCompletionSource<Selection?>();
        var windows = new List<RegionWindow>();
        var cursor = platform.Cursor;
        var apps = platform.Windows(); // before ours cover them
        foreach (var s in screens.OrderBy(s => s.Bounds.Contains(cursor))) // pointer's monitor last, so it gets focus
            windows.Add(new RegionWindow(await platform.CaptureRect(s.Bounds, pointer), s, result, windows, apps, canOpen));
        foreach (var w in windows) { w.Show(); platform.RaiseOverlay(w); }
        windows[^1].Activate();
        try { return await result.Task; }
        finally { foreach (var w in windows) w.Close(); }
    }

    public RegionWindow() // for the XAML loader
    {
        InitializeComponent();
        surface = new Surface(this) { IsHitTestVisible = false };
        Root.Children.Insert(1, surface);
        Tools.Attach(Canvas);
        StylePicker.Attach(Canvas);
        OpenButton.Click += (_, _) => Accept(true);
        CancelButton.Click += (_, _) => Cancel();
        DoneButton.Click += (_, _) => Accept(false);

        // Before the canvas: presses outside or on the edge of the selection change it, the others draw.
        AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnFirstKey, RoutingStrategies.Tunnel);
        Closed += (_, _) => Cancel();
    }

    RegionWindow(Bitmap image, Screen screen, TaskCompletionSource<Selection?> result, List<RegionWindow> all, IReadOnlyList<PixelRect> windows, bool canOpen) : this()
    {
        this.result = result;
        this.all = all;
        this.windows = windows;
        this.screen = screen.Bounds;
        Canvas.Image = image;
        OpenButton.IsVisible = canOpen;
        Position = screen.Bounds.Position;
        Width = screen.Bounds.Width / (OperatingSystem.IsMacOS() ? 1 : screen.Scaling); // macOS bounds are points already
        Height = screen.Bounds.Height / (OperatingSystem.IsMacOS() ? 1 : screen.Scaling);
        if (!OperatingSystem.IsMacOS()) WindowState = WindowState.FullScreen; // there it would move to a space of its own
    }

    void Select(Rect r)
    {
        selection = r;
        Canvas.DrawArea = r; // the rest is cut off in the screenshot too
        surface.InvalidateVisual();
        Bar.IsVisible = grip == Grip.None && r.Width > 0 && r.Height > 0;
        if (!Bar.IsVisible) return;
        Bar.Margin = default;
        Bar.Measure(Size.Infinity);
        var at = Logic.PlaceBar(r, Bar.DesiredSize, Bounds.Size);
        Bar.Margin = new Thickness(at.X, at.Y, 0, 0);
    }

    void Highlight(Rect r)
    {
        if (r == window) return;
        window = r;
        surface.InvalidateVisual();
    }

    Rect WindowAt(Point p) => all.All(w => w.selection.Width <= 0) ? Logic.WindowAt(windows, screen, Bounds.Size, p) : default;

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (grip == Grip.None) Highlight(default); // capturing the pointer for a press also ends up here
    }

    void Cancel() => result.TrySetResult(null);

    void Accept(bool open)
    {
        if (Canvas.Flatten() is not { } image) return;
        double sx = image.PixelSize.Width / Bounds.Width, sy = image.PixelSize.Height / Bounds.Height;
        var px = PixelRect.FromRect(new Rect(selection.X * sx, selection.Y * sy, selection.Width * sx, selection.Height * sy), 1)
            .Intersect(new PixelRect(image.PixelSize));
        if (px.Width <= 0 || px.Height <= 0) return;
        var crop = new RenderTargetBitmap(px.Size);
        using (var ctx = crop.CreateDrawingContext())
            ctx.DrawImage(image, new Rect(px.X, px.Y, px.Width, px.Height), new Rect(0, 0, px.Width, px.Height));
        result.TrySetResult(new(crop, open));
    }

    bool OnBar(RoutedEventArgs e) => e.Source is Visual v && (v == Bar || Bar.IsVisualAncestorOf(v));

    void OnPress(object? sender, PointerPressedEventArgs e)
    {
        if (OnBar(e)) return;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            if (selection.Width <= 0) { Cancel(); return; }
            Canvas.Image = Canvas.Image; // removes the drawings
            Select(default);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        origin = point.Position;
        var hit = Logic.HitTest(selection, origin, Edge);
        if (hit == Grip.Move) return; // inside: the canvas draws
        e.Handled = true;
        grip = hit;
        Highlight(WindowAt(origin));
        if (grip == Grip.None)
        {
            foreach (var w in all) if (w != this) w.Select(default);
            grip = Grip.Right | Grip.Bottom;
            Select(new Rect(origin, default(Size)));
        }
        else Select(selection); // hides the toolbar while resizing
        start = selection;
        e.Pointer.Capture(this);
    }

    void OnMove(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (grip != Grip.None)
        {
            e.Handled = true;
            Select(Logic.Drag(start, grip, p - origin, Bounds.Size));
            return;
        }
        Highlight(WindowAt(p));
        var now = Logic.HitTest(selection, p, Edge);
        if (now == hover) return;
        hover = now;
        Cursor = new Cursor(now switch
        {
            Grip.Left or Grip.Right => StandardCursorType.SizeWestEast,
            Grip.Top or Grip.Bottom => StandardCursorType.SizeNorthSouth,
            Grip.Left | Grip.Top => StandardCursorType.TopLeftCorner,
            Grip.Right | Grip.Bottom => StandardCursorType.BottomRightCorner,
            Grip.Right | Grip.Top => StandardCursorType.TopRightCorner,
            Grip.Left | Grip.Bottom => StandardCursorType.BottomLeftCorner,
            _ => StandardCursorType.Cross,
        });
    }

    void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (grip == Grip.None) return;
        e.Handled = true;
        e.Pointer.Capture(null);
        grip = Grip.None;
        Select(selection.Width < 3 || selection.Height < 3 ? window : selection); // a click takes the window
        Highlight(default);
    }

    // Before the focused button or list, which would take Enter for itself.
    void OnFirstKey(object? sender, KeyEventArgs e)
    {
        if (Canvas.IsTyping) return;
        if (e.Key == Key.Escape) Cancel();
        else if (e.Key == Key.Enter) Accept(false);
        else return;
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : 10;
        Vector d = e.Key switch
        {
            Key.Left => new(-step, 0),
            Key.Right => new(step, 0),
            Key.Up => new(0, -step),
            Key.Down => new(0, step),
            _ => default,
        };
        if (e.KeyModifiers == command && e.Key == Key.Z) Canvas.Undo();
        else if (e.KeyModifiers == (command | KeyModifiers.Shift) && e.Key == Key.Z) Canvas.Redo();
        else if (e.KeyModifiers == command && e.Key == Key.C) Accept(false);
        else if (d != default && selection.Width > 0 && !Canvas.IsTyping)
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
        static readonly IBrush Dim = new SolidColorBrush(Colors.Black, 0.5), Accent = Brushes.White;
        static readonly IPen HandleEdge = new Pen(new SolidColorBrush(Color.Parse("#141414")), 1); // visible on white screens

        public override void Render(DrawingContext ctx)
        {
            var all = new Rect(Bounds.Size);
            bool selected = w.selection.Width > 0 && w.selection.Height > 0;
            var sel = selected ? w.selection : w.window;
            ctx.FillRectangle(Dim, new Rect(0, 0, all.Width, sel.Top));
            ctx.FillRectangle(Dim, new Rect(0, sel.Bottom, all.Width, all.Height - sel.Bottom));
            ctx.FillRectangle(Dim, new Rect(0, sel.Top, sel.Left, sel.Height));
            ctx.FillRectangle(Dim, new Rect(sel.Right, sel.Top, all.Width - sel.Right, sel.Height));
            if (sel.Width > 0) ctx.DrawRectangle(new Pen(Accent, selected ? 1.5 : 3), sel);
            if (!selected)
            {
                Label(ctx, "Drag to select an area, or click a window. Esc cancels.", all.Center, true);
                return;
            }
            foreach (var x in new[] { sel.Left, sel.Center.X, sel.Right })
                foreach (var y in new[] { sel.Top, sel.Center.Y, sel.Bottom })
                    if (x != sel.Center.X || y != sel.Center.Y) ctx.DrawEllipse(Accent, HandleEdge, new Point(x, y), 4, 4);
            double s = w.Canvas.Image!.PixelSize.Width / all.Width;
            Label(ctx, $"{sel.Width * s:0} × {sel.Height * s:0}", new Point(sel.Left + 8, sel.Top > 40 ? sel.Top - 32 : sel.Top + 12), false);
        }

        static void Label(DrawingContext ctx, string text, Point at, bool center)
        {
            var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.White);
            if (center) at -= new Point(t.Width / 2, t.Height / 2);
            ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#141414"), 0.85), null, new Rect(at.X - 10, at.Y - 4, t.Width + 20, t.Height + 8), 13, 13);
            ctx.DrawText(t, at);
        }
    }
}
