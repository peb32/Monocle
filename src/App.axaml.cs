using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Monocle;

public class App : Application
{
    static readonly Platform Os = Platform.Current;
    IClassicDesktopStyleApplicationLifetime desktop = null!;
    MainWindow window = null!;
    CancellationTokenSource? countdown;
    readonly Dictionary<HotkeyAction, (NativeMenuItem Item, string Label)> trayItems = [];
    SettingsWindow? settings;
    bool capturing;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime classic) return;
        desktop = classic;
        Dispatcher.UIThread.Post(Program.Options.Background ? RunBackground : RunTray);
    }

    /// <summary>Command line capture: no window, no tray icon, exit code 0, or 1 on failure or cancel.</summary>
    async void RunBackground()
    {
        var o = Program.Options;
        int code = 1;
        try
        {
            await Task.Delay(o.Delay ?? default);
            var host = new Window();
            var image = await Grab(new Shot(o.Mode ?? Mode.Full, o.Pointer, !o.NoFrame, default), host.Screens.All);
            if (image != null)
            {
                if (o.Copy) await Images.Copy(image, host);
                if (o.Output != null) Images.Save(image, o.Output, true);
                else if (!o.Copy) Console.WriteLine(Images.SaveDefault(image));
                code = 0;
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
        desktop.Shutdown(code);
    }

    void RunTray()
    {
        window = new MainWindow(this);
        AddTrayIcon();
        ApplyHotkeys();
        if (HotkeyProblem != null) Toast.Show(HotkeyProblem, null);
        _ = Program.Listen(Handle);
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); };
        if (Settings.Current.WelcomedInstall != Os.InstallId && Program.Options.Mode == null) ShowWelcome();
        else if (!Program.Options.Tray) Handle(Program.Options);
    }

    void Handle(Options o)
    {
        if (o.Tray) return;
        var s = Settings.Current;
        _ = Capture(new Shot(o.Mode ?? Mode.Full, o.Pointer || s.Pointer, s.Frame && !o.NoFrame, o.Delay ?? default), true);
    }

    void OnHotkey(HotkeyAction action)
    {
        // Never throw away annotations in progress: bring the window forward instead.
        if (action == HotkeyAction.Open && window.HasUnsavedAnnotations) { ShowWindow(); return; }
        var mode = action switch { HotkeyAction.Active => Mode.Active, HotkeyAction.Region => Mode.Region, _ => Mode.Full };
        _ = Capture(new Shot(mode, Settings.Current.Pointer, Settings.Current.Frame, default), action == HotkeyAction.Open);
    }

    /// <summary>What to tell the user about shortcuts the OS refused, or null.</summary>
    public string? HotkeyProblem { get; private set; }

    /// <summary>Registers the shortcuts from the settings and shows them everywhere. Returns the refused ones.</summary>
    public IReadOnlyList<HotkeyAction> ApplyHotkeys()
    {
        var keys = new Dictionary<HotkeyAction, KeyGesture>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
            if (Settings.Current.Shortcut(action) is { } g) keys[action] = g;
        var failed = Os.SetHotkeys(keys, OnHotkey);
        HotkeyProblem = failed.Count == 0 ? null
            : "Shortcut taken by another app: " + string.Join(", ", failed.Select(Settings.Current.ShortcutName)) + ". Pick other keys in Settings.";
        foreach (var (action, (item, label)) in trayItems)
            item.Header = Settings.Current.ShortcutName(action) is { } name ? $"{label} ({name})" : label;
        window.ShowShortcuts();
        return failed;
    }

    public void PauseHotkeys() => Os.SetHotkeys(new Dictionary<HotkeyAction, KeyGesture>(), OnHotkey);

    void ShowWelcome()
    {
        var welcome = new WelcomeWindow(this);
        welcome.Closed += (_, _) => { Settings.Current.WelcomedInstall = Os.InstallId; Settings.Current.Save(); };
        welcome.Show();
        welcome.Activate();
    }

    public void ShowSettings()
    {
        if (settings == null)
        {
            settings = new SettingsWindow(this);
            settings.Closed += (_, _) => settings = null;
            settings.Show();
        }
        settings.Activate();
    }

    public void CancelCountdown() => countdown?.Cancel();

    /// <summary>Captures into the window, or with gui false saves to the default folder and shows a notice.</summary>
    public async Task Capture(Shot shot, bool gui)
    {
        if (capturing) return;
        capturing = true;
        bool wasVisible = false;
        try
        {
            if (shot.Delay > TimeSpan.Zero)
            {
                countdown = new();
                for (var left = shot.Delay; left > TimeSpan.Zero; left -= TimeSpan.FromSeconds(1))
                {
                    window.ShowCountdown((int)Math.Ceiling(left.TotalSeconds));
                    await Task.Delay(left < TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1), countdown.Token);
                }
            }
            Toast.CloseCurrent();
            wasVisible = window.IsVisible;
            if (wasVisible)
            {
                window.Hide();
                await Task.Delay(250); // lets the OS finish its hide animation and focus the next window
            }
            var image = await Grab(shot, window.Screens.All);
            if (image != null && gui) { window.SetImage(image); wasVisible = true; }
            else if (image != null)
            {
                var path = Images.SaveDefault(image);
                Toast.Show($"Screenshot saved\n{Path.GetFileName(path)}\nClick to show in folder", path);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (gui) { window.SetStatus(e.Message); wasVisible = true; }
        catch (Exception e) { Toast.Show("Screenshot failed\n" + e.Message, null); }
        finally
        {
            countdown = null;
            capturing = false;
            window.ShowCountdown(0);
            if (wasVisible) ShowWindow();
        }
    }

    static async Task<Bitmap?> Grab(Shot shot, IReadOnlyList<Screen> screens)
    {
        var cursor = Os.Cursor;
        return shot.Mode switch
        {
            Mode.Full => await Os.CaptureAll(screens, shot.Pointer),
            Mode.Monitor => await Os.CaptureRect((screens.FirstOrDefault(s => s.Bounds.Contains(cursor)) ?? screens[0]).Bounds, shot.Pointer),
            Mode.Region => await Os.CaptureRegion(screens, shot.Pointer),
            _ => await Os.CaptureWindow(shot.Mode == Mode.UnderCursor, shot.Frame, shot.Pointer),
        };
    }

    void ShowWindow()
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    void AddTrayIcon()
    {
        NativeMenuItem Item(string text, Action run)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => run();
            return item;
        }
        var menu = new NativeMenu { Item("Open Monocle", ShowWindow), new NativeMenuItemSeparator() };
        foreach (var (action, label) in SettingsWindow.Labels)
        {
            var item = Item(label, () => OnHotkey(action));
            trayItems[action] = (item, label);
            menu.Add(item);
        }
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Settings...", ShowSettings));
        menu.Add(Item("Quit", () => desktop.Shutdown()));
        var tray = new TrayIcon { Icon = window.Icon, ToolTipText = "Monocle", Menu = menu };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }
}
