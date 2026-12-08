using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Artitas.Systems;
using Xenonauts.Strategy.Components;
using Xenonauts.Strategy.Factories;
using Xenonauts.Strategy.Systems;

namespace DevConsole.Runtime
{
    // Base construction helpers shared by the `build` command and the GUI panel.
    //
    // A building under construction sits in the Constructing state of its BuildingStateMachine
    // and carries a ProgressPoints range (0 to the build time in hours). The game raises it every
    // hour and, once it is at maximum, its CheckTimer subscriber fires the Complete trigger.
    public static class ConstructionService
    {
        // Snapshot of buildings in the Constructing state, optionally limited to one base.
        public static List<Entity> EnumerateConstructing(World world, Entity? geoBase)
        {
            var result = new List<Entity>();
            foreach (Entity building in world.RegisterFamily(StrategyArchetypes.Building))
            {
                if (!IsConstructing(building))
                    continue;
                if (geoBase != null && !building.IsLinkedToBuildSite(geoBase))
                    continue;
                result.Add(building);
            }
            return result
                .OrderBy(BaseLabel, StringComparer.OrdinalIgnoreCase)
                .ThenBy(BuildingLabel, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool IsConstructing(Entity building)
        {
            return building.HasBuildingStateMachine()
                && building.IsInBuildingStateMachine(BuildingStateMachineComponent.States.Constructing)
                && building.HasProgressPoints();
        }

        // Same as the game's own BuildingsManagementSystem.CompleteBuildingsUnderConstruction:
        // max out ProgressPoints on the next tick and let CheckTimer fire the normal Complete
        // transition.
        public static void QueueComplete(World world, Entity building)
        {
            world.QueueTask(() =>
            {
                if (building.IsAlive() && IsConstructing(building))
                    building.ProgressPointsToMaximum();
            });
        }

        // Progress as a 0..1 fraction.
        public static float Progress01(Entity building)
        {
            if (!building.HasProgressPoints())
                return 0f;
            var progress = building.ProgressPoints();
            return progress.Maximum > 0f ? Math.Max(0f, Math.Min(1f, progress.Value / progress.Maximum)) : 0f;
        }

        public static string BuildingLabel(Entity building)
        {
            return building.HasName() && !string.IsNullOrWhiteSpace(building.Name().value)
                ? building.Name().value
                : building.ToString();
        }

        public static string BaseLabel(Entity building)
        {
            if (!building.HasBuildSite())
                return "?";
            var site = building.BuildSite().Value;
            return site != null && site.HasName() ? site.Name().value : "?";
        }

        public static TimeSpan? TimeLeft(World world, Entity building)
        {
            var system = world.GetSystem<BuildingsManagementSystem>();
            if (system == null)
                return null;
            var left = system.CalculateTimeToComplete(building);
            return left == TimeSpan.MaxValue ? (TimeSpan?)null : left;
        }

        public static string FormatTimeLeft(World world, Entity building, string dayUnit = "d")
        {
            var left = TimeLeft(world, building);
            if (left == null)
                return "?";
            var hours = Math.Ceiling(left.Value.TotalHours);
            return hours >= 24 ? $"{hours / 24:0.#} {dayUnit} ({hours:0} h)" : $"{hours:0} h";
        }

        public static string FormatMultiplier(float multiplier)
        {
            return multiplier.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
