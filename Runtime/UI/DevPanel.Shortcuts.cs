using UnityEngine;
using Event = UnityEngine.Event;

namespace DevConsole.Runtime.UI
{
    // Shortcuts tab: the mod's own shortcuts (console, panel, combat target key).
    //
    // "Change" makes the panel wait for the next key press; that press becomes the shortcut,
    // with the modifiers held at that moment. While waiting, every key goes to the panel and
    // the game sees none (Hotkeys.Listening). Esc cancels. Closing the panel or switching tab
    // also cancels (StopListening).
    public partial class DevPanel
    {
        private static readonly (HotkeyAction Action, string Label)[] ShortcutRows =
        {
            (HotkeyAction.Console, "Open or close the console"),
            (HotkeyAction.Panel, "Open or close this panel"),
            (HotkeyAction.Target, "Apply the armed combat action"),
        };

        private HotkeyAction? _listeningFor;
        private string _shortcutMessage = "";

        private void StartListening(HotkeyAction action)
        {
            _listeningFor = action;
            Hotkeys.Listening = true;
            _shortcutMessage = "";
            GUIUtility.keyboardControl = 0;
        }

        private void StopListening()
        {
            _listeningFor = null;
            Hotkeys.Listening = false;
        }

        // Called from OnGUI before anything else while waiting for a combination.
        private void HandleListening(Event ev)
        {
            if (_listeningFor == null || ev.type != EventType.KeyDown)
                return;
            ev.Use();
            // Alt, Ctrl and Shift alone are only the start of a combination; KeyCode.None is the
            // character event that follows a key press.
            if (ev.keyCode == KeyCode.None || Hotkeys.IsModifierKey(ev.keyCode))
                return;
            var action = _listeningFor.Value;
            StopListening();
            if (ev.keyCode == KeyCode.Escape)
            {
                _shortcutMessage = Loc.T("Change cancelled.");
                return;
            }
            var hotkey = new Hotkey(ev.keyCode, ev.control, ev.alt, ev.shift);
            var error = Hotkeys.Set(action, hotkey);
            if (error != null)
            {
                _shortcutMessage = "<color=#ff7b7b>" + Loc.T(error.Value.Reason, error.Value.Arg) + "</color>";
                return;
            }
            _shortcutMessage = Loc.T("{0}: {1}", Loc.T(RowLabel(action)), hotkey.ToString());
            Print(Loc.T("Shortcut changed: {0} = {1}", Loc.T(RowLabel(action)), hotkey.ToString()));
        }

        private static string CheatKeyList()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var key in Hotkeys.GameCheatKeys)
            {
                names.Add(
                    key switch
                    {
                        KeyCode.Semicolon => ";",
                        KeyCode.LeftBracket => "[",
                        KeyCode.RightBracket => "]",
                        _ => Hotkey.KeyName(key),
                    }
                );
            }
            return string.Join(" ", names);
        }

        private static string RowLabel(HotkeyAction action)
        {
            foreach (var row in ShortcutRows)
            {
                if (row.Action == action)
                    return row.Label;
            }
            return action.ToString();
        }

        private void DrawShortcutsTab()
        {
            var s = _s!;
            GUILayout.Label(Loc.T("Dev Console shortcuts"), s.Section);
            foreach (var (action, label) in ShortcutRows)
            {
                var listening = _listeningFor == action;
                GUILayout.BeginHorizontal(s.Row);
                GUILayout.Label(Loc.T(label), s.Label, GUILayout.Width(300));
                GUILayout.Label($"<b>{Hotkeys.Label(action)}</b>", s.Label, GUILayout.Width(150));
                if (listening)
                {
                    if (GUILayout.Button(Loc.T("Press the new combination… (Esc to cancel)"), s.AccentButton, GUILayout.Width(330)))
                        Defer(StopListening);
                }
                else
                {
                    if (GUILayout.Button(Loc.T("Change"), s.Button, GUILayout.Width(160)))
                        Defer(() => StartListening(action));
                    var isDefault = Hotkeys.Get(action).Equals(Hotkeys.Default(action));
                    GUI.enabled = !isDefault;
                    if (GUILayout.Button(Loc.T("Default ({0})", Hotkeys.Default(action).ToString()), s.Button, GUILayout.Width(160)))
                        Defer(() =>
                        {
                            Hotkeys.Reset(action);
                            _shortcutMessage = Loc.T("{0}: {1}", Loc.T(RowLabel(action)), Hotkeys.Label(action));
                        });
                    GUI.enabled = true;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Reset all"), s.Button))
                Defer(() =>
                {
                    StopListening();
                    Hotkeys.ResetAll();
                    _shortcutMessage = Loc.T("Shortcuts reset to their defaults.");
                });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (_shortcutMessage.Length > 0)
                GUILayout.Label(_shortcutMessage, s.Label);

            GUILayout.Space(8);
            GUILayout.Label(
                Loc.T("Click Change, then press the new combination. The console and panel shortcuts need Alt or Ctrl. Esc always closes."),
                s.MutedLabel
            );
            GUILayout.Label(
                Loc.T("While a Dev Console shortcut is pressed, the game does not receive its key. The target key belongs to the mod only while a combat action is armed."),
                s.MutedLabel
            );
            GUILayout.Label(
                Loc.T("Keys of the game's cheat mode ({0}) are refused, so its cheats keep working while this panel is open.", CheatKeyList()),
                s.MutedLabel
            );
            GUILayout.Label(
                Loc.T("Saved in hotkeys.json in the mod folder. The game's own shortcuts are set in the game options."),
                s.MutedLabel
            );
            GUILayout.FlexibleSpace();
        }
    }
}
