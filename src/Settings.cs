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
    /// <summary>Ask GitHub for a newer version at startup. Off until the user agrees in the welcome window.</summary>
    public bool CheckUpdates { get; set; }
    public Tool Tool { get; set; } = Tool.Arrow;
    /// <summary>Positions in the color and width pickers.</summary>
    public int Color { get; set; }
    public int LineWidth { get; set; } = 1;
    /// <summary>Null means Pictures/Monocle.</summary>
    public string? Folder { get; set; }
    /// <summary>Changed shortcuts only, by mode name. Empty text means turned off.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];

    public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Monocle", "settings.json");
    public static Settings Current { get; } = Load();

    static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
            s.DelaySeconds = Math.Clamp(s.DelaySeconds, 0, 60);
            s.Shortcuts ??= [];
            if (!Enum.IsDefined(s.Tool)) s.Tool = Tool.Arrow;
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
    static KeyGesture? Default(Mode mode)
    {
        Key key = mode switch { Mode.Region => Key.S, Mode.Monitor => Key.D1, Mode.Active => Key.D2, Mode.Full => Key.D3, _ => Key.None };
        return key == Key.None ? null : new(key, KeyModifiers.Control | KeyModifiers.Shift);
    }

    public KeyGesture? Shortcut(Mode mode)
    {
        if (!Shortcuts.TryGetValue(mode.ToString(), out var text)) return Default(mode);
        if (string.IsNullOrEmpty(text)) return null;
        try { return KeyGesture.Parse(text); }
        catch (ArgumentException) { return Default(mode); } // edited by hand
    }

    /// <summary>The shortcut as shown to the user, or null when it is turned off.</summary>
    public string? ShortcutName(Mode mode) => Shortcut(mode) is { } g ? Logic.Name(g, OperatingSystem.IsMacOS()) : null;
}
