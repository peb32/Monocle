using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Monocle;

/// <summary>Everything the OS must do for us. Rectangles are in desktop units: pixels on Windows, points on macOS.</summary>
public abstract class Platform
{
    public static readonly Platform Current =
        OperatingSystem.IsWindows() ? new WindowsPlatform() :
        OperatingSystem.IsMacOS() ? new MacPlatform() :
        throw new PlatformNotSupportedException("Only Windows and macOS are supported.");

    /// <summary>Changes each time Monocle is installed.</summary>
    public abstract string InstallId { get; }
    public abstract PixelPoint Cursor { get; }
    public abstract bool StartAtLogin { get; set; }

    /// <summary>False while the OS does not let Monocle see the screen, so nothing would work.</summary>
    public virtual bool CanCapture => true;
    /// <summary>Opens the place where the user can allow it.</summary>
    public virtual void AskToCapture() { }
    /// <summary>Starts a new Monocle. The caller quits this one.</summary>
    public virtual void Relaunch() { }

    public abstract Task<Bitmap> CaptureRect(PixelRect rect, bool pointer);
    public abstract Task<Bitmap> CaptureAll(IReadOnlyList<Screen> screens, bool pointer);
    /// <summary>The visible windows of all apps, front to back.</summary>
    public abstract IReadOnlyList<PixelRect> Windows();
    /// <summary>Puts a window that was just shown above everything else on its screen.</summary>
    public virtual void RaiseOverlay(Window window) { }

    /// <summary>Replaces all global shortcuts. The callback runs on the UI thread. Returns the ones the OS refused.</summary>
    public abstract IReadOnlyList<Mode> SetHotkeys(IReadOnlyDictionary<Mode, KeyGesture> keys, Action<Mode> pressed);
    public abstract void ShowInFolder(string path);
}
