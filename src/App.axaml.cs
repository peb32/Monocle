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
    readonly Dictionary<Mode, (NativeMenuItem Item, string Label)> trayItems = [];
    SettingsWindow? settings;
    PermissionWindow? permission;
    NativeMenu menu = null!;
    bool capturing, updateOffered;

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
            var image = o.Mode == Mode.Region
                ? (await RegionWindow.Select(Os, host.Screens.All, o.Pointer, false))?.Image
                : await Grab(new Shot(o.Mode ?? Mode.Full, o.Pointer, default), host.Screens.All);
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
        _ = Program.Listen(Handle);
        InputElement.KeyDownEvent.AddClassHandler<Window>(OnWindowKey);
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); };
        if (!Blocked()) Start();
        CheckForUpdates();
    }

    /// <summary>Opens what the user should see first.</summary>
    public void Start()
    {
        if (HotkeyProblem != null) ShowSettings(); // it says which one, and other keys can be picked there
        // On macOS --tray means start at login, where a welcome would only be in the way. Windows setup starts us with it.
        bool login = Program.Options.Tray && OperatingSystem.IsMacOS();
        if (Settings.Current.WelcomedInstall != Os.InstallId && Program.Options.Mode == null && !login) ShowWelcome();
        else if (!Program.Options.Tray) Handle(Program.Options);
    }

    /// <summary>Shows how to allow screen recording instead of whatever was asked for, when nothing would work without it.</summary>
    bool Blocked()
    {
        if (Os.CanCapture) return false;
        foreach (var w in desktop.Windows.Where(w => w != permission && w.IsVisible).ToList()) w.Close(); // the permission can be taken away later
        if (permission == null)
        {
            permission = new PermissionWindow(this);
            permission.Closed += (_, _) => permission = null;
            permission.Show();
        }
        permission.Activate();
        return true;
    }

    public void Restart() { Os.Relaunch(); desktop.Shutdown(); }

    // Without a menu bar of its own, macOS gives an app none of these.
    void OnWindowKey(Window w, KeyEventArgs e)
    {
        bool mac = OperatingSystem.IsMacOS();
        if (e.KeyModifiers != (mac ? KeyModifiers.Meta : KeyModifiers.Control)) return;
        if (e.Key == Key.W) w.Close();
        else if (e.Key == Key.OemComma) ShowSettings();
        else if (e.Key == Key.Q && mac) desktop.Shutdown();
        else return;
        e.Handled = true;
    }

    void Handle(Options o)
    {
        if (o.Tray) return;
        if (o.Mode == null && o.Delay == null) { ShowWindow(); return; }
        _ = Capture(new Shot(o.Mode ?? Mode.Full, o.Pointer || Settings.Current.Pointer, o.Delay ?? default), true);
    }

    void OnHotkey(Mode mode) => _ = Capture(new Shot(mode, Settings.Current.Pointer, default), false);

    /// <summary>What to tell the user about shortcuts the OS refused, or null.</summary>
    public string? HotkeyProblem { get; private set; }

    /// <summary>Registers the shortcuts from the settings and shows them everywhere. Returns the refused ones.</summary>
    public IReadOnlyList<Mode> ApplyHotkeys()
    {
        var keys = new Dictionary<Mode, KeyGesture>();
        foreach (var action in Enum.GetValues<Mode>())
            if (Settings.Current.Shortcut(action) is { } g) keys[action] = g;
        var failed = Os.SetHotkeys(keys, OnHotkey);
        HotkeyProblem = failed.Count == 0 ? null
            : "Shortcut taken by another app: " + string.Join(", ", failed.Select(Settings.Current.ShortcutName)) + ". Pick other keys in Settings.";
        foreach (var (action, (item, label)) in trayItems)
            item.Header = Settings.Current.ShortcutName(action) is { } name ? $"{label} ({name})" : label;
        window.ShowShortcuts();
        return failed;
    }

    public void PauseHotkeys() => Os.SetHotkeys(new Dictionary<Mode, KeyGesture>(), OnHotkey);

    void ShowWelcome()
    {
        var welcome = new WelcomeWindow(this);
        welcome.Closed += (_, _) => { Settings.Current.WelcomedInstall = Os.InstallId; Settings.Current.Save(); };
        welcome.Show();
        welcome.Activate();
    }

    public void ShowSettings()
    {
        if (Blocked()) return;
        if (settings == null)
        {
            settings = new SettingsWindow(this);
            settings.Closed += (_, _) => settings = null;
            settings.Show();
        }
        settings.Activate();
    }

    public void CancelCountdown() => countdown?.Cancel();

    /// <summary>Asks GitHub when the user allowed it, and offers a newer version in the window and the tray menu.</summary>
    public async void CheckForUpdates()
    {
        if (!Settings.Current.CheckUpdates || updateOffered || await Updates.Find() is not { } found || updateOffered) return;
        updateOffered = true;
        window.ShowUpdate(found);
        var item = new NativeMenuItem($"Get Monocle {found.Version}");
        item.Click += (_, _) => Download(found);
        menu.Items.Insert(1, item);
    }

    public async void Download(Update found) => await window.Launcher.LaunchUriAsync(new Uri(found.Url));

    /// <summary>
    /// Takes a screenshot and saves it. An area is edited on the screen and also copied. Everything else opens in the window,
    /// and so does an area chosen from there.
    /// </summary>
    public async Task Capture(Shot shot, bool fromWindow)
    {
        if (capturing || Blocked()) return;
        if (!window.SaveEdits()) { ShowWindow(); return; } // never throw away drawings
        capturing = true;
        List<Window> hidden = [];
        bool show = false;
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
            bool region = shot.Mode == Mode.Region;
            if (fromWindow || !region) hidden = [.. desktop.Windows.Where(w => w.IsVisible)];
            foreach (var w in hidden) w.Hide();
            if (hidden.Count > 0) await Task.Delay(250); // lets the OS finish its hide animation and focus the next window

            var selection = region ? await RegionWindow.Select(Os, window.Screens.All, shot.Pointer, !fromWindow) : new(await Grab(shot, window.Screens.All), true);
            if (selection == null) return;
            string? path = null, problem = null;
            try { path = Images.SaveDefault(selection.Image); }
            catch (Exception e) { problem = "Not saved. " + e.Message; }
            if (region)
                try { await Images.Copy(selection.Image, window); }
                catch (Exception e) { problem = $"{problem} Not copied. {e.Message}".Trim(); }
            show = fromWindow || selection.Open || problem != null;
            if (show) window.SetImage(selection.Image, path, problem);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { window.SetStatus(e.Message); show = true; }
        finally
        {
            countdown = null;
            capturing = false;
            window.ShowCountdown(0);
            foreach (var w in hidden) w.Show();
            if (show || hidden.Contains(window)) ShowWindow();
        }
    }

    static async Task<Bitmap> Grab(Shot shot, IReadOnlyList<Screen> screens)
    {
        var cursor = Os.Cursor;
        return shot.Mode switch
        {
            Mode.Monitor => await Os.CaptureRect((screens.FirstOrDefault(s => s.Bounds.Contains(cursor)) ?? screens[0]).Bounds, shot.Pointer),
            _ => await Os.CaptureAll(screens, shot.Pointer),
        };
    }

    void ShowWindow()
    {
        if (Blocked()) return;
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
        menu = new NativeMenu { Item("Open Monocle", ShowWindow), new NativeMenuItemSeparator() };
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
        if (OperatingSystem.IsMacOS())
        {
            tray.Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Monocle/Assets/tray-mac.png")));
            MacOSProperties.SetIsTemplateIcon(tray, true); // macOS colors it to match the menu bar
        }
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }
}
