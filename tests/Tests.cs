using Avalonia;
using Avalonia.Input;
using Monocle;

int failed = 0;
void Check(bool ok, string name) { if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }
bool Rejects(params string[] args) { try { Options.Parse(args); return false; } catch (FormatException) { return true; } }

var o = Options.Parse(["-b", "-r", "-p", "-d", "1500", "-o", "x.png"]);
Check(o is { Background: true, Mode: Mode.Region, Pointer: true } && o.Delay == TimeSpan.FromSeconds(1.5) && Path.IsPathRooted(o.Output), "parse");
Check(Options.Parse([]).Mode == null, "no arguments");
Check(Rejects("-d") && Rejects("-d", "-5") && Rejects("-d", "x") && Rejects("--nope") && Rejects("-o", "x.png") && Rejects("-u") && Rejects("-a"), "bad arguments");

var now = new DateTime(2026, 1, 2, 3, 4, 5);
string At(string name) => Path.Combine("d", name);
Check(Logic.DefaultPath("d", now, _ => false) == At("Screenshot_20260102_030405.png"), "file name");
var taken = new HashSet<string> { At("Screenshot_20260102_030405.png"), At("Screenshot_20260102_030405-1.png") };
Check(Logic.DefaultPath("d", now, taken.Contains) == At("Screenshot_20260102_030405-2.png"), "file name taken");

var sel = new Rect(100, 100, 200, 100);
var screen = new Size(1000, 800);
Check(Logic.HitTest(sel, new(100, 100), 8) == (Grip.Left | Grip.Top), "hit corner");
Check(Logic.HitTest(sel, new(200, 150), 8) == Grip.Move, "hit inside");
Check(Logic.HitTest(sel, new(500, 500), 8) == Grip.None && Logic.HitTest(default, new(0, 0), 8) == Grip.None, "hit outside");
Check(Logic.Drag(sel, Grip.Move, new(5000, -5000), screen) == new Rect(800, 0, 200, 100), "move stops at the edge");
Check(Logic.Drag(sel, Grip.Right, new(-250, 99), screen) == new Rect(50, 100, 50, 100), "edge dragged past its opposite");
Check(Logic.Drag(sel, Grip.Right | Grip.Bottom, new(9999, 9999), screen) == new Rect(100, 100, 900, 700), "resize stops at the edge");

var ctrlShiftS = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift);
Check(Logic.Name(ctrlShiftS, false) == "Ctrl+Shift+S" && Logic.Name(ctrlShiftS, true) == "⌃⇧S", "shortcut name");
Check(Logic.Name(new(Key.PrintScreen, KeyModifiers.Meta | KeyModifiers.Shift), false) == "Win+Shift+Print" && Logic.Name(new(Key.D4), false) == "4", "key names");
Check(Logic.CanBeGlobal(ctrlShiftS) && Logic.CanBeGlobal(new(Key.PrintScreen)) && Logic.CanBeGlobal(new(Key.F5)), "global shortcuts");
Check(!Logic.CanBeGlobal(new(Key.A)) && !Logic.CanBeGlobal(new(Key.A, KeyModifiers.Shift)), "typing keys are not global");
// Values from Carbon's Events.h
Check((Logic.MacKeyCode(Key.A), Logic.MacKeyCode(Key.S), Logic.MacKeyCode(Key.D4), Logic.MacKeyCode(Key.D0), Logic.MacKeyCode(Key.M)) == (0u, 1u, 21u, 29u, 46u), "macOS key codes");
Check((Logic.MacKeyCode(Key.OemTilde), Logic.MacKeyCode(Key.F1), Logic.MacKeyCode(Key.F20)) == (50u, 122u, 90u) && Logic.MacKeyCode(Key.PrintScreen) == null && Logic.MacKeyCode(Key.None) == null, "macOS special keys");

var custom = new Settings { Shortcuts = { ["Full"] = "Ctrl+Alt+F9", ["Region"] = "", ["Monitor"] = "nonsense+", ["Open"] = "Ctrl+Alt+F8", ["UnderCursor"] = "Ctrl+Alt+F7" } };
Check(custom.Shortcut(Mode.Full) is { Key: Key.F9 } && custom.Shortcut(Mode.Region) == null, "custom and disabled shortcuts");
var defaults = Enum.GetValues<Mode>().Select(m => new Settings().ShortcutName(m)).OfType<string>().ToList();
Check(defaults.Count == 3 && defaults.Distinct().Count() == 3, "default shortcuts differ");
Check(ctrlShiftS.Equals(new Settings().Shortcut(Mode.Region)) && custom.Shortcut(Mode.Monitor) is { Key: Key.D1 } && new Settings().Shortcut(Mode.Full) is { Key: Key.D2 }, "default and unreadable shortcuts");
Check(Logic.MacKeyCode(Key.Left) == 123u && Logic.MacKeyCode(Key.NumPad9) == 92u && Logic.MacKeyCode(Key.F24) == null, "macOS arrow, number pad and missing keys");

string Release(string tag, string url) => $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/o/r/releases/tag/x","assets":[{"name":"Monocle-9-macos-x64.dmg","browser_download_url":"https://github.com/no"},{"name":"Monocle-9-windows-x64-setup.exe","browser_download_url":"{{url}}"}]}""";
const string Setup = "windows-x64-setup.exe", Good = "https://github.com/o/r/setup.exe";
var running = new Version(0, 2, 0, 0);
Check(Logic.NewerRelease(Release("v0.10.0", Good), running, Setup) is { Url: Good }, "newer release");
Check(Logic.NewerRelease(Release("v0.2.0", Good), running, Setup) == null && Logic.NewerRelease(Release("v0.1.9", Good), running, Setup) == null, "same or older release");
Check(Logic.NewerRelease(Release("nightly", Good), running, Setup) == null && Logic.NewerRelease(Release("v1.0.0", "file:///c:/x.exe"), running, Setup) == null, "odd tag or address");
Check(Logic.NewerRelease(Release("v1.0.0", Good), running, "missing.dmg")?.Url.Contains("/tag/") == true, "no download for this system opens the release page");

PixelRect[] apps = [new(2100, 100, 400, 300), new(1900, 0, 1000, 900)];
var second = new PixelRect(2000, 0, 2000, 1600); // a monitor at 200%
Check(Logic.WindowAt(apps, second, screen, new(100, 100)) == new Rect(50, 50, 200, 150), "front window wins");
Check(Logic.WindowAt(apps, second, screen, new(300, 300)) == new Rect(0, 0, 450, 450), "window cut at the edge of the monitor");
Check(Logic.WindowAt(apps, second, screen, new(900, 700)) == default, "no window there");

var bar = new Size(500, 90);
Check(Logic.PlaceBar(new(600, 100, 300, 200), bar, screen) == new Point(400, 310), "toolbar below");
Check(Logic.PlaceBar(new(600, 500, 300, 250), bar, screen) == new Point(400, 370), "toolbar above");
Check(Logic.PlaceBar(new(0, 0, 1000, 800), bar, screen) == new Point(490, 700), "toolbar inside a full screen selection");
Check(Logic.PlaceBar(new(5, 100, 50, 50), bar, screen).X == 10, "toolbar stays on screen");

Console.WriteLine(failed == 0 ? "All tests passed" : $"{failed} failed");
return failed;
