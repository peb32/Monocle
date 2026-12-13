using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Monocle;

public enum Tool { None, Move, Pen, Highlighter, Line, Arrow, Rectangle, Ellipse, Pixelate, Text, Number }

/// <summary>Shows the screenshot scaled to fit and draws annotations on it in image pixels.</summary>
public class AnnotationCanvas : Control
{
    record Shape
    {
        public required Tool Tool;
        public required Color Color;
        public required double Width;
        public required List<Point> Points;
        public string Text = "";
        public Bitmap? Mosaic;
        public Rect Box => new Rect(Points[0], Points[^1]).Normalize();
    }

    readonly List<Shape> shapes = [];
    readonly Stack<Shape[]> undo = [], redo = []; // all shapes before or after each step
    Shape[] before = []; // the shapes when the current step began
    Shape? active; // being drawn or typed
    Shape? selected, grabbed; // grabbed is the selected shape as it was when its drag began
    Point grab;
    Bitmap? image;
    Tool tool;
    bool unsaved;

    public Tool Tool { get => tool; set { Finish(); tool = value; selected = null; Cursor = null; InvalidateVisual(); } }
    public Color Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 4;
    /// <summary>Annotations were drawn or changed since the image was set or last saved.</summary>
    public bool Unsaved { get => unsaved || active != null || grabbed != null; set => unsaved = value; }
    /// <summary>Text is being typed, so Enter and Esc belong to it.</summary>
    public bool IsTyping => active?.Tool == Tool.Text;
    /// <summary>Fill the whole control instead of stopping at the actual size.</summary>
    public bool Fill { get; set; }
    /// <summary>Drawings show only inside this part of the control. Null means everywhere.</summary>
    public Rect? DrawArea { get; set { field = value; InvalidateVisual(); } }
    public bool CanUndo => undo.Count > 0 || active != null;
    public bool CanRedo => redo.Count > 0;
    /// <summary>Undo or redo may have become available or unavailable.</summary>
    public event Action? Changed;

    public Bitmap? Image
    {
        get => image;
        set { active = selected = grabbed = null; shapes.Clear(); undo.Clear(); redo.Clear(); Unsaved = false; image = value; InvalidateVisual(); Changed?.Invoke(); }
    }

    public AnnotationCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    public void Undo() { Finish(); Step(undo, redo); }
    public void Redo() { Finish(); Step(redo, undo); }

    void Step(Stack<Shape[]> from, Stack<Shape[]> to)
    {
        if (from.Count == 0) return;
        to.Push([.. shapes]);
        shapes.Clear();
        shapes.AddRange(from.Pop());
        selected = null;
        Unsaved = true;
        InvalidateVisual();
        Changed?.Invoke();
    }

    void Commit()
    {
        undo.Push(before);
        redo.Clear();
        Unsaved = true;
    }

