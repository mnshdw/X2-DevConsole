using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Artitas.Core.Utils;
using Artitas.Systems;
using Common.Components;
using Common.Content;
using Common.RPG;
using Strategy.Components.Ranges;
using Xenonauts;
using Xenonauts.Common;
using Xenonauts.Common.Components.Item;
using Xenonauts.Common.Systems;
using Xenonauts.Strategy;
using Xenonauts.Strategy.Components;
using Xenonauts.Strategy.Factories;
using Xenonauts.Strategy.Systems;
using Xenonauts.Strategy.Utils;
using DevConsole.Runtime.UI;

namespace DevConsole.Runtime
{
    public enum ProjectEntryStatus
    {
        InProgress,
        Available,
        Locked,
        Finished,
    }

    // One research or engineering project as shown in the GUI panel.
    public sealed class ProjectEntry
    {
        public Entity Project = null!;
        public Entity? InProgressTask;
        public string Id = "";
        public string Display = "";
        public ProjectEntryStatus Status;
        public float Progress01;

        // Aircraft-build projects need the InProgress setup; only in-progress ones can be
        // shortcut (by maxing their progress), the others must go through `aircraft add`.
        public bool NeedsInProgressSetup;

        // Repeatable projects (manufacturing) can be finished again; finishing an available one
        // produces a single unit.
        public bool Repeatable;

        // In-progress tasks: units delivered / ordered (0/1 for research).
        public int UnitsDone;
        public int UnitsOrdered;

        // A "finish" request is still delivering units (ProjectCompletion).
        public bool Finishing;

        public bool CanComplete =>
            Status == ProjectEntryStatus.InProgress
            || ((Status == ProjectEntryStatus.Available || Status == ProjectEntryStatus.Locked)
                && !NeedsInProgressSetup);
    }

    // Read/act helpers used by the GUI panel. Mutations follow the same paths as the console
    // commands (StrategyContext), so both stay consistent.
    public static class PanelData
    {
        public static float? ReadPlayerRange(World world, Type componentType)
        {
            if (!StrategyContext.TryGetPlayer(world, out var player) || !player.Has(componentType))
                return null;
            return ((RangeComponent)player.Get(componentType)).Value;
        }

        public static float? ReadCash(World world) => ReadPlayerRange(world, typeof(Cash));

        public static float? ReadOperationPoints(World world) =>
            ReadPlayerRange(world, typeof(OperationPoints));

        public static float ReadStores(Entity geoBase, IReference<Template> itemReference)
        {
            var stack = geoBase.GetItem(itemReference, MainBaseSlots.Stores());
            return stack.IsSet ? stack.Value.Quantity().Value : 0f;
        }

        public static string BaseName(Entity geoBase) =>
            geoBase.HasName() && !string.IsNullOrWhiteSpace(geoBase.Name().value)
                ? geoBase.Name().value
                : geoBase.ToString();

        public static List<ProjectEntry> ListProjectEntries(World world, ProjectType type)
        {
            var entries = new List<ProjectEntry>();
            foreach (Entity project in world.RegisterFamily(StrategyArchetypes.Project))
            {
                if (!project.ProjectType().Is(type))
                    continue;
                var filename = StrategyContext.GetProjectFilename(project);
                if (string.IsNullOrEmpty(filename))
                    continue;
                if (!project.HasName() || string.IsNullOrWhiteSpace(project.Name().value))
                    continue;

                Entity? inProgressTask = null;
                bool hasFinished = false;
                if (project.HasProjectTasks())
                {
                    foreach (Entity task in project.ProjectTasks())
                    {
                        if (task.IsInProjectStateMachine(ProjectStateMachineComponent.States.InProgress))
                            inProgressTask ??= task;
                        else if (task.IsInProjectStateMachine(ProjectStateMachineComponent.States.Finished))
                            hasFinished = true;
                    }
                }
                bool repeatable = project.ProjectMeta().Has(ProjectMetaComponent.Type.Repeatable);
                bool unlocked = project
                    .UnlockedStateMachine()
                    .IsInState(UnlockedStateMachineComponent.States.Unlocked);

                ProjectEntryStatus status;
                if (inProgressTask != null)
                    status = ProjectEntryStatus.InProgress;
                else if (hasFinished && !repeatable)
                    status = ProjectEntryStatus.Finished;
                else if (unlocked)
                    status = ProjectEntryStatus.Available;
                else
                    status = ProjectEntryStatus.Locked;

                float progress = 0f;
                int unitsDone = 0, unitsOrdered = 0;
                if (inProgressTask != null && inProgressTask.HasProgressPoints())
                {
                    var points = inProgressTask.ProgressPoints();
                    if (points.Maximum > 0f)
                        progress = Math.Max(0f, Math.Min(1f, points.Value / points.Maximum));
                }
                if (inProgressTask != null && inProgressTask.HasQuantity())
                {
                    var quantity = inProgressTask.Quantity();
                    unitsDone = (int)Math.Round(quantity.Value);
                    unitsOrdered = (int)Math.Round(quantity.Maximum);
                }

                entries.Add(
                    new ProjectEntry
                    {
                        Project = project,
                        InProgressTask = inProgressTask,
                        Id = StripAbstract(filename),
                        Display = project.Name().value,
                        Status = status,
                        Progress01 = progress,
                        Repeatable = repeatable,
                        UnitsDone = unitsDone,
                        UnitsOrdered = unitsOrdered,
                        Finishing = inProgressTask != null && ProjectCompletion.IsPending(inProgressTask),
                        NeedsInProgressSetup = StrategyContext.ProjectNeedsInProgressSetup(project),
                    }
                );
            }
            return entries
                .OrderBy(e => e.Display, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Completes one project. In-progress: max the task's progress on the next tick (the
        // normal completion path, same as `research complete`). Otherwise: create a finished
        // task like `research complete <name>`. Returns a message for the panel log (translated).
        public static string CompleteProject(World world, ProjectEntry entry)
        {
            if (!entry.Project.IsAlive())
                return Loc.T("project no longer exists");
            if (entry.Status == ProjectEntryStatus.InProgress && entry.InProgressTask != null)
            {
                // Every remaining unit of the order, one by one (see ProjectCompletion).
                var units = ProjectCompletion.RemainingUnits(entry.InProgressTask);
                ProjectCompletion.CompleteAllUnits(world, entry.InProgressTask);
                return units > 1
                    ? Loc.T("finishing {0}: {1} remaining units", entry.Display, units)
                    : Loc.T("finishing {0}", entry.Display);
            }
            if (entry.NeedsInProgressSetup)
                return Loc.T("{0} is an aircraft-build project; use the Aircraft tab instead", entry.Id);
            var geoBase = StrategyContext.PickAnyAliveGeoBase(world);
            if (geoBase == null)
                return Loc.T("no base to credit");
            StrategyContext.FinishProject(world, entry.Project, geoBase);
            return Loc.T("finishing {0} ({1})", entry.Id, entry.Display);
        }

        private const string AbstractPrefix = "abstract_";

        private static string StripAbstract(string filename) =>
            filename.StartsWith(AbstractPrefix, StringComparison.OrdinalIgnoreCase)
                ? filename.Substring(AbstractPrefix.Length)
                : filename;
    }
}
