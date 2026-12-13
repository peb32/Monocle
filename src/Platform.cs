using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Monocle;

public enum HotkeyAction { Open, Active, Full, Region }

/// <summary>Everything the OS must do for us. Rectangles are in desktop units: pixels on Windows, points on macOS.</summary>
public abstract class Platform
{
    public static readonly Platform Current =
        OperatingSystem.IsWindows() ? new WindowsPlatform() :
        OperatingSystem.IsMacOS() ? new MacPlatform() :
        throw new PlatformNotSupportedException("Only Windows and macOS are supported.");

    public abstract string FrameLabel { get; }
    /// <summary>Changes each time Monocle is installed.</summary>
    public abstract string InstallId { get; }
    public abstract PixelPoint Cursor { get; }
    public abstract bool StartAtLogin { get; set; }

    public abstract Task<Bitmap> CaptureRect(PixelRect rect, bool pointer);
    public abstract Task<Bitmap> CaptureWindow(bool underCursor, bool frame, bool pointer);
    public abstract Task<Bitmap> CaptureAll(IReadOnlyList<Screen> screens, bool pointer);
    /// <summary>Null when the user cancels.</summary>
    public abstract Task<Bitmap?> CaptureRegion(IReadOnlyList<Screen> screens, bool pointer);

    /// <summary>Replaces all global shortcuts. The callback runs on the UI thread. Returns the ones the OS refused.</summary>
    public abstract IReadOnlyList<HotkeyAction> SetHotkeys(IReadOnlyDictionary<HotkeyAction, KeyGesture> keys, Action<HotkeyAction> pressed);
    public abstract void ShowInFolder(string path);
}
