using System.Text.Json;
using Avalonia.Input;

namespace Monocle;

public class Settings
{
    public bool Pointer { get; set; }
    public bool Frame { get; set; } = true;
    public bool HideAfter { get; set; }
    public int DelaySeconds { get; set; }
    /// <summary>The install whose welcome window was closed. A reinstall shows it again.</summary>
    public string? WelcomedInstall { get; set; }
    /// <summary>Null means Pictures/Monocle.</summary>
    public string? Folder { get; set; }
    /// <summary>Changed shortcuts only. Empty text means turned off.</summary>
    public Dictionary<HotkeyAction, string> Shortcuts { get; set; } = [];

    public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Monocle", "settings.json");
    public static Settings Current { get; } = Load();

    static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
            s.DelaySeconds = Math.Clamp(s.DelaySeconds, 0, 60);
            s.Shortcuts ??= [];
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // preferences only, defaults come back
    }

    // The same on every system. Letters other than S would take common browser and editor shortcuts.
    static KeyGesture Default(HotkeyAction action) => new(action switch
    {
        HotkeyAction.Region => Key.D1,
        HotkeyAction.Active => Key.D2,
        HotkeyAction.Full => Key.D3,
        _ => Key.S,
    }, KeyModifiers.Control | KeyModifiers.Shift);

    public KeyGesture? Shortcut(HotkeyAction action)
    {
        if (!Shortcuts.TryGetValue(action, out var text)) return Default(action);
        if (string.IsNullOrEmpty(text)) return null;
        try { return KeyGesture.Parse(text); }
        catch (ArgumentException) { return Default(action); } // edited by hand
    }

    /// <summary>The shortcut as shown to the user, or null when it is turned off.</summary>
    public string? ShortcutName(HotkeyAction action) => Shortcut(action) is { } g ? Logic.Name(g, OperatingSystem.IsMacOS()) : null;
}
