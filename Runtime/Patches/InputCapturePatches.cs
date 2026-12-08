using System.Reflection;
using DevConsole.Runtime.UI;
using HarmonyLib;

namespace DevConsole.Runtime.Patches
{
    // Keyboard: the game skips all its key bindings while
    // Common.Input.InputSystem.IsFocusedOnUIInputField() is true (a focused uGUI/TMP input field).
    // Report true while the console is open or a panel text field has focus, so typing a
    // number does not also trigger game shortcuts, and while a mod shortcut is pressed, so the
    // H of Alt+H does not also open the game's debug panel (see Hotkeys.ShouldMuteGame).
    [HarmonyPatch]
    public static class KeyboardCapturePatch
    {
        public static bool Prepare() => TargetMethod() != null;

        public static MethodBase? TargetMethod() =>
            AccessTools.Method(typeof(Common.Input.InputSystem), "IsFocusedOnUIInputField");

        private static bool _errorLogged;

        // Called by the game's input loop every frame: an exception here would crash the game.
        public static void Postfix(ref bool __result)
        {
            try
            {
                if (GameContext.KeyboardCaptured || Hotkeys.ShouldMuteGame())
                    __result = true;
            }
            catch (System.Exception ex)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    ModConstants.Log.Error($"{ModConstants.LogPrefix} KeyboardCapturePatch failed (logged once): {ex}");
                }
            }
        }
    }

    // Mouse wheel: scrolling a list in a panel should not also zoom the globe or the map.
    [HarmonyPatch]
    public static class MouseScrollCapturePatch
    {
        public static bool Prepare() => TargetMethod() != null;

        public static MethodBase? TargetMethod() =>
            AccessTools.Method(typeof(Common.Input.InputSystem), "GenerateMouseScrollReport");

        public static bool Prefix()
        {
            return !UiBlocker.IsPointerOverAny();
        }
    }
}
