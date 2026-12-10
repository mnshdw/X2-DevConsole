using System;
using System.Collections.Generic;
using Artitas;
using Common.Components;
using Xenonauts.Common.Components.Combatant;
using Xenonauts.Common.Stats;
using Xenonauts.Strategy.Components;

namespace DevConsole.Runtime
{
    // Geoscape health of soldiers and aircraft, for the GUI panel lists and bulk actions.
    //
    // Soldiers (StrategyInjurySystem / ActorRecoverySystem):
    // - the game compares HitPoints.Value to UnmodifiedHitPoints.Value (the soldier's full health);
    //   below the recovery threshold it adds the "wounded" injury, otherwise below full the
    //   "injured" one, and removes them when health is back to full;
    // - an injury that requires recovery puts the soldier in the Recovering assignment (medical
    //   bay); once no such injury is left, the game makes the soldier available again.
    // Healing therefore sets HitPoints to full health, clears stun and drops every injury, and
    // lets the game's own systems release the soldier from recovery.
    //
    // Statuses are English keys, translated by the panel (Loc.T) when drawn.
    //
    // Aircraft (RepairSystem): a damaged aircraft regains HitPoints every tock while grounded;
    // fuel and armour refill the same way. Repairing is the existing `restore all`, except for an
    // aircraft in replacement (see FinishReplacement).
    public static class UnitCare
    {
        public enum Care
        {
            Fine,
            Minor, // lightly injured / needs repair or fuel
            Serious, // in the medical bay
        }

        private static readonly ActorAssignment[] NotInTeam =
        {
            ActorAssignment.Hireable,
            ActorAssignment.Fired,
            ActorAssignment.KilledInAction,
            ActorAssignment.MissingInAction,
        };

        // Recruits for hire, fired, dead and missing soldiers are not part of the team.
        public static bool IsInTeam(Entity actor)
        {
            foreach (var state in NotInTeam)
            {
                if (InAssignment(actor, state))
                    return false;
            }
            return true;
        }

        // Entities without the state machine (should not happen) count as "not in that state".
        private static bool InAssignment(Entity actor, ActorAssignment state) =>
            actor.HasActorAssignmentStateMachine() && actor.IsInActorAssignmentStateMachine(state);

        private static bool InAircraftState(Entity aircraft, AircraftStateMachineComponent.States state) =>
            aircraft.HasAircraftStateMachine() && aircraft.IsInAircraftStateMachine(state);

        public static float FullHealth(Entity actor)
        {
            var max = actor.HasHitPoints() ? actor.HitPoints().Maximum : 0f;
            if (actor.HasUnmodifiedHitPoints())
                max = Math.Max(max, actor.UnmodifiedHitPoints().Value);
            return max;
        }

        public static float Health(Entity actor) => actor.HasHitPoints() ? actor.HitPoints().Value : 0f;

        public static bool HasInjuries(Entity actor) => actor.HasInjuries() && actor.Injuries().Count > 0;

        public static Care SoldierCare(Entity actor, out string status)
        {
            var recovering = InAssignment(actor, ActorAssignment.Recovering);
            var full = FullHealth(actor);
            var hurt = full > 0f && Health(actor) < full - 0.01f;
            var where = "";
            if (InAssignment(actor, ActorAssignment.OnMission))
                where = "On mission";
            else if (InAssignment(actor, ActorAssignment.Travelling))
                where = "In transit";

            if (recovering)
            {
                status = "Medical bay";
                return Care.Serious;
            }
            if (hurt || HasInjuries(actor))
            {
                status = where.Length > 0 ? $"{where} · injured" : "Lightly injured";
                return Care.Minor;
            }
            status = where.Length > 0 ? where : "Fit";
            return Care.Fine;
        }

        // Full heal. Returns false when the soldier was already fine.
        public static bool HealSoldier(Entity actor)
        {
            var changed = false;
            if (actor.HasHitPoints())
            {
                var hp = actor.HitPoints();
                var target = FullHealth(actor);
                var maximum = Math.Max(hp.Maximum, target);
                if (hp.Value < target - 0.01f || hp.Maximum < maximum)
                {
                    actor.AddHitPoints(hp.Minimum, target, maximum);
                    changed = true;
                }
            }
            if (StrategyContext.ZeroStat(actor, typeof(Stun), out var stunChanged) && stunChanged)
                changed = true;
            if (HasInjuries(actor))
            {
                actor.Add(new InjuriesComponent());
                changed = true;
            }
            return changed;
        }

        public static Care AircraftCare(Entity aircraft, out string status) => AircraftCare(aircraft, out status, out _);

