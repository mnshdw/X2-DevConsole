using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    public enum HotkeyAction
    {
        Console,
        Panel,
        Target,
    }

    // A key with exact modifiers, eg. Alt+H. Written as "Ctrl+Alt+Shift+H" in hotkeys.json.
    public readonly struct Hotkey : IEquatable<Hotkey>
    {
        public readonly KeyCode Key;
        public readonly bool Ctrl;
        public readonly bool Alt;
        public readonly bool Shift;

        public Hotkey(KeyCode key, bool ctrl = false, bool alt = false, bool shift = false)
        {
            Key = key;
            Ctrl = ctrl;
            Alt = alt;
            Shift = shift;
        }

        public bool HasModifier => Ctrl || Alt || Shift;

        // IMGUI event, used by the console and the panel to react to the shortcut.
        public bool Matches(Event ev) =>
            ev.type == EventType.KeyDown
            && ev.keyCode == Key
            && ev.control == Ctrl
            && ev.alt == Alt
            && ev.shift == Shift;

        // Legacy input, used by the game's key polling (see Hotkeys.ShouldMuteGame).
        public bool ModifiersHeld() =>
            Held(KeyCode.LeftControl, KeyCode.RightControl) == Ctrl
            && Held(KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.AltGr) == Alt
            && Held(KeyCode.LeftShift, KeyCode.RightShift) == Shift;

        private static bool Held(params KeyCode[] keys) => keys.Any(Input.GetKey);

        public override string ToString()
        {
            var parts = new List<string>();
            if (Ctrl)
                parts.Add("Ctrl");
            if (Alt)
                parts.Add("Alt");
            if (Shift)
                parts.Add("Shift");
            parts.Add(KeyName(Key));
            return string.Join("+", parts);
        }

        public static string KeyName(KeyCode key)
        {
            var name = key.ToString();
            if (name.StartsWith("Alpha") && name.Length == 6)
                return name.Substring(5);
            if (name.StartsWith("Keypad"))
                return "Num" + name.Substring(6);
            return name;
        }

        public static bool TryParse(string? text, out Hotkey hotkey)
        {
            hotkey = default;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            bool ctrl = false, alt = false, shift = false;
            KeyCode? key = null;
            foreach (var raw in text!.Split('+'))
            {
                var part = raw.Trim();
                if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
                    ctrl = true;
                else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    alt = true;
                else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    shift = true;
                else if (key == null && TryParseKey(part, out var parsed))
                    key = parsed;
                else
                    return false;
            }
            if (key == null)
                return false;
            hotkey = new Hotkey(key.Value, ctrl, alt, shift);
            return true;
        }

        private static bool TryParseKey(string part, out KeyCode key)
        {
            if (part.Length == 1 && char.IsDigit(part[0]))
                part = "Alpha" + part;
            else if (part.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && part.Length > 3)
                part = "Keypad" + part.Substring(3);
            return Enum.TryParse(part, ignoreCase: true, out key) && key != KeyCode.None;
        }

        public bool Equals(Hotkey other) =>
            Key == other.Key && Ctrl == other.Ctrl && Alt == other.Alt && Shift == other.Shift;

        public override bool Equals(object? obj) => obj is Hotkey other && Equals(other);

        public override int GetHashCode() => ((int)Key * 8) + (Ctrl ? 4 : 0) + (Alt ? 2 : 0) + (Shift ? 1 : 0);
    }

    // The mod's own shortcuts, editable in the panel's Shortcuts tab and stored in
    // <mod>/hotkeys.json, so they survive mod updates.
    //
    // The game reads its keys through Common.Input.InputSystem, which skips every key while
    // IsFocusedOnUIInputField() is true. Patches.KeyboardCapturePatch asks ShouldMuteGame(), so the
    // key of a mod shortcut (eg. the H of Alt+H) never reaches the game: with the debug UI on,
    // H opens the game's debug panel.
    //
    // The game's cheat mode (DebugCheatPanelFragment.HandleKeyboardInput) reads a set of plain
    // letters, with or without modifiers (T: max time units of the hovered unit, U: max health...).
    // Mod shortcuts may not use them, so those cheats keep working while the panel is open; the
    // default target key is Z, which the game reads nowhere.
    public static class Hotkeys
    {
        public const string FileName = "hotkeys.json";

        private static readonly Dictionary<HotkeyAction, Hotkey> Defaults = new()
        {
            [HotkeyAction.Console] = new Hotkey(KeyCode.G, alt: true),
            [HotkeyAction.Panel] = new Hotkey(KeyCode.H, alt: true),
            [HotkeyAction.Target] = new Hotkey(KeyCode.Z),
        };

        // Keys of the game's cheat mode and debug panel (see the class comment). The panel's
        // default Alt+H is the one exception: the game reads H without modifiers too, so Alt+H is
        // muted for the game while H alone still opens its debug panel.
        public static readonly KeyCode[] GameCheatKeys =
        {
            KeyCode.B,
            KeyCode.C,
            KeyCode.F,
            KeyCode.H,
            KeyCode.J,
            KeyCode.K,
            KeyCode.L,
            KeyCode.M,
            KeyCode.N,
            KeyCode.O,
            KeyCode.P,
            KeyCode.R,
            KeyCode.T,
            KeyCode.U,
            KeyCode.V,
            KeyCode.Y,
            KeyCode.Semicolon,
            KeyCode.LeftBracket,
            KeyCode.RightBracket,
            KeyCode.F10,
        };

        // Keys a shortcut may not use: they already mean something to the console or the panel.
        private static readonly HashSet<KeyCode> Reserved = new()
        {
            KeyCode.None,
            KeyCode.Escape,
            KeyCode.Return,
            KeyCode.KeypadEnter,
            KeyCode.Backspace,
            KeyCode.Delete,
            KeyCode.Tab,
            KeyCode.UpArrow,
            KeyCode.DownArrow,
            KeyCode.LeftArrow,
            KeyCode.RightArrow,
        };

        // Ctrl+these edit text in the console and the panel fields.
        private static readonly HashSet<KeyCode> TextEditing = new()
        {
            KeyCode.A,
            KeyCode.C,
            KeyCode.V,
            KeyCode.X,
            KeyCode.Y,
            KeyCode.Z,
        };

        private static Dictionary<HotkeyAction, Hotkey>? _current;
        private static readonly HashSet<KeyCode> Latched = new();

        // Set by the panel while an action is armed in the Combat tab: only then does the
        // target key belong to the mod.
        public static bool TargetArmed { get; set; }

        // Set by the panel while it waits for a new combination: every key goes to the panel.
        public static bool Listening { get; set; }

        private static Dictionary<HotkeyAction, Hotkey> Current => _current ??= Load();

        public static Hotkey Get(HotkeyAction action) => Current[action];

        public static Hotkey Default(HotkeyAction action) => Defaults[action];

        public static string Label(HotkeyAction action) => Get(action).ToString();

        public static bool Matches(HotkeyAction action, Event ev) => Get(action).Matches(ev);

        public static bool IsModifierKey(KeyCode key) =>
            key
                is KeyCode.LeftControl
                    or KeyCode.RightControl
                    or KeyCode.LeftAlt
                    or KeyCode.RightAlt
                    or KeyCode.AltGr
                    or KeyCode.LeftShift
                    or KeyCode.RightShift
                    or KeyCode.LeftCommand
                    or KeyCode.RightCommand
                    or KeyCode.LeftWindows
                    or KeyCode.RightWindows;

        // Returns null when the shortcut was saved, otherwise the reason (English, for Loc.T)
        // and its argument.
        public static (string Reason, string Arg)? Set(HotkeyAction action, Hotkey hotkey)
        {
            if (Reserved.Contains(hotkey.Key) || IsModifierKey(hotkey.Key) || hotkey.Key >= KeyCode.Mouse0)
                return ("{0} is reserved, pick another key", hotkey.ToString());
            if (UsesGameCheatKey(action, hotkey))
                return ("{0} is a key of the game's cheat mode, pick another key", hotkey.ToString());
            if (action != HotkeyAction.Target && !hotkey.Ctrl && !hotkey.Alt)
                return ("This shortcut needs Alt or Ctrl, so typing in a text field does not trigger it", "");
            if (hotkey.Ctrl && !hotkey.Alt && TextEditing.Contains(hotkey.Key))
                return ("{0} is used to edit text, pick another key", hotkey.ToString());
            foreach (var pair in Current)
            {
                if (pair.Key != action && pair.Value.Equals(hotkey))
                    return ("{0} is already used by another shortcut", hotkey.ToString());
            }
            Current[action] = hotkey;
            Save();
            return null;
        }

        private static bool UsesGameCheatKey(HotkeyAction action, Hotkey hotkey) =>
            Array.IndexOf(GameCheatKeys, hotkey.Key) >= 0 && !hotkey.Equals(Defaults[action]);

        public static void Reset(HotkeyAction action)
        {
            Current[action] = Defaults[action];
            // Another shortcut may hold the default now: give it its own default back.
            foreach (var other in Current.Keys.ToList())
            {
                if (other != action && Current[other].Equals(Defaults[action]))
                    Current[other] = Defaults[other];
            }
            Save();
        }

        public static void ResetAll()
        {
            _current = new Dictionary<HotkeyAction, Hotkey>(Defaults);
            Save();
        }

        // Called by Patches.KeyboardCapturePatch for every frame of the game's key polling.
        // A shortcut's key stays muted until it is released, so the game sees neither its press,
        // its repeat nor its release.
        public static bool ShouldMuteGame()
        {
            if (Listening)
                return true;
            foreach (var pair in Current)
            {
                if (pair.Key == HotkeyAction.Target && !TargetArmed)
                    continue;
                var hotkey = pair.Value;
                if (Input.GetKeyDown(hotkey.Key) && hotkey.ModifiersHeld())
                    Latched.Add(hotkey.Key);
            }
            if (Latched.Count > 0)
                Latched.RemoveWhere(key => !Input.GetKey(key) && !Input.GetKeyUp(key));
            return Latched.Count > 0;
        }

        private static Dictionary<HotkeyAction, Hotkey> Load()
        {
            var result = new Dictionary<HotkeyAction, Hotkey>(Defaults);
            var path = FilePath();
            if (path == null || !File.Exists(path))
                return result;
            try
            {
                var saved = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
                foreach (var pair in saved ?? new Dictionary<string, string>())
                {
                    if (Enum.TryParse<HotkeyAction>(pair.Key, ignoreCase: true, out var action)
                        && Hotkey.TryParse(pair.Value, out var hotkey)
                        && !UsesGameCheatKey(action, hotkey))
                        result[action] = hotkey;
                    else
                        Log.Error($"{LogPrefix} {FileName}: ignored '{pair.Key}': '{pair.Value}'");
                }
                // Two actions on the same keys: the later ones go back to their defaults.
                var seen = new HashSet<Hotkey>();
                foreach (var action in result.Keys.ToList())
                {
                    if (!seen.Add(result[action]))
                        result[action] = Defaults[action];
                }
                Log.Info(
                    $"{LogPrefix} hotkeys: "
                        + string.Join(", ", result.Select(p => $"{p.Key}={p.Value}"))
                );
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix} invalid {FileName}, using the defaults: {ex.Message}");
            }
            return result;
        }

        private static void Save()
        {
            var path = FilePath();
            if (path == null)
                return;
            try
            {
                var data = Current.ToDictionary(p => p.Key.ToString(), p => p.Value.ToString());
                File.WriteAllText(path, JsonConvert.SerializeObject(data, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix} could not write {FileName}: {ex.Message}");
            }
        }

        private static string? FilePath()
        {
            var root = ModPaths.Root();
            return root == null ? null : Path.Combine(root, FileName);
        }
    }

    internal static class ModPaths
    {
        // Mods/dev_console, two levels above assembly/common/DevConsole.dll.
        public static string? Root()
        {
            try
            {
                var location = typeof(ModPaths).Assembly.Location;
                if (string.IsNullOrEmpty(location))
                    return null;
                return Directory.GetParent(Path.GetDirectoryName(location)!)?.Parent?.FullName;
            }
            catch
            {
                return null;
            }
        }
    }
}
