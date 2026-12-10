using System.Collections.Generic;
using System.Linq;
using Artitas;
using DevConsole.Runtime.Commands;
using UnityEngine;
using Event = UnityEngine.Event;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    // Combat tab (ground combat).
    //
    // Cursor-targeted actions (stun, kill, restore, teleport, spawn) cannot be applied with a
    // click: the click would also reach the game and move or fire with the selected soldier.
    // Instead the user arms an action, hovers the target on the map and presses the target key
    // (Z by default, see Hotkeys), a key the game reads nowhere, so camera keys and the game's
    // cheat keys keep working while aiming. The action stays armed to
    // chain several targets; Esc disarms it. The commands read the hovered tile through
    // PickingTracker, exactly like the console versions.
    public partial class DevPanel
    {
        private enum TargetAction
        {
            None,
            Stun,
            Kill,
            Restore,
            Teleport,
            Spawn,
        }

        private static readonly (TargetAction Action, string Label)[] TargetActions =
        {
            (TargetAction.Stun, "Stun"),
            (TargetAction.Kill, "Kill"),
            (TargetAction.Restore, "Heal"),
            (TargetAction.Teleport, "Teleport the selected unit here"),
            (TargetAction.Spawn, "Spawn an alien"),
        };

        private TargetAction _targetAction;
        private bool _inCombat;
        private bool _xrayOn;
        private string _selectedCombatant = "";
        private string _hovered = "";
        private readonly List<string> _species = new();
        private readonly List<string> _ranks = new();
        private int _speciesIndex; // 0 = automatic (copy an alien on the map)
        private int _rankIndex; // 0 = automatic

        private void RefreshCombat()
        {
            _inCombat = GroundCombatContext.TryGetWorld(out var world);
            if (!_inCombat)
            {
                _targetAction = TargetAction.None;
                return;
            }
            _xrayOn = GroundCombatContext.IsXrayOn(world);
            _selectedCombatant = GroundCombatContext.TryGetSelectedUnit(world, out var unit) && unit != null
                ? EntityLabel(unit)
                : Loc.T("none");
            if (GroundCombatContext.TryGetCursorPick(world, out var picked, out var address) && (picked != null || address.isValid))
                _hovered = picked != null ? EntityLabel(picked) : Loc.T("empty tile ({0}, {1})", address.i, address.j);
            else
                _hovered = Loc.T("nothing (hover the map)");

            if (_species.Count == 0)
                _species.AddRange(LoadoutRegistry.Species.OrderBy(x => x));
            _speciesIndex = Mathf.Clamp(_speciesIndex, 0, _species.Count);
            _ranks.Clear();
            if (_speciesIndex > 0)
                _ranks.AddRange(LoadoutRegistry.RanksFor(_species[_speciesIndex - 1].ToLowerInvariant()).OrderBy(x => x));
            _rankIndex = Mathf.Clamp(_rankIndex, 0, _ranks.Count);
        }

        // Called from OnGUI before anything else. Returns true when the event was consumed.
        private bool HandleTargetingKeys(Event ev)
        {
            if (_targetAction == TargetAction.None || ev.type != EventType.KeyDown)
                return false;
            if (ev.keyCode == KeyCode.Escape)
            {
                _targetAction = TargetAction.None;
                Print(Loc.T("Aiming: stopped"));
                ev.Use();
                return true;
            }
            if (Hotkeys.Matches(HotkeyAction.Target, ev) && GUIUtility.keyboardControl == 0)
            {
                if (UiBlocker.IsPointerOverAny())
                    Print(Loc.T("Aiming: put the mouse on the target on the map, then press {0}", Hotkeys.Label(HotkeyAction.Target)));
                else
                    RunSafely(ApplyTargetAction);
                ev.Use();
                return true;
            }
            return false;
        }

        // Immediate heal of the selected soldier, without aiming: health, stun and bleeding,
        // not time units (same rules as the targeted Heal).
        private void HealSelectedUnit()
        {
            if (!GroundCombatContext.TryGetWorld(out var world))
                return;
            if (!GroundCombatContext.TryGetSelectedUnit(world, out var unit) || unit == null)
            {
                Print(Loc.T("No unit selected"));
                return;
            }
            RestoreCommand.ApplyRestoreSoldier(_host!, unit, "health");
        }

        private void ApplyTargetAction()
        {
            switch (_targetAction)
            {
                case TargetAction.Stun:
                    RunCommand("stun");
                    break;
                case TargetAction.Kill:
                    RunCommand("kill");
                    break;
                case TargetAction.Restore:
                    // Health only (and stun, bleeding): "restore all" would also refill time units.
                    RunCommand("restore health");
                    break;
                case TargetAction.Teleport:
                    RunCommand("teleport");
                    break;
                case TargetAction.Spawn:
                    SpawnAtCursor();
                    break;
            }
        }

        private void SpawnAtCursor()
        {
            if (!GroundCombatContext.TryGetWorld(out var world))
                return;
            if (!GroundCombatContext.TryGetCursorPick(world, out _, out var address))
            {
                Print(Loc.T("Spawn: hover a map tile first"));
                return;
            }
            var species = _speciesIndex > 0 && _speciesIndex - 1 < _species.Count ? _species[_speciesIndex - 1] : null;
            var rank = species != null && _rankIndex > 0 && _rankIndex - 1 < _ranks.Count ? _ranks[_rankIndex - 1] : null;
            BuiltinCommands.WarnOnce(_host!);
            var label = species == null ? Loc.T("automatic") : rank == null ? species : $"{species}/{rank}";
            if (!GroundCombatContext.TrySpawnHostileAt(world, address, species, rank, out var spawned, out var reason))
            {
                Print(Loc.T("Spawn ({0}): failed, {1}", label, reason));
                return;
            }
            Print(Loc.T("Spawn ({0}): {1} at ({2}, {3})", label, spawned, address.i, address.j));
            Log.Info($"{LogPrefix} panel spawn: {label} spawned={spawned} at=({address.i},{address.j})");
        }

        private void DrawCombatTab()
        {
            var s = _s!;
            if (!_inCombat)
            {
                GUILayout.Label(Loc.T("These actions are available during a ground combat mission."), s.MutedLabel);
                return;
            }

            GUILayout.Label(Loc.T("Immediate actions"), s.Section);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Stun all aliens"), s.Button))
                Defer(() => RunCommand("stunall"));
            if (GUILayout.Button(Loc.T("Kill all aliens"), s.DangerButton))
                Defer(() => RunCommand("killall"));
            if (GUILayout.Button(Loc.T("Reload the selected unit"), s.Button))
                Defer(() => RunCommand("reload"));
            if (GUILayout.Button(Loc.T("Heal the selected unit"), s.Button))
                Defer(HealSelectedUnit);
            if (GUILayout.Button(_xrayOn ? Loc.T("X-ray: on") : Loc.T("X-ray: off"), _xrayOn ? s.AccentButton : s.Button))
                Defer(() => RunCommand("xray"));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(Loc.T("Selected unit: {0}", _selectedCombatant), s.Label);

            GUILayout.Space(6);
            GUILayout.Label(Loc.T("Actions on a target"), s.Section);
            GUILayout.Label(
                Loc.T("Pick an action, hover the target on the map, then press {0}. The action stays armed to chain several targets; Esc to stop.", Hotkeys.Label(HotkeyAction.Target)),
                s.MutedLabel
            );
            GUILayout.BeginHorizontal();
            foreach (var (action, label) in TargetActions)
            {
                var armed = _targetAction == action;
                var style = armed ? s.AccentButton : action == TargetAction.Kill ? s.DangerButton : s.Button;
                var value = action;
                if (GUILayout.Button(Loc.T(label), style))
                    Defer(() => ArmTarget(armed ? TargetAction.None : value));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            var armedLabel = TargetActions.FirstOrDefault(a => a.Action == _targetAction).Label;
            GUILayout.Label(
                _targetAction == TargetAction.None
                    ? Loc.T("No action armed.")
                    : Loc.T("<color=#ffd166><b>Armed: {0}</b></color> · hovered target: {1} · <b>{2}</b> to apply, <b>Esc</b> to stop", Loc.T(armedLabel), _hovered, Hotkeys.Label(HotkeyAction.Target)),
                s.Label
            );

            GUILayout.Space(6);
            GUILayout.Label(Loc.T("Alien to spawn"), s.Section);
            if (_species.Count == 0)
            {
                GUILayout.Label(Loc.T("Species list unavailable: automatic mode copies an alien already on the map."), s.MutedLabel);
                return;
            }
            var speciesLabels = new[] { Loc.T("Automatic") }.Concat(_species).ToArray();
            var newSpecies = GUILayout.SelectionGrid(_speciesIndex, speciesLabels, 6, s.Tab);
            if (newSpecies != _speciesIndex)
                Defer(() =>
                {
                    _speciesIndex = newSpecies;
                    _rankIndex = 0;
                });
            if (_ranks.Count > 0)
            {
                GUILayout.Label(Loc.T("Rank"), s.Label);
                var rankLabels = new[] { Loc.T("Automatic") }.Concat(_ranks).ToArray();
                var newRank = GUILayout.SelectionGrid(_rankIndex, rankLabels, 6, s.Tab);
                if (newRank != _rankIndex)
                    Defer(() => _rankIndex = newRank);
            }
        }

        private void ArmTarget(TargetAction action)
        {
            _targetAction = action;
            GUIUtility.keyboardControl = 0;
            if (action == TargetAction.None)
                Print(Loc.T("Aiming: stopped"));
            else
                Print(Loc.T("Aiming: {0}. Hover the target and press {1}.", Loc.T(TargetActions.First(a => a.Action == action).Label), Hotkeys.Label(HotkeyAction.Target)));
        }

        private static string EntityLabel(Entity entity) =>
            entity.HasName() && !string.IsNullOrWhiteSpace(entity.Name().value) ? entity.Name().value : entity.ToString();
    }
}
