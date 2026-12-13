using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Monocle;

public enum Tool { None, Pen, Highlighter, Line, Arrow, Rectangle, Ellipse, Pixelate, Text, Number }

/// <summary>Shows the screenshot scaled to fit and draws annotations on it in image pixels.</summary>
public class AnnotationCanvas : Control
{
    class Shape
    {
        public required Tool Tool;
        public required Color Color;
        public required double Width;
        public required List<Point> Points;
        public string Text = "";
        public Bitmap? Mosaic;
        public Rect Box => new Rect(Points[0], Points[^1]).Normalize();
    }

    readonly List<Shape> shapes = [], undone = [];
    Shape? active; // being dragged or typed
    Bitmap? image;
    Tool tool;
    bool unsaved;

    public Tool Tool { get => tool; set { FinishText(); tool = value; } }
    public Color Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 4;
    /// <summary>Annotations were drawn or changed since the image was set or last saved.</summary>
    public bool Unsaved { get => unsaved || active != null; set => unsaved = value; }
    public bool CanUndo => shapes.Count > 0;
    public bool CanRedo => undone.Count > 0;
    /// <summary>Undo or redo may have become available or unavailable.</summary>
    public event Action? Changed;

    public Bitmap? Image
    {
        get => image;
        set { active = null; shapes.Clear(); undone.Clear(); Unsaved = false; image = value; InvalidateVisual(); Changed?.Invoke(); }
    }

    public AnnotationCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    public void Undo() { FinishText(); MoveLast(shapes, undone); }
    public void Redo() { FinishText(); MoveLast(undone, shapes); }

