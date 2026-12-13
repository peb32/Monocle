using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Monocle;

public partial class MainWindow : Window
{
    static readonly (string Name, Color Value)[] Palette =
    [
        ("Red", Colors.Red), ("Orange", Colors.Orange), ("Yellow", Colors.Yellow), ("Green", Colors.LimeGreen),
        ("Blue", Colors.DodgerBlue), ("Purple", Colors.Purple), ("White", Colors.White), ("Black", Colors.Black),
    ];
    static readonly double[] Widths = [2, 4, 8, 16];

    readonly App app;
    readonly List<(Button, string, HotkeyAction?)> modeTips = [];
    string? savedPath;
    Mode lastMode = Mode.Full;

    public bool HasUnsavedAnnotations => IsVisible && Canvas.Unsaved;

    public MainWindow() : this((App)Application.Current!) { } // for the XAML loader

    public MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        foreach (var (mode, label, tip, hotkey) in new (Mode, string, string, HotkeyAction?)[]
        {
            (Mode.Region, "Region", "Select a region", HotkeyAction.Region), (Mode.Active, "Window", "The active window", HotkeyAction.Active),
            (Mode.UnderCursor, "Under cursor", "The window under the cursor", null), (Mode.Monitor, "Monitor", "The monitor with the cursor", null),
            (Mode.Full, "Full screen", "All monitors", HotkeyAction.Full),
        })
        {
            var button = new Button { Content = label, Classes = { "flat" } };
            button.Click += (_, _) => Take(mode);
            Modes.Children.Add(button);
            modeTips.Add((button, tip, hotkey));
        }