    void Delete()
    {
        Finish();
        before = [.. shapes];
        shapes.Remove(selected!);
        selected = null;
        Commit();
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>The screenshot with all annotations drawn in.</summary>
    public Bitmap? Flatten()
    {
        Finish();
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
        double actual = Fill ? double.MaxValue : 1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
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
        using var area = ctx.PushClip(DrawArea is { } r ? new Rect((r.Position - offset) / scale, r.Size / scale) : new Rect(image.Size));
        foreach (var s in shapes) Draw(ctx, s, s == active);
        if (selected == null) return;
        var box = Extent(selected).Inflate(4 / scale);
        ctx.DrawRectangle(new Pen(Brushes.White, 1.5 / scale), box);
        ctx.DrawRectangle(new Pen(Brushes.Black, 1.5 / scale, new DashStyle([4, 4], 0)), box);
    }

    void Draw(DrawingContext ctx, Shape s, bool caret)
    {
        var brush = new SolidColorBrush(s.Color);
        var pen = new Pen(brush, s.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        Point a = s.Points[0], b = s.Points[^1];
        switch (s.Tool)
        {
            case Tool.Pen or Tool.Highlighter:
                if (s.Tool == Tool.Highlighter)
                    pen = new Pen(new SolidColorBrush(s.Color, 0.4), s.Width * 5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                ctx.DrawGeometry(null, pen, Stroke(s));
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

    static StreamGeometry Stroke(Shape s)
    {
        var path = new StreamGeometry();
        using var g = path.Open();
        g.BeginFigure(s.Points[0], false);
        foreach (var p in s.Points.Skip(1)) g.LineTo(p);
        if (s.Points.Count == 1) g.LineTo(s.Points[0] + new Point(0.1, 0)); // a click leaves a dot
        g.EndFigure(false);
        return path;
    }

    static readonly Cursor Grabbable = new(StandardCursorType.SizeAll);

    /// <summary>The topmost drawing at a point. Its line counts first, so a big frame does not hide what is inside it.</summary>
    Shape? Find(Point p)
    {
        double near = 6 / Fit().Scale;
        return shapes.LastOrDefault(s => s.Tool switch
        {
            Tool.Pen or Tool.Highlighter or Tool.Line or Tool.Arrow => Stroke(s).StrokeContains(new Pen(Brushes.Black, Thick(s) + near * 2), p),
            Tool.Rectangle => new RectangleGeometry(s.Box).StrokeContains(new Pen(Brushes.Black, s.Width + near * 2), p),
            Tool.Ellipse => new EllipseGeometry(s.Box).StrokeContains(new Pen(Brushes.Black, s.Width + near * 2), p),
            _ => Extent(s).Contains(p),
        }) ?? shapes.LastOrDefault(s => s.Tool is Tool.Rectangle or Tool.Ellipse && s.Box.Contains(p));
    }

    static double Thick(Shape s) => s.Tool == Tool.Highlighter ? s.Width * 5 : s.Width;

    static Rect Extent(Shape s)
    {
        var a = s.Points[0];
        if (s.Tool == Tool.Number) return new Rect(a, a).Inflate(10 + s.Width * 2);
        if (s.Tool == Tool.Text)
        {
            var t = Label(s.Text, 12 + s.Width * 4, Brushes.Black);
            return new Rect(a, new Size(t.WidthIncludingTrailingWhitespace, t.Height));
        }
        var box = new Rect(new Point(s.Points.Min(p => p.X), s.Points.Min(p => p.Y)), new Point(s.Points.Max(p => p.X), s.Points.Max(p => p.Y)));
        return s.Tool == Tool.Pixelate ? box : box.Inflate(Thick(s) / 2);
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
            s.Mosaic?.Dispose();
            s.Mosaic = tiny;
        }
        using var _ = ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None, EdgeMode = EdgeMode.Aliased });
        ctx.DrawImage(s.Mosaic, area);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (image == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Finish();
        Focus();
        if (Tool == Tool.None) return;
        before = [.. shapes];
        if (Tool == Tool.Move)
        {
            grab = ToImage(e);
            selected = grabbed = Find(grab);
            InvalidateVisual();
            return;
        }
        active = new Shape { Tool = Tool, Color = Color, Width = Thickness, Points = [ToImage(e)] };
        if (Tool == Tool.Number) active.Text = (shapes.Where(s => s.Tool == Tool.Number).Select(s => int.Parse(s.Text)).DefaultIfEmpty().Max() + 1).ToString();
        shapes.Add(active);
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (image == null) return;
        var p = ToImage(e);
        if (Tool == Tool.Move)
        {
            if (grabbed == null) { Cursor = Find(p) != null ? Grabbable : null; return; }
            int i = shapes.IndexOf(selected!);
            if (selected != grabbed) selected!.Mosaic?.Dispose();
            shapes[i] = selected = grabbed with { Points = [.. grabbed.Points.Select(q => q + (p - grab))], Mosaic = null };
            InvalidateVisual();
            return;
        }
        if (active == null || active.Tool == Tool.Text) return;
        if (active.Tool is Tool.Pen or Tool.Highlighter) active.Points.Add(p);
        else if (active.Tool == Tool.Number) active.Points[0] = p;
        else active.Points = [active.Points[0], p];
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (grabbed != null) { Finish(); return; }
        if (active == null || active.Tool == Tool.Text) return;
        bool needsDrag = active.Tool is not (Tool.Pen or Tool.Highlighter or Tool.Number);
        if (needsDrag && active.Box is { Width: < 2, Height: < 2 }) shapes.Remove(active);
        else Commit();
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
        if (selected != null && e.Key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            Delete();
            return;
        }
        if (active?.Tool != Tool.Text) return;
        if (e.Key == Key.Escape) Finish();
        else if (e.Key == Key.Enter) active.Text += "\n";
        else if (e.Key == Key.Back)
        {
            if (active.Text.Length > 0) active.Text = active.Text[..StringInfo.ParseCombiningCharacters(active.Text)[^1]];
        }
        else return;
        e.Handled = true;
        InvalidateVisual();
    }

    /// <summary>Ends typing or dragging, as anything else is about to happen.</summary>
    void Finish()
    {
        if (grabbed != null)
        {
            if (selected!.Points[0] != grabbed.Points[0]) Commit();
            grabbed = null;
        }
        else if (active?.Tool == Tool.Text)
        {
            if (string.IsNullOrWhiteSpace(active.Text)) shapes.Remove(active);
            else Commit();
            active = null;
        }
        else return;
        InvalidateVisual();
        Changed?.Invoke();
    }
}
