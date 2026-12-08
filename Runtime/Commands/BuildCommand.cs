using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Artitas.Systems;
using DevConsole.Runtime.Patches;
using Xenonauts.Strategy.Components;
using Xenonauts.Strategy.Factories;
using Xenonauts.Strategy.Systems;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.Commands
{
    // Base construction commands. The logic lives in ConstructionService (shared with the GUI).
    public static class BuildCommand
    {
        private const float MaxMultiplier = 10000f;

        public static void Execute(string[] args, DevConsoleHost host)
        {
            if (args.Length == 0 || args[0] == "?" || args[0].ToLowerInvariant() == "help")
            {
                PrintUsage(host);
                return;
            }
            var sub = args[0].ToLowerInvariant();
            var rest = args.Skip(1).ToArray();
            switch (sub)
            {
                case "list":
                    ExecuteList(rest, host);
                    return;
                case "complete":
                    ExecuteComplete(rest, host);
                    return;
                case "speed":
                    ExecuteSpeed(rest, host);
                    return;
                default:
                    host.AppendLine($"build: unknown subcommand '{args[0]}' (try {Sig("build ?")})");
                    return;
            }
        }

        private static void PrintUsage(DevConsoleHost host)
        {
            host.AppendLine($"usage: {Sig("build <cmd> [args]")}");
            host.AppendLine($"  {Sig("build list [base]")}       buildings under construction and time left");
            host.AppendLine($"  {Sig("build complete [base]")}   finish every building under construction (all bases, or one)");
            host.AppendLine($"  {Sig("build speed [x|reset]")}   show or set the construction speed multiplier (eg. 10)");
            host.AppendLine($"  current speed: x{FormatMultiplier(BuildingSpeedPatch.Multiplier)}");
        }

        private static void ExecuteList(string[] args, DevConsoleHost host)
        {
            if (!TryResolveScope(args, host, "build list", out var world, out var geoBase))
                return;
            var buildings = EnumerateConstructing(world, geoBase);
            if (buildings.Count == 0)
            {
                host.AppendLine($"build list: no building under construction{ScopeSuffix(geoBase)}");
                return;
            }
            host.AppendLine(
                $"buildings under construction ({buildings.Count}), speed x{FormatMultiplier(BuildingSpeedPatch.Multiplier)}:"
            );
            foreach (var building in buildings)
            {
                var progress = building.ProgressPoints();
                host.AppendLine(
                    $"  {BuildingLabel(building)} [{BaseLabel(building)}]: {progress.Value:0}/{progress.Maximum:0} h, {FormatTimeLeft(world, building)} left"
                );
            }
        }

        private static void ExecuteComplete(string[] args, DevConsoleHost host)
        {
            if (!TryResolveScope(args, host, "build complete", out var world, out var geoBase))
                return;
            var buildings = EnumerateConstructing(world, geoBase);
            if (buildings.Count == 0)
            {
                host.AppendLine($"build complete: no building under construction{ScopeSuffix(geoBase)}");
                return;
            }
            BuiltinCommands.WarnOnce(host);
            foreach (var building in buildings)
                ConstructionService.QueueComplete(world, building);
            var names = buildings.Select(b => $"{BuildingLabel(b)} [{BaseLabel(b)}]").ToList();
            var word = buildings.Count == 1 ? "building" : "buildings";
            host.AppendLine(
                $"build complete: finishing {buildings.Count} {word} ({string.Join(", ", names)})"
            );
            host.AppendLine("  takes effect on the next game tick (unpause if needed)");
            Log.Info($"{LogPrefix} build complete: count={buildings.Count} names=[{string.Join(", ", names)}]");
        }

        private static void ExecuteSpeed(string[] args, DevConsoleHost host)
        {
            if (args.Length == 0)
            {
                host.AppendLine(
                    $"build speed: x{FormatMultiplier(BuildingSpeedPatch.Multiplier)} (usage: {Sig("build speed <x|reset>")})"
                );
                return;
            }
            if (args.Length > 1)
            {
                host.AppendLine($"usage: {Sig("build speed <x|reset>")}");
                return;
            }
            float multiplier;
            var raw = args[0].TrimStart('x', 'X');
            if (string.Equals(args[0], "reset", StringComparison.OrdinalIgnoreCase))
            {
                multiplier = BuildingSpeedPatch.DefaultMultiplier;
            }
            else if (!Args.TryParseFloat(raw, out multiplier) || float.IsNaN(multiplier))
            {
                host.AppendLine($"build speed: '{args[0]}' is not a number");
                return;
            }
            if (multiplier <= 0f || multiplier > MaxMultiplier)
            {
                host.AppendLine($"build speed: multiplier must be > 0 and <= {MaxMultiplier:0}");
                return;
            }
            var before = BuildingSpeedPatch.Multiplier;
            BuildingSpeedPatch.Multiplier = multiplier;
            host.AppendLine(
                $"build speed: x{FormatMultiplier(before)} => x{FormatMultiplier(multiplier)} (this session only, not saved)"
            );
            Log.Info($"{LogPrefix} build speed: before={before} new={multiplier}");
        }

        // Resolves the world and an optional base filter from "[base]" (or "all").
        private static bool TryResolveScope(
            string[] args,
            DevConsoleHost host,
            string commandName,
            out World world,
            out Entity? geoBase
        )
        {
            geoBase = null;
            if (!StrategyContext.TryGetWorld(out world))
            {
                host.AppendLine("not in Geoscape");
                return false;
            }
            if (args.Length == 0)
                return true;
            var query = string.Join(" ", args);
            if (string.Equals(query, "all", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!StrategyContext.TryFindGeoBaseByName(world, query, out geoBase, out var reason))
            {
                host.AppendLine($"{commandName}: {reason}");
                return false;
            }
            return true;
        }

        private static List<Entity> EnumerateConstructing(World world, Entity? geoBase) =>
            ConstructionService.EnumerateConstructing(world, geoBase);

        private static string BuildingLabel(Entity building) =>
            ConstructionService.BuildingLabel(building);

        private static string BaseLabel(Entity building) => ConstructionService.BaseLabel(building);

        private static string ScopeSuffix(Entity? geoBase)
        {
            if (geoBase == null)
                return "";
            return geoBase.HasName() ? $" in {geoBase.Name().value}" : " in that base";
        }

        private static string FormatTimeLeft(World world, Entity building) =>
            ConstructionService.FormatTimeLeft(world, building);

        private static string FormatMultiplier(float multiplier) =>
            ConstructionService.FormatMultiplier(multiplier);
    }
}