        Tools.ItemsSource = Enum.GetValues<Tool>().Where(t => t != Tool.None).Select(t =>
            Choice(t.ToString(), new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = (Geometry)app.FindResource(t == Tool.Line ? "LineTool" : t.ToString())! }, t)).ToList();
        Swatches.ItemsSource = Palette.Select(c =>
            Choice(c.Name, new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(c.Value), Stroke = (IBrush)app.FindResource("Dash")! })).ToList();
        WidthPicker.ItemsSource = Widths.Select(w =>
        {
            var dot = new Ellipse { Width = 3 + w, Height = 3 + w };
            dot[!Shape.FillProperty] = dot[!TextElement.ForegroundProperty];
            return Choice($"{w} px", dot);
        }).ToList();
        Tools.SelectedIndex = (int)Tool.Arrow - 1; // a stray click with it draws nothing
        Swatches.SelectedIndex = 0;
        WidthPicker.SelectedIndex = 1;

        int[] delays = [.. new[] { 0, 3, 5, 10, 30, Settings.Current.DelaySeconds }.Distinct().Order()];
        DelayBox.ItemsSource = delays.Select(d => new ComboBoxItem { Content = d == 0 ? "No delay" : $"{d} s delay", Tag = d }).ToList();
        DelayBox.SelectedIndex = Array.IndexOf(delays, Settings.Current.DelaySeconds);

        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            var shift = command | KeyModifiers.Shift;
            if (e.KeyModifiers == command && e.Key == Key.S) OnSave(null, e);
            else if (e.KeyModifiers == shift && e.Key == Key.S) OnSaveAs(null, e);
            else if (e.KeyModifiers == command && e.Key == Key.C) OnCopy(null, e);
            else if (e.KeyModifiers == command && e.Key == Key.Z) Canvas.Undo();
            else if (e.KeyModifiers == shift && e.Key == Key.Z) Canvas.Redo();
            else if (e.KeyModifiers == command && e.Key == Key.N) Take(lastMode);
            else return;
            e.Handled = true;
        });
        bool mac = OperatingSystem.IsMacOS();
        foreach (var (button, key) in new[] { (SaveButton, "S"), (CopyButton, "C"), (UndoButton, "Z"), (RedoButton, mac ? "⇧Z" : "Shift+Z") })
            ToolTip.SetTip(button, (mac ? "⌘" : "Ctrl+") + key);
        Canvas.Changed += EnableButtons;
        ShowShortcuts();
        EnableButtons();
    }

    static ListBoxItem Choice(string name, object content, object? tag = null)
    {
        var item = new ListBoxItem { Content = content, Tag = tag };
        ToolTip.SetTip(item, name);
        Avalonia.Automation.AutomationProperties.SetName(item, name);
        return item;
    }

    /// <summary>Puts the current shortcuts in the tooltips and the empty page.</summary>
    public void ShowShortcuts()
    {
        foreach (var (button, tip, hotkey) in modeTips)
            ToolTip.SetTip(button, hotkey is { } h && Settings.Current.ShortcutName(h) is { } key ? $"{tip}. To save it from any app: {key}" : tip);
        Hint.Text = Settings.Current.ShortcutName(HotkeyAction.Open) is { } open ? $"Pick a mode above, or press {open} in any app." : "Pick a mode above.";
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        e.Cancel = true; // stay in the tray so the shortcuts keep working
        Hide();
    }

    void Take(Mode mode)
    {
        lastMode = mode;
        var s = Settings.Current;
        _ = app.Capture(new Shot(mode, s.Pointer, s.Frame, TimeSpan.FromSeconds(s.DelaySeconds)), true);
    }

    public void SetImage(Bitmap image)
    {
        Canvas.Image = image;
        SetStatus($"{image.PixelSize.Width} × {image.PixelSize.Height}, not saved yet");
        EnableButtons();
    }

    void EnableButtons()
    {
        bool any = Canvas.Image != null;
        SaveButton.IsEnabled = SaveAsButton.IsEnabled = CopyButton.IsEnabled = Tools.IsEnabled = Swatches.IsEnabled = WidthPicker.IsEnabled = any;
        Empty.IsVisible = !any;
        UndoButton.IsEnabled = Canvas.CanUndo;
        RedoButton.IsEnabled = Canvas.CanRedo;
    }

    public void SetStatus(string text, string? path = null)
    {
        Status.Text = text;
        ToolTip.SetTip(Status, path ?? text); // long messages are cut off
        savedPath = path;
        FolderButton.IsVisible = path != null;
    }

    public void ShowCountdown(int seconds)
    {
        Title = seconds > 0 ? $"{seconds} s - Monocle" : "Monocle";
        CancelButton.Content = $"Cancel ({seconds} s)";
        CancelButton.IsVisible = seconds > 0;
        Modes.IsVisible = seconds == 0;
    }

    async Task Finish(Func<Bitmap, Task<bool>> action)
    {
        if (Canvas.Flatten() is not { } image) return;
        try
        {
            if (!await action(image)) return;
            Canvas.Unsaved = false;
            if (Settings.Current.HideAfter) Hide();
        }
        catch (Exception e) { SetStatus("Failed: " + e.Message); }
    }

    async void OnSave(object? sender, RoutedEventArgs e) => await Finish(image =>
    {
        var path = Images.SaveDefault(image);
        SetStatus("Saved " + System.IO.Path.GetFileName(path), path);
        return Task.FromResult(true);
    });

    async void OnSaveAs(object? sender, RoutedEventArgs e) => await Finish(async image =>
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = System.IO.Path.GetFileName(Logic.DefaultPath(Images.Folder, DateTime.Now, File.Exists)),
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            FileTypeChoices = [FilePickerFileTypes.ImagePng, FilePickerFileTypes.ImageJpg],
        });
        if (file?.TryGetLocalPath() is not { } path) return false;
        Images.Save(image, path, true);
        SetStatus("Saved " + System.IO.Path.GetFileName(path), path);
        return true;
    });

    async void OnCopy(object? sender, RoutedEventArgs e) => await Finish(async image =>
    {
        await Images.Copy(image, this);
        SetStatus("Copied to clipboard");
        return true;
    });

    void OnTool(object? sender, SelectionChangedEventArgs e) => Canvas.Tool = (Tools.SelectedItem as ListBoxItem)?.Tag as Tool? ?? Tool.None;

    void OnStyle(object? sender, SelectionChangedEventArgs e)
    {
        if (Swatches.SelectedIndex >= 0) Canvas.Color = Palette[Swatches.SelectedIndex].Value;
        if (WidthPicker.SelectedIndex >= 0) Canvas.Thickness = Widths[WidthPicker.SelectedIndex];
    }

    void OnDelay(object? sender, SelectionChangedEventArgs e)
    {
        if (DelayBox.SelectedItem is not ComboBoxItem { Tag: int seconds } || seconds == Settings.Current.DelaySeconds) return;
        Settings.Current.DelaySeconds = seconds;
        Settings.Current.Save();
    }

    void OnSettings(object? sender, RoutedEventArgs e) => app.ShowSettings();
    void OnUndo(object? sender, RoutedEventArgs e) => Canvas.Undo();
    void OnRedo(object? sender, RoutedEventArgs e) => Canvas.Redo();
    void OnCancel(object? sender, RoutedEventArgs e) => app.CancelCountdown();
    void OnFolder(object? sender, RoutedEventArgs e) { if (savedPath != null) Platform.Current.ShowInFolder(savedPath); }
}
