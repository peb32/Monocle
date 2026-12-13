using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Monocle;

/// <summary>All preferences. Every change applies at once.</summary>
public partial class SettingsWindow : Window
{
    const string Help = "Click a shortcut, then press the new keys.";
    public static readonly (HotkeyAction Action, string Label)[] Labels =
    [
        (HotkeyAction.Open, "Take a screenshot and open it"), (HotkeyAction.Region, "Save a region"),
        (HotkeyAction.Active, "Save the active window"), (HotkeyAction.Full, "Save the full screen"),
    ];

    readonly App app;
    readonly Settings settings = Settings.Current;
    readonly Dictionary<HotkeyAction, Button> buttons = [];
    HotkeyAction? recording;

    public SettingsWindow() : this((App)Application.Current!) { } // for the XAML loader

    public SettingsWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        foreach (var (action, label) in Labels)
        {
            var button = new Button { Classes = { "key" } };
            button.Click += (_, _) => Record(action);
            buttons[action] = button;
            if (Keys.Children.Count > 0) Keys.Children.Add(new Rectangle());
            Keys.Children.Add(new DockPanel { Children = { button, new TextBlock { Text = label } } });
        }
        ShowKeys(app.HotkeyProblem ?? Help);

        FrameLabel.Text = Platform.Current.FrameLabel;
        AutomationProperties.SetName(FrameBox, Platform.Current.FrameLabel);
        PointerBox.IsChecked = settings.Pointer;
        FrameBox.IsChecked = settings.Frame;
        HideBox.IsChecked = settings.HideAfter;
        LoginBox.IsChecked = Platform.Current.StartAtLogin;
        FolderText.Text = Images.Folder;
        foreach (var box in new[] { PointerBox, FrameBox, HideBox }) box.IsCheckedChanged += OnSetting;
        LoginBox.IsCheckedChanged += OnLogin;

        AddHandler(KeyDownEvent, OnRecordKey, RoutingStrategies.Tunnel);
        // Windows reports Print only when it is released.
        AddHandler(KeyUpEvent, (s, e) => { if (e.Key == Key.PrintScreen) OnRecordKey(s, e); }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => StopRecording();
        Closed += (_, _) => StopRecording();
    }

    void ShowKeys(string message)
    {
        foreach (var (action, label) in Labels)
        {
            var name = settings.ShortcutName(action) ?? "Off";
            buttons[action].Content = action == recording ? "Press keys…" : name;
            buttons[action].Classes.Set("recording", action == recording);
            AutomationProperties.SetName(buttons[action], $"{label}: {name}");
        }
        Message.Text = message;
    }

    void Record(HotkeyAction action)
    {
        app.PauseHotkeys(); // or the current shortcuts would fire instead of reaching this window
        recording = action;
        ShowKeys("Esc cancels. Backspace turns the shortcut off.");
    }

    void StopRecording()
    {
        if (recording == null) return;
        recording = null;
        app.ApplyHotkeys();
        ShowKeys(app.HotkeyProblem ?? Help);
    }

    void OnRecordKey(object? sender, KeyEventArgs e)
    {
        if (recording is not { } action) return;
        e.Handled = true;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        if (e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Escape) { StopRecording(); return; }
            if (e.Key is Key.Back or Key.Delete) { Change(action, null); return; }
        }

        // macOS shortcuts are tied to key positions, not letters.
        var gesture = new KeyGesture(OperatingSystem.IsMacOS() ? e.PhysicalKey.ToQwertyKey() : e.Key, e.KeyModifiers);
        if (!Logic.CanBeGlobal(gesture))
        {
            ShowKeys(OperatingSystem.IsMacOS() ? "Add ⌃, ⌥ or ⌘, so the key still works in other apps." : "Add Ctrl, Alt or Win, so the key still works in other apps.");
            return;
        }
        foreach (var (other, label) in Labels)
            if (other != action && gesture.Equals(settings.Shortcut(other)))
            {
                ShowKeys($"{settings.ShortcutName(other)} is already used for \"{label}\". Press other keys.");
                return;
            }
        Change(action, gesture);
    }

    void Change(HotkeyAction action, KeyGesture? gesture)
    {
        bool had = settings.Shortcuts.TryGetValue(action, out var old);
        settings.Shortcuts[action] = gesture?.ToString() ?? "";
        string? refused = null;
        if (app.ApplyHotkeys().Contains(action))
        {
            refused = $"{settings.ShortcutName(action)} is taken by another app or by the system. Nothing was changed.";
            if (had) settings.Shortcuts[action] = old!; else settings.Shortcuts.Remove(action);
            app.ApplyHotkeys();
        }
        recording = null;
        settings.Save();
        ShowKeys(refused ?? app.HotkeyProblem ?? Help);
    }

    void OnReset(object? sender, RoutedEventArgs e)
    {
        recording = null;
        settings.Shortcuts.Clear();
        settings.Save();
        app.ApplyHotkeys();
        ShowKeys(app.HotkeyProblem ?? Help);
    }

    void OnSetting(object? sender, RoutedEventArgs e)
    {
        settings.Pointer = PointerBox.IsChecked == true;
        settings.Frame = FrameBox.IsChecked == true;
        settings.HideAfter = HideBox.IsChecked == true;
        settings.Save();
    }

    void OnLogin(object? sender, RoutedEventArgs e)
    {
        bool on = LoginBox.IsChecked == true;
        if (on == Platform.Current.StartAtLogin) return;
        LoginMessage.IsVisible = false;
        try { Platform.Current.StartAtLogin = on; }
        catch (Exception x)
        {
            LoginMessage.Text = x.Message;
            LoginMessage.IsVisible = true;
            LoginBox.IsChecked = !on;
        }
    }

    async void OnFolder(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Save screenshots to" });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        settings.Folder = path;
        settings.Save();
        FolderText.Text = path;
    }
}