    void MoveLast(List<Shape> from, List<Shape> to)
    {
        if (from.Count == 0) return;
        to.Add(from[^1]);
        from.RemoveAt(from.Count - 1);
        Unsaved = true;
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>The screenshot with all annotations drawn in.</summary>
    public Bitmap? Flatten()
    {
        FinishText();
        if (image == null || shapes.Count == 0) return image;
        var result = new RenderTargetBitmap(image.PixelSize);
        using var ctx = result.CreateDrawingContext();
        ctx.DrawImage(image, new Rect(image.Size));
        foreach (var s in shapes) Draw(ctx, s, false);
        return result;
    }

    (double Scale, Point Offset) Fit()
    {
        var size = image!.Size;
        double actual = 1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        double s = Math.Min(actual, Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height));
        return (s, new Point((Bounds.Width - size.Width * s) / 2, (Bounds.Height - size.Height * s) / 2));
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // makes the whole area clickable
        if (image == null || Bounds.Width < 1 || Bounds.Height < 1) return;
        var (scale, offset) = Fit();
        using var _ = ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y));
        using var clip = ctx.PushClip(new Rect(image.Size));
        ctx.DrawImage(image, new Rect(image.Size));
        foreach (var s in shapes) Draw(ctx, s, s == active);
    }

    void Draw(DrawingContext ctx, Shape s, bool caret)
    {
        var brush = new SolidColorBrush(s.Color);
        var pen = new Pen(brush, s.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        Point a = s.Points[0], b = s.Points[^1];
        switch (s.Tool)
        {
            case Tool.Pen or Tool.Highlighter:
                var path = new StreamGeometry();
                using (var g = path.Open())
                {
                    g.BeginFigure(a, false);
                    foreach (var p in s.Points.Skip(1)) g.LineTo(p);
                    if (s.Points.Count == 1) g.LineTo(a + new Point(0.1, 0)); // a click leaves a dot
                    g.EndFigure(false);
                }
                if (s.Tool == Tool.Highlighter)
                    pen = new Pen(new SolidColorBrush(s.Color, 0.4), s.Width * 5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                ctx.DrawGeometry(null, pen, path);
                break;
            case Tool.Line: ctx.DrawLine(pen, a, b); break;
            case Tool.Arrow:
                double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1) break;
                double head = Math.Min(length, 8 + s.Width * 3) / length;
                var neck = new Point(b.X - dx * head, b.Y - dy * head);
                var side = new Point(-dy * head / 2, dx * head / 2);
                ctx.DrawLine(pen, a, neck);
                ctx.DrawGeometry(brush, null, new PolylineGeometry([b, neck + side, neck - side], true));
                break;
            case Tool.Rectangle: ctx.DrawRectangle(pen, s.Box); break;
            case Tool.Ellipse: ctx.DrawEllipse(null, pen, s.Box.Center, s.Box.Width / 2, s.Box.Height / 2); break;
            case Tool.Pixelate: DrawMosaic(ctx, s); break;
            case Tool.Text: ctx.DrawText(Label(s.Text + (caret ? "|" : ""), 12 + s.Width * 4, brush), a); break;
            case Tool.Number:
                double radius = 10 + s.Width * 2;
                bool light = s.Color.R * 0.299 + s.Color.G * 0.587 + s.Color.B * 0.114 > 150;
                var t = Label(s.Text, radius * 1.2, light ? Brushes.Black : Brushes.White);
                ctx.DrawEllipse(brush, null, a, radius, radius);
                ctx.DrawText(t, a - new Point(t.Width / 2, t.Height / 2));
                break;
        }
    }

    static FormattedText Label(string text, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    void DrawMosaic(DrawingContext ctx, Shape s)
    {
        const int Block = 16;
        var r = PixelRect.FromRect(s.Box, 1).Intersect(new PixelRect(image!.PixelSize));
        if (r.Width <= 0 || r.Height <= 0) return;
        var area = new Rect(r.X, r.Y, r.Width, r.Height);
        if (s.Mosaic == null || s == active)
        {
            var tiny = new RenderTargetBitmap(new PixelSize((r.Width + Block - 1) / Block, (r.Height + Block - 1) / Block));
            using (var c = tiny.CreateDrawingContext())
            using (c.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                c.DrawImage(image, area, new Rect(tiny.Size));
            s.Mosaic = tiny;
        }
        using var _ = ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None, EdgeMode = EdgeMode.Aliased });
        ctx.DrawImage(s.Mosaic, area);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (image == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        FinishText();
        Focus();
        if (Tool == Tool.None) return;
        active = new Shape { Tool = Tool, Color = Color, Width = Thickness, Points = [ToImage(e)] };
        if (Tool == Tool.Number) active.Text = (shapes.Count(s => s.Tool == Tool.Number) + 1).ToString();
        shapes.Add(active);
        undone.Clear();
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (active == null || active.Tool == Tool.Text) return;
        var p = ToImage(e);
        if (active.Tool is Tool.Pen or Tool.Highlighter) active.Points.Add(p);
        else if (active.Tool == Tool.Number) active.Points[0] = p;
        else active.Points = [active.Points[0], p];
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (active == null || active.Tool == Tool.Text) return;
        bool needsDrag = active.Tool is not (Tool.Pen or Tool.Highlighter or Tool.Number);
        if (needsDrag && active.Box is { Width: < 2, Height: < 2 }) shapes.Remove(active);
        else Unsaved = true;
        active = null;
        InvalidateVisual();
        Changed?.Invoke();
    }

    Point ToImage(PointerEventArgs e)
    {
        var (scale, offset) = Fit();
        return (e.GetPosition(this) - offset) / scale;
    }

    // shortcut: plain key input, so no IME composition; host a TextBox here to support CJK.
    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (active?.Tool != Tool.Text || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        active.Text += e.Text;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (active?.Tool != Tool.Text) return;
        if (e.Key == Key.Escape) FinishText();
        else if (e.Key == Key.Enter) active.Text += "\n";
        else if (e.Key == Key.Back)
        {
            if (active.Text.Length > 0) active.Text = active.Text[..StringInfo.ParseCombiningCharacters(active.Text)[^1]];
        }
        else return;
        e.Handled = true;
        InvalidateVisual();
    }

    void FinishText()
    {
        if (active?.Tool != Tool.Text) return;
        if (string.IsNullOrWhiteSpace(active.Text)) shapes.Remove(active);
        else Unsaved = true;
        active = null;
        InvalidateVisual();
        Changed?.Invoke();
    }
}
