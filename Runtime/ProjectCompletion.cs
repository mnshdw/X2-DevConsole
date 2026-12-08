using System.Collections.Generic;
using Artitas;
using Artitas.Systems;
using UnityEngine;
using Xenonauts.Strategy.Components;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime
{
    // Finishes every remaining unit of in-progress project tasks.
    //
    // An engineering task carries a Quantity range (Value = units delivered, Maximum = units
    // ordered); the cost of every unit is paid when the task starts. When ProgressPoints reaches
    // its maximum the game delivers ONE unit (Finished entry effects), increments
    // Quantity.Value and, if units remain, resets ProgressPoints and restarts the task after
    // its delayed mutations (ProjectSystem.SetupSharedProjectTaskFSMConfiguration). Maxing the
    // progress once therefore only finishes one unit.
    //
    // This driver, ticked every frame by DevConsoleHost, maxes the progress again each time the
    // task is back in progress, until all ordered units are delivered. Each unit goes through
    // the game's normal completion path, so items and notifications are the real ones.
    // Research tasks have a single unit and finish on the first pass.
    public static class ProjectCompletion
    {
        // Give up when nothing moved for this long (eg. game paused for a while, or a task that
        // never restarts). Real time, so it also covers a paused game.
        private const float StallTimeoutSeconds = 120f;

        private sealed class Job
        {
            public World World = null!;
            public Entity Task = null!;
            public Entity Project = null!;
            public bool ActionQueued;
            public float LastProgressTime;
            public float LastDelivered;
        }

        private static readonly List<Job> Jobs = new();

        public static int PendingCount => Jobs.Count;

        public static bool IsPending(Entity task)
        {
            foreach (var job in Jobs)
            {
                if (job.Task == task)
                    return true;
            }
            return false;
        }

        // Queues completion of every remaining unit of an in-progress task.
        public static void CompleteAllUnits(World world, Entity task)
        {
            if (!task.IsAlive() || !task.HasProject() || IsPending(task))
                return;
            Jobs.Add(
                new Job
                {
                    World = world,
                    Task = task,
                    Project = task.Project().Value,
                    LastProgressTime = Time.realtimeSinceStartup,
                    LastDelivered = Delivered(task),
                }
            );
        }

        // Remaining units (1 for tasks without a Quantity).
        public static int RemainingUnits(Entity task)
        {
            if (!task.HasQuantity())
                return 1;
            var quantity = task.Quantity();
            return Mathf.Max(0, Mathf.RoundToInt(quantity.Maximum - quantity.Value));
        }

        public static void Tick()
        {
            if (Jobs.Count == 0)
                return;
            var now = Time.realtimeSinceStartup;
            for (int i = Jobs.Count - 1; i >= 0; i--)
            {
                var job = Jobs[i];
                var task = job.Task;
                if (!IsValid(job))
                {
                    Jobs.RemoveAt(i);
                    continue;
                }

                var delivered = Delivered(task);
                if (delivered != job.LastDelivered)
                {
                    job.LastDelivered = delivered;
                    job.LastProgressTime = now;
                }

                if (task.IsInProjectStateMachine(ProjectStateMachineComponent.States.Cancelled))
                {
                    Jobs.RemoveAt(i);
                    continue;
                }
                if (
                    task.IsInProjectStateMachine(ProjectStateMachineComponent.States.Finished)
                    && (!task.HasQuantity() || RemainingUnits(task) == 0)
                )
                {
                    Jobs.RemoveAt(i);
                    continue;
                }
                if (now - job.LastProgressTime > StallTimeoutSeconds)
                {
                    Log.Info($"{LogPrefix} ProjectCompletion: gave up on {task} (no progress for {StallTimeoutSeconds}s)");
                    Jobs.RemoveAt(i);
                    continue;
                }

                // Between two units the task is briefly Finished, then restarted by the game:
                // only act while it is in progress and not already at maximum.
                if (
                    !job.ActionQueued
                    && task.IsInProjectStateMachine(ProjectStateMachineComponent.States.InProgress)
                    && task.HasProgressPoints()
                    && task.ProgressPoints().Value < task.ProgressPoints().Maximum
                )
                {
                    job.ActionQueued = true;
                    var captured = job;
                    job.World.QueueTask(() =>
                    {
                        captured.ActionQueued = false;
                        if (
                            IsValid(captured)
                            && captured.Task.IsInProjectStateMachine(ProjectStateMachineComponent.States.InProgress)
                        )
                        {
                            captured.Task.ProgressPointsToMaximum();
                        }
                    });
                }
            }
        }

        public static void Clear() => Jobs.Clear();

        private static bool IsValid(Job job)
        {
            if (!StrategyContext.TryGetWorld(out var world) || world != job.World)
                return false;
            var task = job.Task;
            return task.IsAlive() && task.HasProject() && task.Project().Value == job.Project;
        }

        private static float Delivered(Entity task) => task.HasQuantity() ? task.Quantity().Value : 0f;
    }
}
