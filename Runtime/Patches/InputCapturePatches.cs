using System.Reflection;
using DevConsole.Runtime.UI;
using HarmonyLib;

namespace DevConsole.Runtime.Patches
{
    // Keyboard: the game skips all its key bindings while
    // Common.Input.InputSystem.IsFocusedOnUIInputField() is true (a focused uGUI/TMP input field).
    // Report true while the console is open or a panel text field has focus, so typing a
    // number does not also trigger game shortcuts.
    [HarmonyPatch]
    public static class KeyboardCapturePatch
    {
        public static bool Prepare() => TargetMethod() != null;

        public static MethodBase? TargetMethod() =>
            AccessTools.Method(typeof(Common.Input.InputSystem), "IsFocusedOnUIInputField");

        public static void Postfix(ref bool __result)
        {
            if (GameContext.KeyboardCaptured)
                __result = true;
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
