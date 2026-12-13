using System.Text.Json;
using Avalonia;
using Avalonia.Input;

namespace Monocle;

public enum Mode { Full, Monitor, Active, UnderCursor, Region }

/// <summary>One capture request. Frame means titlebar and borders on Windows, shadow on macOS.</summary>
public record Shot(Mode Mode, bool Pointer, bool Frame, TimeSpan Delay);

public class Options
{
    public Mode? Mode;
    public bool Background, Tray, Pointer, NoFrame, Copy, Help;
    public TimeSpan? Delay;
    public string? Output;

    public const string Usage = """
        Usage: Monocle [options]
          -f, --fullscreen         Capture all monitors
          -m, --current            Capture the monitor with the pointer
          -a, --activewindow       Capture the active window
          -u, --windowundercursor  Capture the window under the pointer
          -r, --region             Capture a rectangular region
          -p, --pointer            Include the mouse pointer (macOS: not with -a, -u)
          -e, --no-decoration      Leave out titlebar and borders (Windows)
          -S, --no-shadow          Leave out the window shadow (macOS)
          -d, --delay <ms>         Wait before capturing
          -b, --background         Capture without the window, then exit
          -o, --output <file>      File to write (.png, .jpg), with -b
          -c, --copy-image         Copy instead of saving, with -b
              --tray               Start hidden and wait for shortcuts
          -h, --help               Show this help
        """;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new FormatException($"{args[i - 1]} needs a value");
            switch (args[i])
            {
                case "-f" or "--fullscreen": o.Mode = Monocle.Mode.Full; break;
                case "-m" or "--current": o.Mode = Monocle.Mode.Monitor; break;
                case "-a" or "--activewindow": o.Mode = Monocle.Mode.Active; break;
                case "-u" or "--windowundercursor": o.Mode = Monocle.Mode.UnderCursor; break;
                case "-r" or "--region": o.Mode = Monocle.Mode.Region; break;
                case "-p" or "--pointer": o.Pointer = true; break;
                case "-e" or "--no-decoration" or "-S" or "--no-shadow": o.NoFrame = true; break;
                case "-b" or "--background": o.Background = true; break;
                case "-c" or "--copy-image": o.Copy = true; break;
                case "--tray": o.Tray = true; break;
                case "-h" or "--help": o.Help = true; break;
                case "-o" or "--output": o.Output = Path.GetFullPath(Value()); break;
                case "-d" or "--delay":
                    var text = Value();
                    if (!int.TryParse(text, out int ms) || ms is < 0 or > 3_600_000)
                        throw new FormatException($"Invalid delay: {text}");
                    o.Delay = TimeSpan.FromMilliseconds(ms);
                    break;
                default: throw new FormatException($"Unknown option: {args[i]}");
            }
        }
        if (!o.Background && (o.Output != null || o.Copy)) throw new FormatException("-o and -c need -b");
        return o;
    }
}

[Flags] public enum Grip { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, Move = 16 }

public static class Logic
{
    static readonly Dictionary<Key, string> KeyNames = new()
    {
        [Key.PrintScreen] = "Print", [Key.Return] = "Enter", [Key.OemMinus] = "-", [Key.OemPlus] = "=", [Key.OemComma] = ",", [Key.OemPeriod] = ".",
        [Key.OemQuestion] = "/", [Key.OemSemicolon] = ";", [Key.OemQuotes] = "'", [Key.OemOpenBrackets] = "[", [Key.OemCloseBrackets] = "]",
        [Key.OemPipe] = "\\", [Key.OemTilde] = "`",
    };

