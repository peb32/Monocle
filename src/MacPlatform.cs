using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Monocle;

/// <summary>Uses the screencapture tool that ships with macOS for pixels, and CoreGraphics to find windows.</summary>
[SupportedOSPlatform("macos")]
public class MacPlatform : Platform
{
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    static string AgentPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/LaunchAgents/monocle.plist");

    public override string FrameLabel => "Include window shadow";

    // Copying the app from the disk image makes a new file, so a new inode. Its dates are copied and do not change.
    public override string InstallId
    {
        get
        {
            using var p = Process.Start(new ProcessStartInfo("/usr/bin/stat", ["-f", "%i", Environment.ProcessPath!]) { RedirectStandardOutput = true })!;
            return p.StandardOutput.ReadToEnd().Trim();
        }
    }

    public override PixelPoint Cursor { get { var p = CursorPoint(); return new((int)p.X, (int)p.Y); } }

    public override bool StartAtLogin
    {
        get => File.Exists(AgentPath);
        set
        {
            if (!value) { File.Delete(AgentPath); return; }
            // macOS runs quarantined apps from a temporary path until they are moved.
            if (Environment.ProcessPath!.Contains("/AppTranslocation/") || Environment.ProcessPath.StartsWith("/Volumes/"))
                throw new InvalidOperationException("Move Monocle to Applications first.");
            Directory.CreateDirectory(Path.GetDirectoryName(AgentPath)!);
            File.WriteAllText(AgentPath, $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0"><dict>
                  <key>Label</key><string>monocle</string>
                  <key>ProgramArguments</key><array><string>{SecurityElement.Escape(Environment.ProcessPath)}</string><string>--tray</string></array>
                  <key>RunAtLoad</key><true/>
                </dict></plist>
                """);
        }
    }

    public override async Task<Bitmap> CaptureRect(PixelRect r, bool pointer) =>
        await Run([.. pointer ? ["-C"] : Array.Empty<string>(), $"-R{r.X},{r.Y},{r.Width},{r.Height}"])
        ?? throw new InvalidOperationException("screencapture made no image.");

    // shortcut: screencapture cannot draw the pointer on a single window; needs ScreenCaptureKit.
    public override async Task<Bitmap> CaptureWindow(bool underCursor, bool frame, bool pointer) =>
        await Run([.. frame ? Array.Empty<string>() : ["-o"], $"-l{FindWindow(underCursor)}"])
        ?? throw new InvalidOperationException("screencapture made no image.");

    public override async Task<Bitmap> CaptureAll(IReadOnlyList<Screen> screens, bool pointer)
    {
        if (screens.Count == 1) return await CaptureRect(screens[0].Bounds, pointer);
        var all = screens.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
        var shots = new List<(PixelRect Bounds, Bitmap Image)>();
        foreach (var s in screens) shots.Add((s.Bounds, await CaptureRect(s.Bounds, pointer)));
        double scale = shots.Max(s => (double)s.Image.PixelSize.Width / s.Bounds.Width);
        var result = new RenderTargetBitmap(new PixelSize((int)(all.Width * scale), (int)(all.Height * scale)));
        using var ctx = result.CreateDrawingContext();
        foreach (var (b, image) in shots)
            ctx.DrawImage(image, new Rect((b.X - all.X) * scale, (b.Y - all.Y) * scale, b.Width * scale, b.Height * scale));
        return result;
    }

    public override Task<Bitmap?> CaptureRegion(IReadOnlyList<Screen> screens, bool pointer) => Run(["-i", "-s"]);

    static async Task<Bitmap?> Run(string[] args)
    {
        if (!CGPreflightScreenCaptureAccess())
        {
            CGRequestScreenCaptureAccess();
            throw new InvalidOperationException("Allow Monocle in System Settings > Privacy & Security > Screen Recording, then restart it.");
        }
        var dir = Directory.CreateTempSubdirectory("monocle");
        try
        {
            var file = Path.Combine(dir.FullName, "shot.png");
            using var p = Process.Start("/usr/sbin/screencapture", ["-x", .. args, file]);
            await p.WaitForExitAsync();
            return File.Exists(file) ? new Bitmap(file) : null;
        }
        finally { dir.Delete(true); }
    }

    static CGPoint CursorPoint()
    {
        var e = CGEventCreate(0);
        var p = CGEventGetLocation(e);
        CFRelease(e);
        return p;
    }

    static int FindWindow(bool underCursor)
    {
        var cursor = CursorPoint();
        var list = CGWindowListCopyWindowInfo(1 | 16, 0); // on screen, without desktop elements; front to back
        if (list == 0) throw new InvalidOperationException("No window found.");
        try
        {
            for (nint i = 0; i < CFArrayGetCount(list); i++)
            {
                var w = CFArrayGetValueAtIndex(list, i);
                int layer = Number(w, "kCGWindowLayer");
                if (Number(w, "kCGWindowOwnerPID") == Environment.ProcessId) continue;
                if (!CGRectMakeWithDictionaryRepresentation(Value(w, "kCGWindowBounds"), out var r)) continue;
                if (r.W < 20 || r.H < 20 || Alpha(w) == 0) continue; // invisible helper windows
                // 0 normal, 3 floating, 8 modal, 101 popup menu. Others are the Dock, menu bar and system overlays.
                bool match = underCursor
                    ? layer is 0 or 3 or 8 or 101 && cursor.X >= r.X && cursor.X < r.X + r.W && cursor.Y >= r.Y && cursor.Y < r.Y + r.H
                    : layer == 0;
                if (match) return Number(w, "kCGWindowNumber");
            }
        }
        finally { CFRelease(list); }
        throw new InvalidOperationException("No window found.");
    }

    static nint Value(nint dict, string key)
    {
        var k = CFStringCreateWithCString(0, key, 0x08000100);
        var v = CFDictionaryGetValue(dict, k);
        CFRelease(k);
        return v;
    }

    static int Number(nint dict, string key)
    {
        var v = Value(dict, key);
        return v != 0 && CFNumberGetValue(v, 3, out int n) ? n : -1;
    }

    static double Alpha(nint window)
    {
        var v = Value(window, "kCGWindowAlpha");
        return v != 0 && CFNumberGetDouble(v, 13, out double a) ? a : 1;
    }

    static Action<HotkeyAction>? pressed;
    readonly List<nint> hotkeys = [];

    public override unsafe IReadOnlyList<HotkeyAction> SetHotkeys(IReadOnlyDictionary<HotkeyAction, KeyGesture> keys, Action<HotkeyAction> callback)
    {
        var target = GetApplicationEventTarget();
        if (pressed == null)
        {
            var type = new EventTypeSpec { Class = 0x6B657962, Kind = 5 }; // 'keyb', hot key pressed
            if (InstallEventHandler(target, &OnHotkey, 1, &type, 0, 0) != 0) return [.. keys.Keys];
        }
        pressed = callback;
        foreach (var hotkey in hotkeys) UnregisterEventHotKey(hotkey);
        hotkeys.Clear();
        var failed = new List<HotkeyAction>();
        foreach (var (action, g) in keys)
        {
            uint mods = (g.KeyModifiers.HasFlag(KeyModifiers.Meta) ? 0x100u : 0) | (g.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0x200u : 0)
                | (g.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0x800u : 0) | (g.KeyModifiers.HasFlag(KeyModifiers.Control) ? 0x1000u : 0);
            var id = new EventHotKeyID { Signature = 0x4D4E434C, Id = (uint)action };
            if (Logic.MacKeyCode(g.Key) is { } code && RegisterEventHotKey(code, mods, id, target, 0, out var hotkey) == 0) hotkeys.Add(hotkey);
            else failed.Add(action);
        }
        return failed;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int OnHotkey(nint next, nint e, nint data)
    {
        if (GetEventParameter(e, 0x2D2D2D2D, 0x686B6964, 0, 8, 0, out var id) == 0) // '----', 'hkid'
            Dispatcher.UIThread.Post(() => pressed?.Invoke((HotkeyAction)id.Id));
        return 0;
    }

    public override void ShowInFolder(string path) => Process.Start("/usr/bin/open", ["-R", path]);

    readonly record struct CGPoint(double X, double Y);
    struct CGRect { public double X, Y, W, H; }
    struct EventTypeSpec { public uint Class, Kind; }
    struct EventHotKeyID { public uint Signature, Id; }

    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGPreflightScreenCaptureAccess();
    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRequestScreenCaptureAccess();
    [DllImport(CG)] static extern nint CGEventCreate(nint source);
    [DllImport(CG)] static extern CGPoint CGEventGetLocation(nint e);
    [DllImport(CG)] static extern nint CGWindowListCopyWindowInfo(uint options, uint relativeTo);
    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRectMakeWithDictionaryRepresentation(nint dict, out CGRect rect);
    [DllImport(CF)] static extern void CFRelease(nint o);
    [DllImport(CF)] static extern nint CFArrayGetCount(nint array);
    [DllImport(CF)] static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CF)] static extern nint CFDictionaryGetValue(nint dict, nint key);
    [DllImport(CF)] static extern nint CFStringCreateWithCString(nint allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string s, uint encoding);
    [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFNumberGetValue(nint number, nint type, out int value);
    [DllImport(CF, EntryPoint = "CFNumberGetValue")] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFNumberGetDouble(nint number, nint type, out double value);
    [DllImport(Carbon)] static extern nint GetApplicationEventTarget();
    [DllImport(Carbon)] static extern unsafe int InstallEventHandler(nint target, delegate* unmanaged[Cdecl]<nint, nint, nint, int> handler, nuint count, EventTypeSpec* types, nint data, nint handlerRef);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID id, nint target, uint options, out nint hotKeyRef);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(nint hotKeyRef);
    [DllImport(Carbon)] static extern int GetEventParameter(nint e, uint name, uint type, nint actualType, nuint size, nint actualSize, out EventHotKeyID value);
}