        // remainingDays: days left before a replacement aircraft arrives, -1 otherwise.
        public static Care AircraftCare(Entity aircraft, out string status, out int remainingDays)
        {
            remainingDays = -1;
            if (InAircraftState(aircraft, AircraftStateMachineComponent.States.UnderConstruction))
            {
                status = "Under construction";
                return Care.Fine;
            }
            if (IsReplacing(aircraft))
            {
                // A replacement only counts down while the hull is at its minimum (see FinishReplacement).
                if (!AtMinimumHull(aircraft))
                {
                    status = "Replacement stuck";
                    return Care.Serious;
                }
                if (aircraft.HasDuration())
                    remainingDays = (int)Math.Ceiling(Math.Max(0.0, aircraft.Duration().Remaining.TotalDays));
                status = "Replacing";
                return Care.Serious;
            }
            var damaged = Below(aircraft, typeof(HitPoints)) || Below(aircraft, typeof(AirCombatArmorComponent));
            var lowFuel = Below(aircraft, typeof(Fuel));
            var airborne = InAircraftState(aircraft, AircraftStateMachineComponent.States.Airborne);
            var place = airborne
                ? "Airborne"
                : InAircraftState(aircraft, AircraftStateMachineComponent.States.Relocating)
                    ? "Relocating"
                    : "";
            if (damaged)
            {
                status = place.Length > 0 ? $"{place} · damaged" : "Under repair";
                return Care.Serious;
            }
            if (lowFuel)
            {
                status = place.Length > 0 ? $"{place} · low fuel" : "Refuelling";
                return Care.Minor;
            }
            status = place.Length > 0 ? place : "Operational";
            return Care.Fine;
        }

        public static bool IsReplacing(Entity aircraft) =>
            InAircraftState(aircraft, AircraftStateMachineComponent.States.Replacing);

        private static bool AtMinimumHull(Entity aircraft)
        {
            if (!aircraft.HasHitPoints())
                return true;
            var hp = aircraft.HitPoints();
            return hp.Value <= hp.Minimum + 0.01f;
        }

        // A destroyed aircraft waits in the Replacing state. The game's ReplacementSystem only
        // counts down aircraft whose Replaceable flag is on and whose HitPoints are at their
        // minimum; when the Duration component is complete it adds 1 hit point and triggers Done
        // (back to the hangar, then repaired over time). Raising the hull of an aircraft in
        // replacement therefore froze it for good.
        //
        // This finishes the replacement the game's way: hull back to its minimum (the game then
        // restarts the countdown), then the countdown set to complete. Returns true when the game
        // took the aircraft out of replacement (it gained its first hit point); the hull must not
        // be raised otherwise.
        public static bool FinishReplacement(Entity aircraft)
        {
            if (!IsReplacing(aircraft) || !aircraft.HasHitPoints() || !aircraft.HasDuration())
                return false;
            var hp = aircraft.HitPoints();
            if (!AtMinimumHull(aircraft))
                aircraft.AddHitPoints(hp.Minimum, hp.Minimum, hp.Maximum);
            var duration = aircraft.Duration();
            aircraft.AddDuration(duration.target, duration.target, duration.active);
            return !AtMinimumHull(aircraft);
        }

        // Name of the base an aircraft belongs to (its home base is the base entity itself).
        public static string AircraftBase(Entity aircraft)
        {
            try
            {
                if (!aircraft.HasHomeBase())
                    return "";
                var geoBase = aircraft.HomeBase().Value;
                return geoBase != null && geoBase.IsAlive() && geoBase.HasName() ? geoBase.Name().value ?? "" : "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        public static bool IsAircraftInService(Entity aircraft) =>
            !InAircraftState(aircraft, AircraftStateMachineComponent.States.Dead)
            && !InAircraftState(aircraft, AircraftStateMachineComponent.States.Crashed);

        public static float Ratio(Entity entity, Type componentType)
        {
            if (!entity.Has(componentType))
                return -1f;
            var range = (RangeComponent)entity.Get(componentType);
            return range.Maximum > 0f ? Math.Max(0f, range.Value) / range.Maximum : 1f;
        }

        private static bool Below(Entity entity, Type componentType)
        {
            if (!entity.Has(componentType))
                return false;
            var range = (RangeComponent)entity.Get(componentType);
            return range.Value < range.Maximum - 0.01f;
        }

        // Soldier -> name of the base it belongs to.
        public static Dictionary<Entity, string> SoldierBases(World world, List<Entity> bases, List<string> names)
        {
            var result = new Dictionary<Entity, string>();
            var assignments = world.GetSystem<ActorAssignmentSystem>();
            if (assignments == null)
                return result;
            for (int i = 0; i < bases.Count && i < names.Count; i++)
            {
                foreach (var actor in assignments.GetActorsAtBase(bases[i]))
                    result[actor] = names[i];
            }
            return result;
        }
    }
}