    // Indexes are the macOS key codes 0 to 50. They name positions on a US keyboard.
    static readonly Key[] MacKeys =
    [
        Key.A, Key.S, Key.D, Key.F, Key.H, Key.G, Key.Z, Key.X, Key.C, Key.V, Key.None, Key.B, Key.Q, Key.W, Key.E, Key.R, Key.Y, Key.T,
        Key.D1, Key.D2, Key.D3, Key.D4, Key.D6, Key.D5, Key.OemPlus, Key.D9, Key.D7, Key.OemMinus, Key.D8, Key.D0, Key.OemCloseBrackets,
        Key.O, Key.U, Key.OemOpenBrackets, Key.I, Key.P, Key.Return, Key.L, Key.J, Key.OemQuotes, Key.K, Key.OemSemicolon, Key.OemPipe,
        Key.OemComma, Key.OemQuestion, Key.N, Key.M, Key.OemPeriod, Key.Tab, Key.Space, Key.OemTilde,
    ];
    static readonly Dictionary<Key, uint> MacOtherKeys = new()
    {
        [Key.Left] = 123, [Key.Right] = 124, [Key.Down] = 125, [Key.Up] = 126, [Key.Home] = 115, [Key.End] = 119, [Key.PageUp] = 116, [Key.PageDown] = 121,
        [Key.Delete] = 117, [Key.Back] = 51, [Key.Decimal] = 65, [Key.Multiply] = 67, [Key.Add] = 69, [Key.Divide] = 75, [Key.Subtract] = 78,
        [Key.NumPad0] = 82, [Key.NumPad1] = 83, [Key.NumPad2] = 84, [Key.NumPad3] = 85, [Key.NumPad4] = 86, [Key.NumPad5] = 87, [Key.NumPad6] = 88,
        [Key.NumPad7] = 89, [Key.NumPad8] = 91, [Key.NumPad9] = 92,
    };
    static readonly uint[] MacFunctionKeys = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90]; // F1 to F20

    public static uint? MacKeyCode(Key key) =>
        key is >= Key.F1 and <= Key.F20 ? MacFunctionKeys[key - Key.F1] :
        MacOtherKeys.TryGetValue(key, out var other) ? other :
        key != Key.None && Array.IndexOf(MacKeys, key) is >= 0 and var i ? (uint)i : null;

    public static string Name(KeyGesture g, bool mac)
    {
        var key = g.Key is >= Key.D0 and <= Key.D9 ? (g.Key - Key.D0).ToString() : KeyNames.GetValueOrDefault(g.Key) ?? g.Key.ToString();
        (KeyModifiers, string)[] mods = mac
            ? [(KeyModifiers.Control, "⌃"), (KeyModifiers.Alt, "⌥"), (KeyModifiers.Shift, "⇧"), (KeyModifiers.Meta, "⌘")]
            : [(KeyModifiers.Meta, "Win+"), (KeyModifiers.Control, "Ctrl+"), (KeyModifiers.Alt, "Alt+"), (KeyModifiers.Shift, "Shift+")];
        return string.Concat(mods.Where(m => g.KeyModifiers.HasFlag(m.Item1)).Select(m => m.Item2)) + key;
    }

    /// <summary>False for keys people type with: as a global shortcut they would stop working everywhere else.</summary>
    public static bool CanBeGlobal(KeyGesture g) =>
        g.Key is Key.PrintScreen or Key.Pause or (>= Key.F1 and <= Key.F24)
        || (g.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;

    /// <summary>Reads GitHub's answer about the latest release. Null when it is not newer than current.</summary>
    public static Update? NewerRelease(string json, Version current, string assetSuffix)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version <= current) return null;
        var url = release.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString()!.EndsWith(assetSuffix))
            .Select(a => a.GetProperty("browser_download_url").GetString())
            .FirstOrDefault() ?? release.GetProperty("html_url").GetString();
        return url != null && url.StartsWith("https://github.com/") ? new(version, url) : null; // it gets opened, so trust nothing else
    }

    /// <summary>The part of the front window under p that is on this screen, in view units. Empty when there is none.</summary>
    public static Rect WindowAt(IReadOnlyList<PixelRect> windows, PixelRect screen, Size view, Point p)
    {
        double sx = view.Width / screen.Width, sy = view.Height / screen.Height;
        foreach (var w in windows)
        {
            var on = w.Intersect(screen);
            var r = new Rect((on.X - screen.X) * sx, (on.Y - screen.Y) * sy, on.Width * sx, on.Height * sy);
            if (on.Width > 0 && on.Height > 0 && r.Contains(p)) return r;
        }
        return default;
    }

    /// <summary>Where the toolbar goes: below the selection, else above it, else inside it.</summary>
    public static Point PlaceBar(Rect sel, Size bar, Size screen)
    {
        const double Gap = 10, Label = 40; // the size label sits on top of the selection
        double x = Math.Max(Gap, Math.Min(sel.Right - bar.Width, screen.Width - bar.Width - Gap));
        double y = sel.Bottom + Gap;
        if (y + bar.Height + Gap > screen.Height) y = sel.Top - Label - bar.Height;
        if (y < Gap) y = Math.Max(Gap, Math.Min(sel.Bottom, screen.Height) - bar.Height - Gap);
        return new(x, y);
    }

    public static string DefaultPath(string folder, DateTime now, Func<string, bool> exists)
    {
        var stem = Path.Combine(folder, $"Screenshot_{now:yyyyMMdd_HHmmss}");
        var path = stem + ".png";
        for (int n = 1; exists(path); n++) path = $"{stem}-{n}.png";
        return path;
    }

    public static Grip HitTest(Rect sel, Point p, double margin)
    {
        if (sel.Width <= 0 || sel.Height <= 0 || !sel.Inflate(margin).Contains(p)) return Grip.None;
        var g = Grip.None;
        if (Math.Abs(p.X - sel.Left) <= margin) g |= Grip.Left;
        else if (Math.Abs(p.X - sel.Right) <= margin) g |= Grip.Right;
        if (Math.Abs(p.Y - sel.Top) <= margin) g |= Grip.Top;
        else if (Math.Abs(p.Y - sel.Bottom) <= margin) g |= Grip.Bottom;
        return g == Grip.None ? Grip.Move : g;
    }

    /// <summary>Moves the gripped edges of a selection, keeping it normalized and inside bounds.</summary>
    public static Rect Drag(Rect start, Grip grip, Vector d, Size bounds)
    {
        if (grip == Grip.Move)
            return start.WithX(Math.Clamp(start.X + d.X, 0, Math.Max(0, bounds.Width - start.Width)))
                        .WithY(Math.Clamp(start.Y + d.Y, 0, Math.Max(0, bounds.Height - start.Height)));
        double X(double v, Grip g) => grip.HasFlag(g) ? Math.Clamp(v + d.X, 0, bounds.Width) : v;
        double Y(double v, Grip g) => grip.HasFlag(g) ? Math.Clamp(v + d.Y, 0, bounds.Height) : v;
        return new Rect(new Point(X(start.Left, Grip.Left), Y(start.Top, Grip.Top)),
                        new Point(X(start.Right, Grip.Right), Y(start.Bottom, Grip.Bottom))).Normalize();
    }
}
