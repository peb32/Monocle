using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Win32.Input;
using Microsoft.Win32;

namespace Monocle;

[SupportedOSPlatform("windows")]
public class WindowsPlatform : Platform
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public override string FrameLabel => "Include window titlebar and borders";

    // Setup writes a new uninstaller every time. Without one (a development build) this is a fixed date.
    public override string InstallId => File.GetLastWriteTimeUtc(Path.Combine(AppContext.BaseDirectory, "Uninstall.exe")).Ticks.ToString();

    public override PixelPoint Cursor => GetCursorPos(out var p) ? new(p.X, p.Y) : default;

    public override bool StartAtLogin
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Monocle") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Monocle", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("Monocle", false);
        }
    }

    public override Task<Bitmap> CaptureRect(PixelRect r, bool pointer)
    {
        var screen = GetDC(0);
        var mem = CreateCompatibleDC(screen);
        var info = new BITMAPINFOHEADER { Size = 40, Width = r.Width, Height = -r.Height, Planes = 1, BitCount = 32 };
        var dib = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
        try
        {
            if (dib == 0) throw new InvalidOperationException("Not enough memory for the screenshot.");
            var old = SelectObject(mem, dib);
            try
            {
                const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
                if (!BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, SrcCopy | CaptureBlt))
                    throw new Win32Exception();
                if (pointer) DrawPointer(mem, r.Position);
                GdiFlush();
                return Task.FromResult<Bitmap>(new WriteableBitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, bits, r.Size, new(96, 96), r.Width * 4));
            }
            finally { SelectObject(mem, old); }
        }
        finally { DeleteObject(dib); DeleteDC(mem); ReleaseDC(0, screen); }
    }

    static void DrawPointer(nint dc, PixelPoint origin)
    {
        var ci = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || ci.Flags != 1 || !GetIconInfo(ci.Cursor, out var ii)) return;
        DrawIconEx(dc, ci.Pos.X - ii.HotX - origin.X, ci.Pos.Y - ii.HotY - origin.Y, ci.Cursor, 0, 0, 0, 0, 3);
        DeleteObject(ii.Mask);
        DeleteObject(ii.Color);
    }

    // shortcut: crops the screen, so rounded corners show what is behind them; use Windows.Graphics.Capture for transparency.
    public override Task<Bitmap> CaptureWindow(bool underCursor, bool frame, bool pointer)
    {
        nint hwnd = GetForegroundWindow();
        if (underCursor && GetCursorPos(out var p)) hwnd = GetAncestor(WindowFromPoint(p), 2);
        if (hwnd == 0) throw new InvalidOperationException("No window found.");
        RECT r;
        if (frame)
        {
            // Extended frame bounds: the visible window, without the invisible resize border.
            if (DwmGetWindowAttribute(hwnd, 9, out r, 16) != 0 && !GetWindowRect(hwnd, out r)) throw new Win32Exception();
        }
        else
        {
            POINT origin = default;
            if (!GetClientRect(hwnd, out r) || !ClientToScreen(hwnd, ref origin)) throw new Win32Exception();
            r = new RECT { Left = origin.X, Top = origin.Y, Right = origin.X + r.Right, Bottom = origin.Y + r.Bottom };
        }
        var visible = new PixelRect(new PixelPoint(r.Left, r.Top), new PixelPoint(r.Right, r.Bottom)).Intersect(VirtualScreen);
        if (visible.Width <= 0 || visible.Height <= 0) throw new InvalidOperationException("The window is not on screen.");
        return CaptureRect(visible, pointer);
    }

    public override IReadOnlyList<PixelRect> Windows()
    {
        var found = new List<PixelRect>();
        EnumWindows((hwnd, _) =>
        {
            const int ClickThrough = 0x20, Overlay = 0x08080000; // layered and never active: invisible game overlays, tooltips
            int style = GetWindowLong(hwnd, -20);
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || (style & ClickThrough) != 0 || (style & Overlay) == Overlay) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // other desktops and sleeping store apps
            var name = new char[16];
            if (new string(name, 0, GetClassName(hwnd, name, name.Length)) is "Progman" or "WorkerW") return true; // the desktop
            if (DwmGetWindowAttribute(hwnd, 9, out RECT r, 16) == 0 && r.Right - r.Left >= 20 && r.Bottom - r.Top >= 20)
                found.Add(new(new PixelPoint(r.Left, r.Top), new PixelPoint(r.Right, r.Bottom)));
            return true;
        }, 0);
        return found;
    }

    static PixelRect VirtualScreen => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    public override Task<Bitmap> CaptureAll(IReadOnlyList<Screen> screens, bool pointer) => CaptureRect(VirtualScreen, pointer);

    Thread? hotkeys;
    uint hotkeysId;

    public override IReadOnlyList<Mode> SetHotkeys(IReadOnlyDictionary<Mode, KeyGesture> keys, Action<Mode> pressed)
    {
        const uint NoRepeat = 0x4000, WmQuit = 0x0012, WmHotkey = 0x0312;
        if (hotkeys != null)
        {
            PostThreadMessage(hotkeysId, WmQuit, 0, 0);
            hotkeys.Join();
            hotkeys = null;
        }
        if (keys.Count == 0) return [];
        var ready = new TaskCompletionSource<List<Mode>>();
        // Own thread: WM_HOTKEY without a window is a thread message, which Avalonia's loop would drop.
        hotkeys = new Thread(() =>
        {
            hotkeysId = GetCurrentThreadId();
            var failed = new List<Mode>();
            foreach (var (action, g) in keys)
            {
                // KeyModifiers has the same values as MOD_ALT, MOD_CONTROL, MOD_SHIFT and MOD_WIN.
                int key = KeyInterop.VirtualKeyFromKey(g.Key);
                if (key == 0 || !RegisterHotKey(0, (int)action, (uint)g.KeyModifiers | NoRepeat, (uint)key)) failed.Add(action);
            }
            ready.SetResult(failed);
            while (GetMessage(out var msg, 0, 0, 0) > 0)
            {
                if (msg.Message != WmHotkey) continue;
                var action = (Mode)msg.WParam;
                Dispatcher.UIThread.Post(() => pressed(action));
            }
            foreach (var action in keys.Keys) UnregisterHotKey(0, (int)action);
        }) { IsBackground = true };
        hotkeys.Start();
        return ready.Task.Result;
    }

    public override void ShowInFolder(string path) => Process.Start("explorer.exe", $"/select,\"{path}\"");

    public static void AttachParentConsole() => AttachConsole(-1);
    public static void LetOthersTakeFocus() => AllowSetForegroundWindow(-1);

    struct POINT { public int X, Y; }
    struct RECT { public int Left, Top, Right, Bottom; }
    struct MSG { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public POINT Pt; public uint Private; }
    struct CURSORINFO { public int Size, Flags; public nint Cursor; public POINT Pos; }
    struct ICONINFO { public int IsIcon, HotX, HotY; public nint Mask, Color; }
    struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }

    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CURSORINFO ci);
    [DllImport("user32")] static extern bool GetIconInfo(nint icon, out ICONINFO ii);
    [DllImport("user32")] static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, int step, nint brush, int flags);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetAncestor(nint hwnd, int flags);
    [DllImport("user32", SetLastError = true)] static extern bool GetWindowRect(nint hwnd, out RECT r);
    [DllImport("user32", SetLastError = true)] static extern bool GetClientRect(nint hwnd, out RECT r);
    [DllImport("user32", SetLastError = true)] static extern bool ClientToScreen(nint hwnd, ref POINT p);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32")] static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32", EntryPoint = "PostThreadMessageW")] static extern bool PostThreadMessage(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32", EntryPoint = "GetMessageW")] static extern int GetMessage(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("kernel32")] static extern bool AttachConsole(int pid);
    delegate bool WindowCallback(nint hwnd, nint data);
    [DllImport("user32")] static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, [Out] char[] name, int max);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [DllImport("gdi32", SetLastError = true)] static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint op);
}
