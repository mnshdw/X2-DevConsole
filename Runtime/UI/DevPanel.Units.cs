using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Common.Components;
using DevConsole.Runtime.Commands;
using DevConsole.Runtime.Stats;
using UnityEngine;
using Xenonauts.Common.Stats;
using Xenonauts.Strategy.Components;
using Event = UnityEngine.Event;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    // Soldats / Avions tabs.
    //
    // List view: a table of the team with its state (injured, in the medical bay, damaged,
    // refuelling...), filters (text, base, state, role), sorting, check boxes and bulk actions
    // (heal / repair the selection or everyone who needs it, stats for the selection).
    // Detail view: one soldier or aircraft, its stats and restore buttons.
    // Avions also spawns new aircraft (same code path as `aircraft add`).
    public partial class DevPanel
    {
        private static readonly int[] StatSteps = { -5, -1, 1, 5 };

        private static readonly Dictionary<string, string> StatLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["timeunits"] = "Time units",
            ["health"] = "Health",
            ["accuracy"] = "Accuracy",
            ["strength"] = "Strength",
            ["reflexes"] = "Reflexes",
            ["bravery"] = "Bravery",
            ["psi"] = "Psi",
            ["capacity"] = "Capacity",
            ["defence"] = "Defence",
            ["weight"] = "Weight",
            ["fuel"] = "Fuel",
            ["armor"] = "Armour",
            ["speed"] = "Speed",
            ["turnspeed"] = "Agility",
        };

        // English labels, translated when drawn.
        private static readonly string[] SoldierCareFilters = { "All", "Injured", "In the medical bay", "Fit" };
        private static readonly string[] AircraftCareFilters = { "All", "Needs repair or fuel", "Damaged", "Ready" };
        // Rank -> (English label, order for sorting). Non-combat ranks get order 0.
        private static readonly Dictionary<string, (string Label, int Order)> RankLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Private"] = ("Private", 1),
            ["Corporal"] = ("Corporal", 2),
            ["Sergeant"] = ("Sergeant", 3),
            ["SergeantMajor"] = ("Sergeant Major", 4),
            ["Lieutenant"] = ("Lieutenant", 5),
            ["Captain"] = ("Captain", 6),
            ["Major"] = ("Major", 7),
            ["Colonel"] = ("Colonel", 8),
            ["Commander"] = ("Commander", 9),
            ["Engineer"] = ("Engineer", 0),
            ["Scientist"] = ("Scientist", 0),
            ["Pilot"] = ("Pilot", 0),
        };

        // Fallback personnel kind from the rank, for an actor without the components KindOf reads;
        // anything else is a soldier.
        private static readonly Dictionary<string, string> KindByRank = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Engineer"] = "Engineers",
            ["Scientist"] = "Scientists",
            ["Pilot"] = "Pilots",
            ["sentrygun"] = VehicleKind,
            ["mars"] = VehicleKind,
            ["ares"] = VehicleKind,
        };

        private const string SoldierKind = "Soldiers";
        private const string VehicleKind = "Vehicles";

        // The game's own classification: sentry guns, MARS and ARES carry the mechanical
        // assignment state machine (and a "Soldier" division); scientists and engineers have the
        // "civilian" rank, so only their division tells them apart.
        private static string KindOf(Entity entity, string rank)
        {
            try
            {
                if (entity.Has<MechanicalActorAssignmentStateMachineComponent>())
                    return VehicleKind;
                if (entity.Has<DivisionTypeComponent>())
                {
                    switch (entity.Get<DivisionTypeComponent>().value)
                    {
                        case DivisionTypeComponent.Type.Scientist:
                            return "Scientists";
                        case DivisionTypeComponent.Type.Engineer:
                            return "Engineers";
                        case DivisionTypeComponent.Type.Pilot:
                            return "Pilots";
                        case DivisionTypeComponent.Type.Soldier:
                        case DivisionTypeComponent.Type.Officer:
                            return SoldierKind;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"{LogPrefix} panel personnel kind failed: {ex.Message}");
            }
            return KindByRank.TryGetValue(rank, out var kind) ? kind : SoldierKind;
        }

        // Sort columns.
        private const int ColName = 0, ColProfile = 1, ColRank = 2, ColBase = 3, ColHealth = 4, ColAccuracy = 5, ColState = 6;
        private const int ColHull = 1, ColFuel = 2, ColAircraftState = 3, ColAircraftBase = 4;

        private sealed class UnitRow
        {
            public Entity Entity = null!;
            public string Name = "";
            public string Role = "";
            public string Rank = "";
            public int RankOrder;
            public string Kind = SoldierKind;
            public string Base = "";
            public float Health;
            public float HealthMax;
            public float Health01;
            public float Accuracy;
            public float Fuel01 = -1f;
            public UnitCare.Care Care;
            public string Status = "";
            public string StatusDetail = ""; // already translated, eg. days left before a replacement
        }

        private sealed class StatRow
        {
            public StatEntry Entry;
            public string Label = "";
            public float Value;
        }

        private sealed class UnitFilters
        {
            public int Base; // 0 = all
            public int Care; // index in *CareFilters
            public int Role; // 0 = all, else index + 1 in _roles
            public string Kind = SoldierKind; // "" = every kind
            public int Sort; // Col* constant
            public bool Desc;
        }

        private readonly List<UnitRow> _units = new();
        private readonly List<UnitRow> _visibleUnits = new();
        private readonly List<Entity> _navUnits = new();
        private readonly List<StatRow> _stats = new();
        private readonly List<string> _roles = new();
        private readonly List<string> _kinds = new();
        private readonly HashSet<Entity> _checkedSoldiers = new();
        private readonly HashSet<Entity> _checkedAircraft = new();
        private readonly UnitFilters _soldierFilters = new();
        private readonly UnitFilters _aircraftFilters = new();
        private Entity? _selectedSoldier;
        private Entity? _selectedAircraft;
        private string _selectedUnitName = "";
        private string _selectedUnitStatus = "";
        private readonly Dictionary<string, string> _statInputs = new(StringComparer.OrdinalIgnoreCase);
        private string _allStatsInput = "5";
        private string _bulkStatsInput = "5";
        private bool _showAircraftAdd;
        private Vector2 _unitScroll;
        private Vector2 _statScroll;

        private readonly List<string> _aircraftTypes = new();
        private readonly List<string> _aircraftTypeLabels = new(); // same order, translated names
        private int _aircraftTypeIndex;
        private int _aircraftBaseIndex; // 0 = first base with a free hangar
        private string _firstFreeHangarBase = "";

        // ---------------------------------------------------------------- data

        private void RefreshUnits(World world, bool aircraft)
        {
            _units.Clear();
            _stats.Clear();
            var bases = aircraft ? new Dictionary<Entity, string>() : UnitCare.SoldierBases(world, _bases, _baseNames);
            var source = aircraft ? StrategyContext.EnumerateAircraft(world) : StrategyContext.EnumerateActors(world);
            foreach (Entity entity in source)
            {
                if (!entity.HasName() || string.IsNullOrWhiteSpace(entity.Name().value))
                    continue;
                if (aircraft ? !UnitCare.IsAircraftInService(entity) : !UnitCare.IsInTeam(entity))
                    continue;
                var row = new UnitRow { Entity = entity, Name = entity.Name().value };
                if (aircraft)
                {
                    row.Care = UnitCare.AircraftCare(entity, out row.Status, out var daysLeft);
                    if (daysLeft >= 0)
                        row.StatusDetail = Loc.T("{0} d left", daysLeft);
                    row.Base = UnitCare.AircraftBase(entity);
                    row.Health01 = UnitCare.Ratio(entity, typeof(HitPoints));
                    row.Fuel01 = UnitCare.Ratio(entity, typeof(Xenonauts.Strategy.Components.Fuel));
                    if (entity.HasHitPoints())
                    {
                        row.Health = entity.HitPoints().Value;
                        row.HealthMax = entity.HitPoints().Maximum;
                    }
                }
                else
                {
                    row.Care = UnitCare.SoldierCare(entity, out row.Status);
                    row.Health = UnitCare.Health(entity);
                    row.HealthMax = UnitCare.FullHealth(entity);
                    row.Health01 = row.HealthMax > 0f ? Mathf.Clamp01(row.Health / row.HealthMax) : 1f;
                    row.Accuracy = StrategyContext.ReadStat(entity, typeof(Accuracy), false) ?? 0f;
                    row.Role = ProfileName(entity);
                    var rank = entity.HasRank() ? RankKey(entity.Rank().value) : "";
                    row.Rank = RankLabels.TryGetValue(rank, out var label) ? label.Label : rank;
                    row.RankOrder = RankLabels.TryGetValue(rank, out label) ? label.Order : 0;
                    row.Kind = KindOf(entity, rank);
                    row.Base = bases.TryGetValue(entity, out var baseName) ? baseName : "";
                }
                _units.Add(row);
            }

            if (!aircraft)
            {
                _kinds.Clear();
                var kindOrder = new[] { SoldierKind, VehicleKind, "Scientists", "Engineers", "Pilots" };
                _kinds.AddRange(
                    _units.Select(u => u.Kind).Distinct()
                        .OrderBy(k => Array.IndexOf(kindOrder, k) is var i && i >= 0 ? i : int.MaxValue)
                        .ThenBy(k => k, StringComparer.Ordinal)
                );
                if (_soldierFilters.Kind.Length > 0 && !_kinds.Contains(_soldierFilters.Kind))
                    _soldierFilters.Kind = "";
                _roles.Clear();
                _roles.AddRange(
                    _units.Select(u => u.Role).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                );
            }

            var alive = new HashSet<Entity>(_units.Select(u => u.Entity));
            (aircraft ? _checkedAircraft : _checkedSoldiers).RemoveWhere(e => !alive.Contains(e));

            var selected = aircraft ? _selectedAircraft : _selectedSoldier;
            if (selected != null && !alive.Contains(selected))
                selected = null;
            if (aircraft)
                _selectedAircraft = selected;
            else
                _selectedSoldier = selected;

            if (selected != null)
            {
                _selectedUnitName = selected.Name().value;
                _selectedUnitStatus = _units.First(u => u.Entity == selected).Status;
                var table = aircraft ? AircraftStatTable.All : SoldierStatTable.All;
                foreach (var entry in table)
                {
                    var value = StrategyContext.ReadStat(selected, entry.ReadType, entry.ReadMaximum);
                    if (value == null)
                        continue;
                    _stats.Add(new StatRow { Entry = entry, Label = StatLabel(entry.Name), Value = value.Value });
                }
            }

            if (aircraft)
            {
                _firstFreeHangarBase = "";
                for (int i = 0; i < _bases.Count; i++)
                {
                    if (StrategyContext.FindEmptyHangarInGeoBase(world, _bases[i]) != null)
                    {
                        _firstFreeHangarBase = _baseNames[i];
                        break;
                    }
                }
            }
            if (aircraft && _aircraftTypes.Count == 0)
            {
                _aircraftTypes.AddRange(StrategyContext.ListAircraftTypeNames(world, out _));
                var labels = StrategyContext.AircraftTypeLabels(world);
                _aircraftTypeLabels.Clear();
                _aircraftTypeLabels.AddRange(_aircraftTypes.Select(t => labels.TryGetValue(t, out var l) ? l : t));
            }
            _aircraftTypeIndex = Mathf.Clamp(_aircraftTypeIndex, 0, Mathf.Max(0, _aircraftTypes.Count - 1));
            _aircraftBaseIndex = Mathf.Clamp(_aircraftBaseIndex, 0, _bases.Count);
            _soldierFilters.Base = Mathf.Clamp(_soldierFilters.Base, 0, _bases.Count);
            _aircraftFilters.Base = Mathf.Clamp(_aircraftFilters.Base, 0, _bases.Count);
            _soldierFilters.Role = Mathf.Clamp(_soldierFilters.Role, 0, _roles.Count);
        }

        // Called at Layout only, so the rows stay identical for the Repaint pass.
        private void BuildVisibleUnits(bool aircraft)
        {
            _visibleUnits.Clear();
            var f = aircraft ? _aircraftFilters : _soldierFilters;
            var baseName = f.Base > 0 && f.Base - 1 < _baseNames.Count ? _baseNames[f.Base - 1] : null;
            var role = !aircraft && f.Role > 0 && f.Role - 1 < _roles.Count ? _roles[f.Role - 1] : null;
            foreach (var unit in _units)
            {
                if (!MatchesText(unit.Name) && !MatchesText(unit.Role) && !MatchesText(unit.Rank) && !MatchesText(unit.Base))
                    continue;
                if (baseName != null && unit.Base != baseName)
                    continue;
                if (role != null && !string.Equals(unit.Role, role, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!aircraft && f.Kind.Length > 0 && unit.Kind != f.Kind)
                    continue;
                var keep = f.Care switch
                {
                    1 => unit.Care != UnitCare.Care.Fine,
                    2 => unit.Care == UnitCare.Care.Serious,
                    3 => unit.Care == UnitCare.Care.Fine,
                    _ => true,
                };
                if (keep)
                    _visibleUnits.Add(unit);
            }

            Comparison<UnitRow> byName = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            Comparison<UnitRow> order = aircraft
                ? f.Sort switch
                {
                    ColHull => (a, b) => a.Health01.CompareTo(b.Health01),
                    ColFuel => (a, b) => a.Fuel01.CompareTo(b.Fuel01),
                    ColAircraftState => (a, b) => a.Care.CompareTo(b.Care),
                    ColAircraftBase => (a, b) => string.Compare(a.Base, b.Base, StringComparison.OrdinalIgnoreCase),
                    _ => byName,
                }
                : f.Sort switch
                {
                    ColProfile => (a, b) => string.Compare(a.Role, b.Role, StringComparison.OrdinalIgnoreCase),
                    ColRank => (a, b) => a.RankOrder.CompareTo(b.RankOrder),
                    ColBase => (a, b) => string.Compare(a.Base, b.Base, StringComparison.OrdinalIgnoreCase),
                    ColHealth => (a, b) => a.Health01.CompareTo(b.Health01),
                    ColAccuracy => (a, b) => a.Accuracy.CompareTo(b.Accuracy),
                    ColState => (a, b) => a.Care.CompareTo(b.Care),
                    _ => byName,
                };
            _visibleUnits.Sort((a, b) =>
            {
                var c = order(a, b);
                if (f.Desc)
                    c = -c;
                return c != 0 ? c : byName(a, b);
            });
        }

        // Profile ("Sniper", "Assaut"...): the loadout profile the player assigned to the soldier.
        private static string ProfileName(Entity actor)
        {
            if (!actor.HasAssignedLoadoutProfile())
                return "";
            var profile = actor.AssignedLoadoutProfile().Value;
            return profile != null && profile.IsAlive() && profile.HasName() ? profile.Name().value ?? "" : "";
        }

        private static string RankKey(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            var cut = value!.LastIndexOfAny(new[] { '.', '/', ':' });
            return (cut >= 0 ? value.Substring(cut + 1) : value).Replace("_", "").Replace(" ", "");
        }

        // ---------------------------------------------------------------- drawing

        private void DrawUnitsTab(bool aircraft)
        {
            var selected = aircraft ? _selectedAircraft : _selectedSoldier;
            if (selected != null)
            {
                DrawUnitDetail(selected, aircraft);
                return;
            }
            if (Event.current.type == EventType.Layout)
                BuildVisibleUnits(aircraft);
            DrawUnitFilters(aircraft);
            DrawBulkActions(aircraft);
            DrawUnitTable(aircraft);
        }

        private void DrawUnitFilters(bool aircraft)
        {
            var s = _s!;
            var f = aircraft ? _aircraftFilters : _soldierFilters;

            if (aircraft)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button((_showAircraftAdd ? "▼ " : "► ") + Loc.T("Add an aircraft"), s.Button))
                    Defer(() => _showAircraftAdd = !_showAircraftAdd);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                if (_showAircraftAdd)
                    DrawAircraftAdd();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("Search"), s.Label, GUILayout.Width(80));
            _filter = GUILayout.TextField(_filter, 40, s.Field, GUILayout.Width(200));
            if (!aircraft && _kinds.Count > 1)
            {
                GUILayout.Space(16);
                var kinds = new[] { "" }.Concat(_kinds).ToArray();
                var current = Math.Max(0, Array.IndexOf(kinds, f.Kind));
                var chosen = GUILayout.Toolbar(current, kinds.Select(k => Loc.T(k.Length == 0 ? "All" : k)).ToArray(), s.Tab);
                if (chosen != current)
                    Defer(() => f.Kind = kinds[chosen]);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("State"), s.Label, GUILayout.Width(80));
            var cares = (aircraft ? AircraftCareFilters : SoldierCareFilters).Select(c => Loc.T(c)).ToArray();
            var care = GUILayout.Toolbar(Mathf.Clamp(f.Care, 0, cares.Length - 1), cares, s.Tab);
            if (care != f.Care)
                Defer(() => f.Care = care);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Base and profile pickers are drop-downs: they fit however many bases or profiles exist.
            var baseLabels = new[] { Loc.T("All bases") }.Concat(_baseNames).ToArray();
            if (aircraft)
            {
                if (_bases.Count <= 1)
                    return;
                GUILayout.BeginHorizontal();
                DropdownButton("aircraft-filter-base", Loc.T("Base"), f.Base, baseLabels);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                DropdownList("aircraft-filter-base", f.Base, baseLabels, i => f.Base = i);
                return;
            }

            var roleLabels = new[] { Loc.T("All profiles") }.Concat(_roles).ToArray();
            GUILayout.BeginHorizontal();
            if (_bases.Count > 1)
                DropdownButton("soldier-base", Loc.T("Base"), f.Base, baseLabels);
            if (_roles.Count > 0)
            {
                GUILayout.Space(16);
                DropdownButton("soldier-profile", Loc.T("Profile"), f.Role, roleLabels);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            DropdownList("soldier-base", f.Base, baseLabels, i => f.Base = i);
            DropdownList("soldier-profile", f.Role, roleLabels, i => f.Role = i);
        }

        private void UnitHeader(UnitFilters f, int column, string label, float width)
        {
            if (SortHeader(label, f.Sort == column, f.Desc, width))
                Defer(() =>
                {
                    if (f.Sort == column)
                        f.Desc = !f.Desc;
                    else
                    {
                        f.Sort = column;
                        // Best first for accuracy, worst state first; otherwise A→Z / low→high.
                        f.Desc = column == ColAccuracy || column == ColState || column == ColAircraftState && f == _aircraftFilters;
                    }
                });
        }

        private void DrawBulkActions(bool aircraft)
        {
            var s = _s!;
            var checkedSet = aircraft ? _checkedAircraft : _checkedSoldiers;
            var needCare = _units.Where(u => u.Care != UnitCare.Care.Fine).Select(u => u.Entity).ToList();
            // Only checked rows the filters show: a row hidden by a filter (eg. a scientist under
            // "Soldiers") is never changed by a bulk action, even if it was checked before.
            var selection = _visibleUnits.Where(u => checkedSet.Contains(u.Entity)).Select(u => u.Entity).ToList();
            var visible = _visibleUnits.Select(u => u.Entity).ToList();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("Selected: {0}", selection.Count), s.Value, GUILayout.Width(110));
            if (GUILayout.Button(Loc.T("Check the {0} shown", visible.Count), s.Button))
                Defer(() => checkedSet.UnionWith(visible));
            if (GUILayout.Button(Loc.T("Uncheck all"), s.Button))
                Defer(() => checkedSet.Clear());
            GUILayout.FlexibleSpace();
            var careLabel = aircraft ? Loc.T("Repair and refuel all ({0})", needCare.Count) : Loc.T("Heal all injured ({0})", needCare.Count);
            if (GUILayout.Button(careLabel, needCare.Count > 0 ? s.AccentButton : s.Button) && needCare.Count > 0)
                Defer(() => CareFor(needCare, aircraft));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("Selection:"), s.Label, GUILayout.Width(140));
            if (GUILayout.Button(aircraft ? Loc.T("Repair and refuel") : Loc.T("Heal"), s.Button) && selection.Count > 0)
                Defer(() => CareFor(selection, aircraft));
            if (!aircraft)
            {
                GUILayout.Space(16);
                GUILayout.Label(Loc.T("Main stats"), s.Label, GUILayout.Width(125));
                _bulkStatsInput = GUILayout.TextField(_bulkStatsInput, 6, s.Field, GUILayout.Width(60));
                if (GUILayout.Button(Loc.T("Add"), s.Button, GUILayout.Width(80)) && selection.Count > 0)
                {
                    var raw = _bulkStatsInput;
                    Defer(() => ApplyBulkStats(selection, raw));
                }
                if (GUILayout.Button(Loc.T("Set"), s.Button, GUILayout.Width(80)) && selection.Count > 0)
                {
                    var raw = _bulkStatsInput;
                    Defer(() => SetStatsFromText(selection, MainStatEntries(), raw));
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawUnitTable(bool aircraft)
        {
            var s = _s!;
            var checkedSet = aircraft ? _checkedAircraft : _checkedSoldiers;

            var f = aircraft ? _aircraftFilters : _soldierFilters;
            GUILayout.Space(2);
            GUILayout.BeginHorizontal();
            GUILayout.Space(40);
            UnitHeader(f, ColName, Loc.T("Name"), 160);
            if (aircraft)
            {
                UnitHeader(f, ColAircraftBase, Loc.T("Base"), 100);
                UnitHeader(f, ColHull, Loc.T("Hull"), 140);
                UnitHeader(f, ColFuel, Loc.T("Fuel"), 140);
                UnitHeader(f, ColAircraftState, Loc.T("State"), 220);
            }
            else
            {
                UnitHeader(f, ColProfile, Loc.T("Profile"), 100);
                UnitHeader(f, ColRank, Loc.T("Rank"), 95);
                UnitHeader(f, ColBase, Loc.T("Base"), 85);
                UnitHeader(f, ColHealth, Loc.T("Health"), 130);
                UnitHeader(f, ColAccuracy, Loc.T("Acc."), 45);
                UnitHeader(f, ColState, Loc.T("State"), 130);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            _unitScroll = GUILayout.BeginScrollView(_unitScroll, GUILayout.ExpandHeight(true));
            foreach (var unit in _visibleUnits)
            {
                var target = unit.Entity;
                GUILayout.BeginHorizontal(s.Row);
                var isChecked = checkedSet.Contains(target);
                if (GUILayout.Toggle(isChecked, "", GUILayout.Width(26)) != isChecked)
                    Defer(() =>
                    {
                        if (!checkedSet.Remove(target))
                            checkedSet.Add(target);
                    });
                if (GUILayout.Button(unit.Name, s.Label, GUILayout.Width(160)))
                    Defer(() => OpenDetail(target, aircraft));
                if (aircraft)
                {
                    GUILayout.Label(unit.Base.Length > 0 ? unit.Base : "—", s.MutedLabel, GUILayout.Width(100));
                    Gauge(unit.Health01, $"{unit.Health:0}/{unit.HealthMax:0}", 140);
                    Gauge(unit.Fuel01, unit.Fuel01 < 0f ? "—" : $"{unit.Fuel01 * 100f:0} %", 140);
                }
                else
                {
                    GUILayout.Label(unit.Role.Length > 0 ? unit.Role : "—", s.Label, GUILayout.Width(100));
                    GUILayout.Label(unit.Rank.Length > 0 ? Loc.T(unit.Rank) : "—", s.MutedLabel, GUILayout.Width(95));
                    GUILayout.Label(unit.Base.Length > 0 ? unit.Base : "—", s.MutedLabel, GUILayout.Width(85));
                    Gauge(unit.Health01, $"{unit.Health:0}/{unit.HealthMax:0}", 130);
                    GUILayout.Label(unit.Accuracy.ToString("0"), s.Value, GUILayout.Width(45));
                }
                GUILayout.Label(StatusText(unit), s.Label, GUILayout.Width(aircraft ? 220 : 130));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(Loc.T("Sheet"), s.Button, GUILayout.Width(64)))
                    Defer(() => OpenDetail(target, aircraft));
                GUILayout.EndHorizontal();
            }
            if (_visibleUnits.Count == 0)
                GUILayout.Label(
                    _units.Count == 0 ? (aircraft ? Loc.T("No aircraft.") : Loc.T("No soldier.")) : Loc.T("Nothing matches these filters."),
                    s.MutedLabel
                );
            GUILayout.EndScrollView();
            GUILayout.Label(
                Loc.T("{0} shown out of {1}. Click a column title to sort, a name to open the sheet.", _visibleUnits.Count, _units.Count),
                s.MutedLabel
            );
        }

        private void Gauge(float value01, string text, float width)
        {
            GUILayout.BeginHorizontal(GUILayout.Width(width));
            if (value01 < 0f)
                GUILayout.Space(70);
            else
                ProgressBar(value01, 70);
            GUILayout.Label(text, _s!.MutedLabel, GUILayout.Width(width - 74));
            GUILayout.EndHorizontal();
        }

        private static string StatusText(UnitRow unit)
        {
            var text = unit.StatusDetail.Length > 0 ? $"{Loc.T(unit.Status)} · {unit.StatusDetail}" : Loc.T(unit.Status);
            return unit.Care switch
            {
                UnitCare.Care.Serious => $"<color=#ff7b7b>{text}</color>",
                UnitCare.Care.Minor => $"<color=#ffd166>{text}</color>",
                _ => $"<color=#6ccf85>{text}</color>",
            };
        }

        // Order of the ‹ › buttons on a sheet: the list as filtered and sorted, grouped by base in
        // the order of the base picker, so the next soldier stays in the same base until its last
        // one. A unit hidden by the filters navigates through the whole team instead.
        private void BuildNavOrder(Entity current, bool aircraft)
        {
            BuildVisibleUnits(aircraft);
            var rows = _visibleUnits.Any(u => u.Entity == current) ? _visibleUnits : _units;
            int BaseOrder(UnitRow u)
            {
                var i = u.Base.Length > 0 ? _baseNames.IndexOf(u.Base) : -1;
                return i >= 0 ? i : int.MaxValue;
            }
            _navUnits.Clear();
            // OrderBy is stable: inside a base the list's own order is kept.
            _navUnits.AddRange(rows.OrderBy(BaseOrder).Select(u => u.Entity));
        }

        private void DrawUnitNav(Entity unit, bool aircraft)
        {
            var s = _s!;
            var index = _navUnits.IndexOf(unit);
            var count = _navUnits.Count;
            GUI.enabled = count > 1;
            if (GUILayout.Button("‹", s.Button, GUILayout.Width(34)))
            {
                var prev = _navUnits[index <= 0 ? count - 1 : index - 1];
                Defer(() => OpenDetail(prev, aircraft));
            }
            GUI.enabled = true;
            GUILayout.Label(_selectedUnitName, s.Title);
            GUI.enabled = count > 1;
            if (GUILayout.Button("›", s.Button, GUILayout.Width(34)))
            {
                var next = _navUnits[index < 0 || index >= count - 1 ? 0 : index + 1];
                Defer(() => OpenDetail(next, aircraft));
            }
            GUI.enabled = true;
            GUILayout.Space(8);
            var row = _units.FirstOrDefault(u => u.Entity == unit);
            var where = row != null && row.Base.Length > 0 ? row.Base + " · " : "";
            if (index >= 0)
                GUILayout.Label($"{where}{index + 1}/{count}", s.MutedLabel);
        }

        private void DrawUnitDetail(Entity unit, bool aircraft)
        {
            var s = _s!;
            if (Event.current.type == EventType.Layout)
                BuildNavOrder(unit, aircraft);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("← " + Loc.T("Back to the list"), s.Button))
                Defer(() => CloseDetail(aircraft));
            GUILayout.Space(12);
            DrawUnitNav(unit, aircraft);
            GUILayout.Space(8);
            GUILayout.Label(Loc.T(_selectedUnitStatus), s.MutedLabel);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            DrawRestoreButtons(unit, aircraft);
            GUILayout.Label(Loc.T("Stats"), s.Section);
            _statScroll = GUILayout.BeginScrollView(_statScroll, GUILayout.ExpandHeight(true));
            foreach (var row in _stats)
                DrawStatRow(unit, row);
            if (!aircraft)
                DrawAllStatsRow(unit);
            GUILayout.EndScrollView();
            GUILayout.Label(
                Loc.T("The buttons add or remove points. Add adds the typed value (eg. 10 or -10); Set gives the stat exactly that value (eg. 80)."),
                s.MutedLabel
            );
            GUILayout.Label(Loc.T("‹ ›: previous or next in the list order (soldiers base by base)."), s.MutedLabel);
        }

        private void OpenDetail(Entity target, bool aircraft)
        {
            if (aircraft)
                _selectedAircraft = target;
            else
                _selectedSoldier = target;
            _statInputs.Clear();
            _statScroll = Vector2.zero;
        }

        private void CloseDetail(bool aircraft)
        {
            if (aircraft)
                _selectedAircraft = null;
            else
                _selectedSoldier = null;
            _statInputs.Clear();
        }

        private void DrawRestoreButtons(Entity unit, bool aircraft)
        {
            var s = _s!;
            GUILayout.BeginHorizontal();
            var actions = aircraft
                ? new[] { ("Repair", "health"), ("Refuel", "fuel"), ("Armour", "armor"), ("Restore all", "all") }
                : new[] { ("Heal", "health"), ("Restore TUs", "timeunits"), ("Restore all", "all") };
            foreach (var (label, stat) in actions)
            {
                var style = stat == "all" ? s.AccentButton : s.Button;
                if (GUILayout.Button(Loc.T(label), style))
                    Defer(() => Restore(unit, aircraft, stat));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawStatRow(Entity unit, StatRow row)
        {
            var s = _s!;
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(row.Label, s.Label, GUILayout.Width(150));
            GUILayout.Label(row.Value.ToString("0"), s.Value, GUILayout.Width(55));
            GUILayout.Space(10);
            foreach (var step in StatSteps)
            {
                var delta = step;
                if (GUILayout.Button(step > 0 ? $"+{step}" : $"−{-step}", s.Button, GUILayout.Width(44)))
                    Defer(() => ApplyStats(unit, new[] { row.Entry }, delta));
            }
            GUILayout.Space(10);
            _statInputs.TryGetValue(row.Entry.Name, out var input);
            input = GUILayout.TextField(input ?? "", 6, s.Field, GUILayout.Width(60));
            _statInputs[row.Entry.Name] = input;
            var entries = new[] { row.Entry };
            if (GUILayout.Button(Loc.T("Add"), s.Button, GUILayout.Width(80)))
            {
                var raw = input;
                Defer(() => ApplyStatsFromText(unit, entries, raw));
            }
            if (GUILayout.Button(Loc.T("Set"), s.AccentButton, GUILayout.Width(80)))
            {
                var raw = input;
                Defer(() => SetStatsFromText(new List<Entity> { unit }, entries, raw));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawAllStatsRow(Entity unit)
        {
            var s = _s!;
            GUILayout.Space(4);
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("All main stats"), s.Label, GUILayout.Width(225));
            GUILayout.Space(10);
            _allStatsInput = GUILayout.TextField(_allStatsInput, 6, s.Field, GUILayout.Width(60));
            var entries = MainStatEntries();
            if (GUILayout.Button(Loc.T("Add"), s.Button, GUILayout.Width(80)))
            {
                var raw = _allStatsInput;
                Defer(() => ApplyStatsFromText(unit, entries, raw));
            }
            if (GUILayout.Button(Loc.T("Set"), s.AccentButton, GUILayout.Width(80)))
            {
                var raw = _allStatsInput;
                Defer(() => SetStatsFromText(new List<Entity> { unit }, entries, raw));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(Loc.T("TUs, health, accuracy, strength, reflexes and bravery."), s.MutedLabel);
        }

        private void DrawAircraftAdd()
        {
            var s = _s!;
            GUILayout.Label(Loc.T("Add an aircraft (no cost, no research)"), s.Section);
            if (_aircraftTypes.Count == 0)
            {
                GUILayout.Label(Loc.T("No aircraft type found."), s.MutedLabel);
                return;
            }
            var typeLabels = _aircraftTypeLabels.Count == _aircraftTypes.Count ? _aircraftTypeLabels.ToArray() : _aircraftTypes.ToArray();
            var type = GUILayout.SelectionGrid(_aircraftTypeIndex, typeLabels, 3, s.Tab);
            if (type != _aircraftTypeIndex)
                Defer(() => _aircraftTypeIndex = type);
            GUILayout.BeginHorizontal();
            // The default names the base it resolves to, so "first free hangar" is never a guess.
            var firstFree = _firstFreeHangarBase.Length > 0
                ? Loc.T("First free hangar ({0})", _firstFreeHangarBase)
                : Loc.T("First free hangar (none free)");
            var baseLabels = new[] { firstFree }.Concat(_baseNames).ToArray();
            DropdownButton("aircraft-base", Loc.T("Base"), _aircraftBaseIndex, baseLabels);
            GUILayout.Space(16);
            if (GUILayout.Button(Loc.T("Add"), s.AccentButton, GUILayout.Width(110)))
            {
                var typeName = _aircraftTypes[Mathf.Clamp(_aircraftTypeIndex, 0, _aircraftTypes.Count - 1)];
                var baseName = _aircraftBaseIndex > 0 && _aircraftBaseIndex - 1 < _baseNames.Count ? _baseNames[_aircraftBaseIndex - 1] : null;
                Defer(() => AddAircraft(typeName, baseName));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            DropdownList("aircraft-base", _aircraftBaseIndex, baseLabels, i => _aircraftBaseIndex = i);
            GUILayout.Label(Loc.T("The chosen base needs an empty hangar."), s.MutedLabel);
            Separator();
        }

        // ---------------------------------------------------------------- actions

        private static StatEntry[] MainStatEntries() => SoldierStatTable.All.Where(e => e.IncludedInAll).ToArray();

        private void CareFor(List<Entity> units, bool aircraft)
        {
            if (_host == null)
                return;
            BuiltinCommands.WarnOnce(_host);
            int done = 0, already = 0, replaced = 0, stuck = 0;
            foreach (var unit in units)
            {
                if (!unit.IsAlive())
                    continue;
                bool changed;
                if (aircraft)
                {
                    var before = UnitCare.AircraftCare(unit, out _);
                    var replacing = UnitCare.IsReplacing(unit);
                    var finished = replacing && UnitCare.FinishReplacement(unit);
                    if (replacing && !finished)
                        stuck++;
                    else if (finished)
                        replaced++;
                    RestoreAircraftQuietly(unit, raiseHull: !replacing || finished);
                    changed = before != UnitCare.Care.Fine;
                }
                else
                {
                    changed = UnitCare.HealSoldier(unit);
                }
                if (changed)
                    done++;
                else
                    already++;
            }
            if (aircraft)
            {
                Print(already > 0
                    ? Loc.T("Aircraft: {0} repaired and refuelled, {1} already ready", done, already)
                    : Loc.T("Aircraft: {0} repaired and refuelled", done));
                if (replaced > 0)
                    Print(Loc.T("Aircraft: {0} replacement(s) finished", replaced));
                if (stuck > 0)
                    Print(Loc.T("Aircraft: {0} replacement(s) could not be finished", stuck));
            }
            else
                Print(already > 0
                    ? Loc.T("Care: {0} soldier(s) healed, {1} already fit", done, already)
                    : Loc.T("Care: {0} soldier(s) healed", done));
            Log.Info($"{LogPrefix} panel care aircraft={aircraft} done={done} already={already} replaced={replaced} stuck={stuck}");
        }

        // The hull of an aircraft still in replacement must stay at its minimum (UnitCare.FinishReplacement).
        private static void RestoreAircraftQuietly(Entity aircraft, bool raiseHull)
        {
            if (raiseHull)
                StrategyContext.MaxStat(aircraft, typeof(HitPoints), out _);
            StrategyContext.MaxStat(aircraft, typeof(Xenonauts.Strategy.Components.Fuel), out _);
            StrategyContext.MaxStat(aircraft, typeof(AirCombatArmorComponent), out _);
        }

        private void ApplyBulkStats(List<Entity> units, string raw)
        {
            if (!Args.TryParseInt((raw ?? "").Trim(), out var delta) || delta == 0)
            {
                Print(Loc.T("Stats: \"{0}\" is not a whole number (eg. 10 or -10)", raw));
                return;
            }
            BuiltinCommands.WarnOnce(_host!);
            var entries = MainStatEntries();
            var count = 0;
            foreach (var unit in units)
            {
                if (!unit.IsAlive())
                    continue;
                var any = false;
                foreach (var entry in entries)
                    any |= StatCommand.ApplyEntry(unit, entry, delta, out _);
                if (any)
                    count++;
            }
            Print(Loc.T("Main stats {0} applied to {1} soldier(s)", $"{(delta > 0 ? "+" : "−")}{Math.Abs(delta)}", count));
            Log.Info($"{LogPrefix} panel bulk stats delta={delta} soldiers={count}");
        }

        private void ApplyStatsFromText(Entity unit, StatEntry[] entries, string raw)
        {
            if (!Args.TryParseInt((raw ?? "").Trim(), out var delta) || delta == 0)
            {
                Print(Loc.T("Stats: \"{0}\" is not a whole number (eg. 10 or -10)", raw));
                return;
            }
            ApplyStats(unit, entries, delta);
        }

        // "Set": every stat in entries gets exactly the typed value, whatever it was before.
        private void SetStatsFromText(List<Entity> units, StatEntry[] entries, string raw)
        {
            if (!Args.TryParseInt((raw ?? "").Trim(), out var value) || value < 1)
            {
                Print(Loc.T("Set: \"{0}\" is not a positive whole number (eg. 80)", raw));
                return;
            }
            BuiltinCommands.WarnOnce(_host!);
            var count = 0;
            foreach (var unit in units)
            {
                if (!unit.IsAlive())
                    continue;
                var applied = new List<string>();
                foreach (var entry in entries)
                {
                    if (StatCommand.SetEntry(unit, entry, value, out var shown))
                        applied.Add($"{StatLabel(entry.Name)} = {(shown.HasValue ? shown.Value.ToString("0") : "?")}");
                }
                if (applied.Count == 0)
                    continue;
                count++;
                var name = unit.HasName() ? unit.Name().value : unit.ToString();
                // One line per soldier for a single sheet; a summary for a bulk selection.
                if (units.Count == 1)
                    Print(Loc.T("Stats ({0}) set to {1}: {2}", name, value, string.Join(", ", applied)));
                Log.Info($"{LogPrefix} panel stat set name={name} value={value} applied=[{string.Join(", ", applied)}]");
            }
            if (units.Count != 1)
                Print(Loc.T("Main stats set to {0} for {1} soldier(s)", value, count));
            else if (count == 0)
                Print(Loc.T("Stats ({0}): no stat changed", units[0].HasName() ? units[0].Name().value : units[0].ToString()));
        }

        private void ApplyStats(Entity unit, StatEntry[] entries, int delta)
        {
            if (!unit.IsAlive())
                return;
            BuiltinCommands.WarnOnce(_host!);
            var applied = new List<string>();
            foreach (var entry in entries)
            {
                if (StatCommand.ApplyEntry(unit, entry, delta, out var shown))
                    applied.Add($"{StatLabel(entry.Name)} = {(shown.HasValue ? shown.Value.ToString("0") : "?")}");
            }
            var name = unit.HasName() ? unit.Name().value : unit.ToString();
            Print(
                applied.Count == 0
                    ? Loc.T("Stats ({0}): no stat changed", name)
                    : Loc.T("Stats ({0}) {1}: {2}", name, $"{(delta > 0 ? "+" : "−")}{Math.Abs(delta)}", string.Join(", ", applied))
            );
            Log.Info($"{LogPrefix} panel stat name={name} delta={delta} applied=[{string.Join(", ", applied)}]");
        }

        private void Restore(Entity unit, bool aircraft, string stat)
        {
            if (!unit.IsAlive() || _host == null)
                return;
            if (aircraft)
                RestoreCommand.ApplyRestoreAircraft(_host, unit, stat);
            else
                RestoreCommand.ApplyRestoreSoldier(_host, unit, stat);
        }

        private void AddAircraft(string type, string? baseName)
        {
            if (!StrategyContext.TryGetWorld(out var world))
                return;
            BuiltinCommands.WarnOnce(_host!);
            if (
                !StrategyContext.TrySpawnXenonautAircraft(
                    world,
                    type,
                    baseName,
                    out var spawned,
                    out var matchedType,
                    out var matchedBase,
                    out var reason
                )
            )
            {
                Print(Loc.T("Aircraft ({0}): failed, {1}", type, reason));
                return;
            }
            var name = spawned!.HasName() ? spawned.Name().value : spawned.ToString();
            Print(Loc.T("Aircraft added: {0} \"{1}\" at base {2}", matchedType ?? type, name, matchedBase ?? "?"));
            Log.Info($"{LogPrefix} panel aircraft add type={matchedType ?? type} base={matchedBase} entity={spawned}");
        }

        private static string StatLabel(string name) => StatLabels.TryGetValue(name, out var label) ? Loc.T(label) : name;

        private bool MatchesText(string text)
        {
            if (string.IsNullOrWhiteSpace(_appliedFilter))
                return true;
            return text.IndexOf(_appliedFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
