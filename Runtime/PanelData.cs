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

        // In-progress and queued tasks: the base whose queue holds the task ("" if none), the
        // task's place in that queue, and whether it still waits its turn (not started yet).
        public string Base = "";
        public int QueuePosition;
        public bool Waiting;

        public bool CanComplete =>
            (Status == ProjectEntryStatus.InProgress && !Waiting)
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

        private readonly struct QueuedTask
        {
            public readonly string Base;
            public readonly int Position;
            public readonly bool Active;

            public QueuedTask(string geoBase, int position, bool active)
            {
                Base = geoBase;
                Position = position;
                Active = active;
            }
        }

        // Every base has its own research and engineering queues (ProjectQueues link); a queue
        // lists its tasks in order and knows its owner base (ProjectQueueOwner), as the game's
        // "production halted" message reads it. Task -> base, place in the queue, active or not.
        private static Dictionary<Entity, QueuedTask> QueuedTasks(World world)
        {
            var result = new Dictionary<Entity, QueuedTask>();
            foreach (var geoBase in StrategyContext.EnumerateAliveGeoBases(world))
            {
                try
                {
                    if (!geoBase.HasProjectQueues())
                        continue;
                    var name = BaseName(geoBase);
                    foreach (Entity queue in geoBase.ProjectQueues().Values)
                    {
                        if (queue == null || !queue.IsAlive() || !queue.HasProjectQueue())
                            continue;
                        var tasks = queue.ProjectQueue();
                        var active = tasks.ActiveProjectTask();
                        for (int i = 0; i < tasks.Count; i++)
                        {
                            var task = tasks[i];
                            if (task != null && !result.ContainsKey(task))
                                result[task] = new QueuedTask(name, i, task == active);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ModConstants.Log.Warn($"{ModConstants.LogPrefix} panel project queues of {BaseName(geoBase)} failed: {ex.Message}");
                }
            }
            return result;
        }

        public static List<ProjectEntry> ListProjectEntries(World world, ProjectType type)
        {
            var entries = new List<ProjectEntry>();
            var queued = QueuedTasks(world);
            foreach (Entity project in world.RegisterFamily(StrategyArchetypes.Project))
            {
                if (!project.ProjectType().Is(type))
                    continue;
                var filename = StrategyContext.GetProjectFilename(project);
                if (string.IsNullOrEmpty(filename))
                    continue;
                if (!project.HasName() || string.IsNullOrWhiteSpace(project.Name().value))
                    continue;

                // One row per task under way: the same project can run in several bases, and
                // a base queues several orders. A queued task not started yet is in Setup.
                var running = new List<Entity>();
                bool hasFinished = false;
                if (project.HasProjectTasks())
                {
                    foreach (Entity task in project.ProjectTasks())
                    {
                        if (task.IsInProjectStateMachine(ProjectStateMachineComponent.States.InProgress))
                            running.Add(task);
                        else if (
                            task.IsInProjectStateMachine(ProjectStateMachineComponent.States.Setup)
                            && queued.ContainsKey(task)
                        )
                            running.Add(task);
                        else if (task.IsInProjectStateMachine(ProjectStateMachineComponent.States.Finished))
                            hasFinished = true;
                    }
                }
                bool repeatable = project.ProjectMeta().Has(ProjectMetaComponent.Type.Repeatable);
                bool unlocked = project
                    .UnlockedStateMachine()
                    .IsInState(UnlockedStateMachineComponent.States.Unlocked);
                var id = StripAbstract(filename);
                var display = project.Name().value;
                var needsSetup = StrategyContext.ProjectNeedsInProgressSetup(project);

                if (running.Count > 0)
                {
                    foreach (var task in running)
                    {
                        float progress = 0f;
                        int unitsDone = 0, unitsOrdered = 0;
                        if (task.HasProgressPoints())
                        {
                            var points = task.ProgressPoints();
                            if (points.Maximum > 0f)
                                progress = Math.Max(0f, Math.Min(1f, points.Value / points.Maximum));
                        }
                        if (task.HasQuantity())
                        {
                            var quantity = task.Quantity();
                            unitsDone = (int)Math.Round(quantity.Value);
                            unitsOrdered = (int)Math.Round(quantity.Maximum);
                        }
                        queued.TryGetValue(task, out var place);
                        entries.Add(
                            new ProjectEntry
                            {
                                Project = project,
                                InProgressTask = task,
                                Id = id,
                                Display = display,
                                Status = ProjectEntryStatus.InProgress,
                                Progress01 = progress,
                                Repeatable = repeatable,
                                UnitsDone = unitsDone,
                                UnitsOrdered = unitsOrdered,
                                Finishing = ProjectCompletion.IsPending(task),
                                NeedsInProgressSetup = needsSetup,
                                Base = place.Base ?? "",
                                QueuePosition = queued.ContainsKey(task) ? place.Position : int.MaxValue,
                                Waiting = !task.IsInProjectStateMachine(ProjectStateMachineComponent.States.InProgress),
                            }
                        );
                    }
                    continue;
                }

                ProjectEntryStatus status;
                if (hasFinished && !repeatable)
                    status = ProjectEntryStatus.Finished;
                else if (unlocked)
                    status = ProjectEntryStatus.Available;
                else
                    status = ProjectEntryStatus.Locked;

                entries.Add(
                    new ProjectEntry
                    {
                        Project = project,
                        Id = id,
                        Display = display,
                        Status = status,
                        Repeatable = repeatable,
                        NeedsInProgressSetup = needsSetup,
                    }
                );
            }
            // Tasks under way grouped by base, in queue order; the rest by name.
            return entries
                .OrderBy(e => e.Base, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Status == ProjectEntryStatus.InProgress ? e.QueuePosition : 0)
                .ThenBy(e => e.Display, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Completes one project. In-progress: max the task's progress on the next tick (the
        // normal completion path, same as `research complete`); the game delivers to the base
        // whose queue holds the order. Otherwise: create a finished task like
        // `research complete <name>`, credited to geoBase (what it makes goes to that base's
        // stores). Returns a message for the panel log (translated).
        public static string CompleteProject(World world, ProjectEntry entry, Entity? geoBase)
        {
            if (!entry.Project.IsAlive())
                return Loc.T("project no longer exists");
            if (entry.Status == ProjectEntryStatus.InProgress && entry.InProgressTask != null)
            {
                // Every remaining unit of the order, one by one (see ProjectCompletion).
                var units = ProjectCompletion.RemainingUnits(entry.InProgressTask);
                ProjectCompletion.CompleteAllUnits(world, entry.InProgressTask);
                var where = entry.Base.Length > 0 ? entry.Base : "?";
                return units > 1
                    ? Loc.T("finishing {0} in {1}: {2} remaining units", entry.Display, where, units)
                    : Loc.T("finishing {0} in {1}", entry.Display, where);
            }
            if (entry.NeedsInProgressSetup)
                return Loc.T("{0} is an aircraft-build project; use the Aircraft tab instead", entry.Id);
            if (geoBase == null || !geoBase.IsAlive())
                return Loc.T("no base to credit");
            StrategyContext.FinishProject(world, entry.Project, geoBase);
            return Loc.T("finishing {0} ({1}) for {2}", entry.Id, entry.Display, BaseName(geoBase));
        }

        private const string AbstractPrefix = "abstract_";

        private static string StripAbstract(string filename) =>
            filename.StartsWith(AbstractPrefix, StringComparison.OrdinalIgnoreCase)
                ? filename.Substring(AbstractPrefix.Length)
                : filename;
    }
}
