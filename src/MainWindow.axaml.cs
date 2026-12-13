using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Monocle;

public partial class MainWindow : Window
{
    readonly App app;
    readonly List<(TextBlock, Mode)> modeKeys = [];
    string? file; // the saved screenshot, which edits are written to
    string? shownPath; // what the folder button shows
    Update? update;
    Mode lastMode = Mode.Full;

    public MainWindow() : this((App)Application.Current!) { } // for the XAML loader

    public MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        foreach (var (mode, label, tip) in new[]
        {
            (Mode.Region, "Region", "Select an area"), (Mode.Monitor, "Monitor", "The monitor with the cursor"), (Mode.Full, "Full screen", "All monitors"),
        })
        {
            var keys = new TextBlock { FontSize = 12, Opacity = 0.65 };
            DockPanel.SetDock(keys, Dock.Right);
            var button = new Button { Classes = { "row" }, Content = new DockPanel { Children = { keys, new TextBlock { Text = label } } } };
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => Take(mode);
            Modes.Children.Add(button);
            modeKeys.Add((keys, mode));
        }

        Tools.Attach(Canvas);
        StylePicker.Attach(Canvas);

        int[] delays = [.. new[] { 0, 3, 5, 10, 30, Settings.Current.DelaySeconds }.Distinct().Order()];
        DelayBox.ItemsSource = delays.Select(d => new ComboBoxItem { Content = d == 0 ? "No delay" : $"{d} s delay", Tag = d }).ToList();
        DelayBox.SelectedIndex = Array.IndexOf(delays, Settings.Current.DelaySeconds);

        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            var shift = command | KeyModifiers.Shift;
            if (e.KeyModifiers == command && e.Key == Key.S) SaveEdits();
            else if (e.KeyModifiers == shift && e.Key == Key.S) OnSaveAs(null, e);
            else if (e.KeyModifiers == command && e.Key == Key.C) OnCopy(null, e);
            else if (e.KeyModifiers == command && e.Key == Key.Z) Canvas.Undo();
            else if (e.KeyModifiers == shift && e.Key == Key.Z) Canvas.Redo();
            else if (e.KeyModifiers == command && e.Key == Key.N) Take(lastMode);
            else return;
            e.Handled = true;
        });
        ToolTip.SetTip(CopyButton, OperatingSystem.IsMacOS() ? "⌘C" : "Ctrl+C");
        Canvas.Changed += () =>
        {
            EnableButtons();
            if (Canvas.Unsaved) SetStatus("Edited. Saves by itself when you leave this window.", shownPath);
        };
        Deactivated += (_, _) => SaveEdits();
        ShowShortcuts();
        EnableButtons();
    }

    /// <summary>Puts the current shortcuts beside the modes and in the empty page.</summary>
    public void ShowShortcuts()
    {
        foreach (var (keys, mode) in modeKeys) keys.Text = Settings.Current.ShortcutName(mode);
        Hint.Text = Settings.Current.ShortcutName(Mode.Region) is { } region ? $"Pick a mode on the right, or press {region} in any app." : "Pick a mode on the right.";
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        bool saved = SaveEdits();
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        e.Cancel = true; // stay in the tray so the shortcuts keep working
        Hide();
        if (!saved) return; // the only copy of the drawings
        Canvas.Image = null; // opening Monocle later must not show an old screenshot to whoever is watching
        file = null;
        SetStatus("");
    }

    void Take(Mode mode)
    {
        lastMode = mode;
        var s = Settings.Current;
        _ = app.Capture(new Shot(mode, s.Pointer, TimeSpan.FromSeconds(s.DelaySeconds)), true);
    }

    /// <summary>Shows a new screenshot. Path is where it was saved, or null when that failed.</summary>
    public void SetImage(Bitmap image, string? path, string? problem)
    {
        Canvas.Image = image;
        Tools.Recall();
        StylePicker.Recall();
        Canvas.Unsaved = path == null;
        file = path;
        SetStatus(problem ?? "Saved " + System.IO.Path.GetFileName(path), path);
    }

    /// <summary>Writes the drawings into the saved screenshot. False when they could not be saved.</summary>
    public bool SaveEdits()
    {
        if (!Canvas.Unsaved || Canvas.Flatten() is not { } image) return true;
        try
        {
            if (file == null) file = Images.SaveDefault(image);
            else Images.Save(image, file, true);
            Canvas.Unsaved = false;
            SetStatus("Saved " + System.IO.Path.GetFileName(file), file);
            return true;
        }
        catch (Exception e)
        {
            SetStatus($"Not saved. {e.Message} Use Save as to keep it somewhere else.");
            return false;
        }
    }

    public void ShowUpdate(Update found)
    {
        update = found;
        UpdateButton.Content = $"Get {found.Version}";
        UpdateButton.IsVisible = true;
        ToolTip.SetTip(UpdateButton, $"Monocle {found.Version} is available. Downloads it in your browser.");
    }

    void EnableButtons()
    {
        bool any = Canvas.Image != null;
        SaveAsButton.IsEnabled = CopyButton.IsEnabled = Tools.IsEnabled = any;
        Empty.IsVisible = !any;
    }

    public void SetStatus(string text, string? path = null)
    {
        Status.Text = text;
        ToolTip.SetTip(Status, path ?? text); // long messages are cut off
        shownPath = path;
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
        SaveEdits();
        if (Canvas.Flatten() is not { } image) return;
        try { if (await action(image) && Settings.Current.HideAfter) Close(); }
        catch (Exception e) { SetStatus("Failed: " + e.Message, shownPath); }
    }

    async void OnSaveAs(object? sender, RoutedEventArgs e) => await Finish(async image =>
    {
        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = System.IO.Path.GetFileName(file ?? Logic.DefaultPath(Images.Folder, DateTime.Now, File.Exists)),
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            FileTypeChoices = [FilePickerFileTypes.ImagePng, FilePickerFileTypes.ImageJpg],
        });
        if (picked?.TryGetLocalPath() is not { } path) return false;
        Images.Save(image, path, true);
        Canvas.Unsaved = false; // kept there, even if the screenshots folder failed
        SetStatus("Saved " + System.IO.Path.GetFileName(path), path);
        return true;
    });

    async void OnCopy(object? sender, RoutedEventArgs e) => await Finish(async image =>
    {
        await Images.Copy(image, this);
        SetStatus("Copied to clipboard", shownPath);
        return true;
    });

    void OnDelay(object? sender, SelectionChangedEventArgs e)
    {
        if (DelayBox.SelectedItem is not ComboBoxItem { Tag: int seconds } || seconds == Settings.Current.DelaySeconds) return;
        Settings.Current.DelaySeconds = seconds;
        Settings.Current.Save();
    }

    void OnSettings(object? sender, RoutedEventArgs e) => app.ShowSettings();
    void OnUpdate(object? sender, RoutedEventArgs e) => app.Download(update!);
    void OnCancel(object? sender, RoutedEventArgs e) => app.CancelCountdown();
    void OnFolder(object? sender, RoutedEventArgs e) { if (shownPath != null) Platform.Current.ShowInFolder(shownPath); }
}
