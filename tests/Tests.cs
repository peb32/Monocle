using Avalonia;
using Avalonia.Input;
using Monocle;

int failed = 0;
void Check(bool ok, string name) { if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }
bool Rejects(params string[] args) { try { Options.Parse(args); return false; } catch (FormatException) { return true; } }

var o = Options.Parse(["-b", "-r", "-p", "-d", "1500", "-o", "x.png"]);
Check(o is { Background: true, Mode: Mode.Region, Pointer: true } && o.Delay == TimeSpan.FromSeconds(1.5) && Path.IsPathRooted(o.Output), "parse");
Check(Options.Parse([]).Mode == null, "no arguments");
Check(Rejects("-d") && Rejects("-d", "-5") && Rejects("-d", "x") && Rejects("--nope") && Rejects("-o", "x.png"), "bad arguments");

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

var custom = new Settings { Shortcuts = { [HotkeyAction.Full] = "Ctrl+Alt+F9", [HotkeyAction.Region] = "", [HotkeyAction.Active] = "nonsense+" } };
Check(custom.Shortcut(HotkeyAction.Full) is { Key: Key.F9 } && custom.Shortcut(HotkeyAction.Region) == null, "custom and disabled shortcuts");
var defaults = Enum.GetValues<HotkeyAction>().Select(a => new Settings().ShortcutName(a)).ToList();
Check(defaults.Distinct().Count() == 4 && !defaults.Contains(null), "every action has its own default shortcut");
Check(ctrlShiftS.Equals(custom.Shortcut(HotkeyAction.Open)) && custom.Shortcut(HotkeyAction.Active) != null, "default and unreadable shortcuts");

Console.WriteLine(failed == 0 ? "All tests passed" : $"{failed} failed");
return failed;
