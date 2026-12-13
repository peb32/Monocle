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
          -p, --pointer            Include the mouse pointer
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
    static readonly uint[] MacFunctionKeys = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90]; // F1 to F20

    public static uint? MacKeyCode(Key key) =>
        key is >= Key.F1 and <= Key.F20 ? MacFunctionKeys[key - Key.F1] :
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
