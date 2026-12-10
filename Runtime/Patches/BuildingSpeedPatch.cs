using System.Linq;
using System.Reflection;
using HarmonyLib;
using Xenonauts.Strategy.Systems;

namespace DevConsole.Runtime.Patches
{
    // Construction speed multiplier for base buildings.
    //
    // Every hourly clock step, BuildingsManagementSystem.DecrementTimers adds
    // CalculateProgressPointsPerClockStep(building) to each building's ProgressPoints, and the
    // building finishes once ProgressPoints reaches its maximum (eg. 480 for a laboratory).
    // That overload forwards to CalculateProgressPointsPerClockStep(buildingPoints, actionCurve),
    // which is also what CalculateTimeToComplete uses for the build menu and the construction
    // rows. Scaling the two-argument overload therefore speeds up construction and keeps every
    // "time to complete" display consistent.
    //
    // The multiplier lives in memory only: nothing is written to the save, and it resets to 1
    // when the game restarts.
    [HarmonyPatch]
    public static class BuildingSpeedPatch
    {
        public const float DefaultMultiplier = 1f;

        public static float Multiplier { get; set; } = DefaultMultiplier;

        // Skip this patch (instead of failing the others) if a game update renames the method.
        public static bool Prepare() => TargetMethod() != null;

        public static MethodBase? TargetMethod()
        {
            return AccessTools
                .GetDeclaredMethods(typeof(BuildingsManagementSystem))
                .FirstOrDefault(m =>
                    m.Name == nameof(BuildingsManagementSystem.CalculateProgressPointsPerClockStep)
                    && m.GetParameters().Length == 2
                );
        }

        public static void Postfix(ref float __result)
        {
            if (Multiplier != DefaultMultiplier)
                __result *= Multiplier;
        }
    }
}
