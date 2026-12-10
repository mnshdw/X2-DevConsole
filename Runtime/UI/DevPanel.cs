using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Artitas;
using Artitas.Core.Utils;
using Common.Content;
using DevConsole.Runtime.Commands;
using DevConsole.Runtime.Patches;
using UnityEngine;
using Event = UnityEngine.Event;
using Xenonauts.Strategy;
using Xenonauts.Strategy.Components;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    // Graphical front-end for the console commands (Alt+H by default, see Hotkeys).
    //
    // IMGUI window drawn on top of the game. All game mutations reuse the console's code paths
    // (StrategyContext, ConstructionService, PanelData, CommandRegistry), and every action is
    // also written to the console log.
    //
    // IMGUI rule followed here: data shown in the window only changes during the Layout event,
    // and button clicks are deferred to the next Layout, so the control list stays identical
    // between the Layout and the Repaint/MouseUp passes of one frame.
    [DefaultExecutionOrder(int.MinValue + 1)]
    public partial class DevPanel : MonoBehaviour
    {
        public static DevPanel? Instance { get; private set; }

        private const int WindowId = 0x58324450;
        private const float RefreshInterval = 0.5f;
        private const float BaseWidth = 940f;
        private const float BaseHeight = 700f;
        private const float ConfirmSeconds = 5f;

        private enum Tab
        {
            Resources,
            Bases,
            Research,
            Engineering,
            Soldiers,
            Aircraft,
            Panic,
            Items,
            Combat,
            Shortcuts,
        }

        private static readonly string[] TabLabels =
        {
            "Resources",
            "Bases",
            "Research",
            "Engineering",
            "Soldiers",
            "Aircraft",
            "Panic",
            "Items",
            "Combat",
            "Shortcuts",
        };

        private static readonly float[] SpeedPresets = { 1f, 2f, 5f, 10f, 50f, 100f };

        private static readonly NumberFormatInfo Numbers = new()
        {
            NumberGroupSeparator = " ",
            NumberDecimalSeparator = ",",
        };

        private bool _visible;
        private Rect _window = new(60f, 90f, BaseWidth, BaseHeight);
        private float _scale = 1f;
        private PanelStyles? _s;
        private readonly UiBlocker _blocker = new("DevConsole.PanelBlocker");
        private DevConsoleHost? _host;
        private readonly Queue<Action> _deferred = new();

        private Tab _tab = Tab.Resources;

        // Cached game data, refreshed during Layout only.
        private float _nextRefresh;
        private bool _inGeoscape;
        private readonly List<Entity> _bases = new();
        private readonly List<string> _baseNames = new();
        private int _storesBaseIndex;
        private int _buildBaseIndex; // 0 = all bases
        private int _projectBaseIndex; // base credited by Make 1 / Finish / Finish everything
        private float? _cash;
        private float? _operationPoints;
        private float _alloys;
        private float _alenium;
        private readonly List<BuildingRow> _buildings = new();
        private readonly List<ProjectEntry> _projects = new();

        // Inputs.
        private string _cashInput = "100000";
        private string _opInput = "10";
        private string _alloysInput = "50";
        private string _aleniumInput = "50";
        private string _speedInput = "10";
        private string? _openDropdown; // key of the unfolded drop-down, if any
        private string _filter = "";
        private string _appliedFilter = ""; // _filter as of the last Layout
        private bool _confirmActive; // confirmation window state as of the last Layout
        private bool _showLocked;
        private bool _showFinished;
        private float _confirmAllUntil;
        private Tab _confirmAllTab;
        private Vector2 _buildScroll;
        private Vector2 _projectScroll;

        private sealed class BuildingRow
        {
            public Entity Entity = null!;
            public string Name = "";
            public string Base = "";
            public string TimeLeft = "";
            public float Value;
            public float Maximum;
            public float Progress01;
        }

        private void Awake()
        {
            Instance = this;
            _host = GetComponent<DevConsoleHost>();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            _blocker.Destroy();
            GameContext.PanelHasKeyboardFocus = false;
            Hotkeys.Listening = false;
            Hotkeys.TargetArmed = false;
        }

        public void Toggle() => SetVisible(!_visible);

        public void SetVisible(bool visible)
        {
            _visible = visible;
            _nextRefresh = 0f;
            if (!visible)
            {
                _targetAction = TargetAction.None;
                Hotkeys.TargetArmed = false;
                StopListening();
                _openDropdown = null;
                _blocker.Hide();
                GameContext.PanelHasKeyboardFocus = false;
                GUIUtility.keyboardControl = 0;
            }
            Log.Info($"{LogPrefix} panel visible={visible}");
        }

        private void OnGUI()
        {
            var ev = Event.current;
            if (_visible && _listeningFor != null && ev.type == EventType.KeyDown)
            {
                HandleListening(ev);
                return;
            }
            if (Hotkeys.Matches(HotkeyAction.Panel, ev))
            {
                Toggle();
                ev.Use();
                return;
            }
            if (!_visible)
            {
                // Belt and braces: a hidden panel must never leave its click blocker, its armed
                // target key or a pending shortcut capture behind.
                _blocker.Hide();
                Hotkeys.TargetArmed = false;
                if (_listeningFor != null || Hotkeys.Listening)
                    StopListening();
                return;
            }
            Hotkeys.TargetArmed = _targetAction != TargetAction.None;

            if (HandleTargetingKeys(ev))
                return;

            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                // First Esc leaves a text field, second one closes the panel.
                if (GUIUtility.keyboardControl != 0)
                    GUIUtility.keyboardControl = 0;
                else
                    SetVisible(false);
                ev.Use();
                return;
            }

            _s ??= PanelStyles.Create();
            _scale = Mathf.Clamp(Screen.height / 1080f, 1f, 2f);

            if (ev.type == EventType.Layout)
            {
                Loc.Refresh();
                while (_deferred.Count > 0)
                    RunSafely(_deferred.Dequeue());
                // A new search text refreshes at once instead of at the next tick.
                if (_filter != _appliedFilter)
                {
                    _appliedFilter = _filter;
                    _nextRefresh = 0f;
                    _itemPage = 0;
                }
                if (Time.unscaledTime >= _nextRefresh)
                    Refresh();
                _confirmActive = Time.unscaledTime < _confirmAllUntil;

                // A deferred action may have closed the panel ("Fermer"): stop here, otherwise
                // the code below would draw the window and re-show the blocker for good.
                if (!_visible)
                    return;
            }

            // Clicking outside the window gives the keyboard back to the game.
            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / _scale;
            if (ev.type == EventType.MouseDown && !_window.Contains(mouse))
                GUIUtility.keyboardControl = 0;

            GUI.depth = -1001;
            var previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(_scale, _scale, 1f));
            _window = GUILayout.Window(
                WindowId,
                _window,
                DrawWindow,
                "Dev Console",
                _s.Window,
                GUILayout.Width(BaseWidth),
                GUILayout.Height(BaseHeight)
            );
            GUI.matrix = previousMatrix;

            var maxX = Mathf.Max(0f, Screen.width / _scale - _window.width);
            var maxY = Mathf.Max(0f, Screen.height / _scale - _window.height);
            _window.x = Mathf.Clamp(_window.x, 0f, maxX);
            _window.y = Mathf.Clamp(_window.y, 0f, maxY);

            if (_visible)
                _blocker.Show(
                    new Rect(_window.x * _scale, _window.y * _scale, _window.width * _scale, _window.height * _scale)
                );
            else
                _blocker.Hide();
            GameContext.PanelHasKeyboardFocus = GUIUtility.keyboardControl != 0;
        }

        // ---------------------------------------------------------------- data

        private void Refresh()
        {
            // Faster while aiming so the hovered target shown in the Combat tab stays current.
            _nextRefresh = Time.unscaledTime + (_targetAction != TargetAction.None ? 0.1f : RefreshInterval);
            if (_tab == Tab.Combat)
            {
                try
                {
                    RefreshCombat();
                }
                catch (Exception ex)
                {
                    Log.Error($"{LogPrefix} panel combat refresh failed: {ex}");
                }
                return;
            }
            if (_tab == Tab.Shortcuts)
                return;
            _inGeoscape = StrategyContext.TryGetWorld(out var world);
            _bases.Clear();
            _baseNames.Clear();
            _buildings.Clear();
            _projects.Clear();
            if (!_inGeoscape)
                return;
            try
            {
                foreach (var geoBase in StrategyContext.EnumerateAliveGeoBases(world))
                {
                    _bases.Add(geoBase);
                    _baseNames.Add(PanelData.BaseName(geoBase));
                }
                _storesBaseIndex = Mathf.Clamp(_storesBaseIndex, 0, Mathf.Max(0, _bases.Count - 1));
                _buildBaseIndex = Mathf.Clamp(_buildBaseIndex, 0, _bases.Count);
                _projectBaseIndex = Mathf.Clamp(_projectBaseIndex, 0, Mathf.Max(0, _bases.Count - 1));

                switch (_tab)
                {
                    case Tab.Resources:
                        _cash = PanelData.ReadCash(world);
                        _operationPoints = PanelData.ReadOperationPoints(world);
                        if (_bases.Count > 0)
                        {
                            var geoBase = _bases[_storesBaseIndex];
                            _alloys = PanelData.ReadStores(geoBase, StrategyConstants.ITEMS_ALLOYS);
                            _alenium = PanelData.ReadStores(geoBase, StrategyConstants.ITEMS_ALENIUM);
                        }
                        break;
                    case Tab.Bases:
                        var filterBase = _buildBaseIndex > 0 ? _bases[_buildBaseIndex - 1] : null;
                        foreach (var building in ConstructionService.EnumerateConstructing(world, filterBase))
                        {
                            var points = building.ProgressPoints();
                            _buildings.Add(
                                new BuildingRow
                                {
                                    Entity = building,
                                    Name = ConstructionService.BuildingLabel(building),
                                    Base = ConstructionService.BaseLabel(building),
                                    TimeLeft = ConstructionService.FormatTimeLeft(world, building, Loc.T("d")),
                                    Value = points.Value,
                                    Maximum = points.Maximum,
                                    Progress01 = ConstructionService.Progress01(building),
                                }
                            );
                        }
                        break;
                    case Tab.Research:
                        _projects.AddRange(PanelData.ListProjectEntries(world, ProjectType.Research()));
                        break;
                    case Tab.Engineering:
                        _projects.AddRange(PanelData.ListProjectEntries(world, ProjectType.Engineering()));
                        break;
                    case Tab.Soldiers:
                        RefreshUnits(world, aircraft: false);
                        break;
                    case Tab.Aircraft:
                        RefreshUnits(world, aircraft: true);
                        break;
                    case Tab.Panic:
                        RefreshPanic(world);
                        break;
                    case Tab.Items:
                        RefreshItems(world);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix} panel refresh failed: {ex}");
            }
        }

        private void RequestRefresh() => _nextRefresh = 0f;

        private void Defer(Action action) => _deferred.Enqueue(action);

        private void RunSafely(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix} panel action threw: {ex}");
                Print($"<color=#ff7b7b>[ERR] {ex.GetType().Name}: {ex.Message}</color>");
            }
            RequestRefresh();
        }

        // ---------------------------------------------------------------- window

        private void DrawWindow(int id)
        {
            var s = _s!;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < TabLabels.Length; i++)
            {
                var tab = (Tab)i;
                if (GUILayout.Toggle(_tab == tab, Loc.T(TabLabels[i]), s.Tab) && _tab != tab)
                {
                    Defer(() =>
                    {
                        _tab = tab;
                        _filter = "";
                        _targetAction = TargetAction.None;
                        StopListening();
                        _shortcutMessage = "";
                        _itemCatalog = null;
                        _openDropdown = null;
                    });
                }
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(Loc.T("Close"), s.Button))
                Defer(() => SetVisible(false));
            GUILayout.EndHorizontal();
            Separator();

            GUILayout.BeginVertical(GUILayout.ExpandHeight(true));
            if (_tab == Tab.Combat)
                DrawCombatTab();
            else if (_tab == Tab.Shortcuts)
                DrawShortcutsTab();
            else if (!_inGeoscape)
                GUILayout.Label(Loc.T("These settings are available on the Geoscape."), s.MutedLabel);
            else
            {
                switch (_tab)
                {
                    case Tab.Resources:
                        DrawResourcesTab();
                        break;
                    case Tab.Bases:
                        DrawBasesTab();
                        break;
                    case Tab.Research:
                        DrawProjectsTab(Tab.Research, "research", "Research");
                        break;
                    case Tab.Engineering:
                        DrawProjectsTab(Tab.Engineering, "engineering", "Engineering");
                        break;
                    case Tab.Soldiers:
                        DrawUnitsTab(aircraft: false);
                        break;
                    case Tab.Aircraft:
                        DrawUnitsTab(aircraft: true);
                        break;
                    case Tab.Panic:
                        DrawPanicTab();
                        break;
                    case Tab.Items:
                        DrawItemsTab();
                        break;
                }
            }
            GUILayout.EndVertical();

            Separator();
            DrawLog();
            GUI.DragWindow(new Rect(0, 0, 10000, 30));
        }

        // ---------------------------------------------------------------- tabs

        private void DrawResourcesTab()
        {
            var s = _s!;
            GUILayout.Label(Loc.T("Organisation (shared by every base)"), s.Section);
            _cashInput = ResourceRow(Loc.T("Funds"), FormatAmount(_cash, "$"), _cashInput, AddCash);
            _opInput = ResourceRow(Loc.T("Operation points"), FormatAmount(_operationPoints, ""), _opInput, AddOperationPoints);

            GUILayout.Space(6);
            GUILayout.Label(Loc.T("Base stores"), s.Section);
            if (_bases.Count == 0)
            {
                GUILayout.Label(Loc.T("No base."), s.MutedLabel);
                return;
            }
            BaseSelector("stores", _storesBaseIndex, includeAll: false, i => _storesBaseIndex = i);
            var geoBase = _bases[Mathf.Clamp(_storesBaseIndex, 0, _bases.Count - 1)];
            GUILayout.Label(Loc.T("Add and Remove below change the stores of {0} only.", PanelData.BaseName(geoBase)), s.MutedLabel);
            _alloysInput = ResourceRow(
                Loc.T("Alloys"),
                FormatAmount(_alloys, ""),
                _alloysInput,
                delta => AddStores(geoBase, Loc.T("Alloys"), StrategyConstants.ITEMS_ALLOYS, delta)
            );
            _aleniumInput = ResourceRow(
                Loc.T("Alenium"),
                FormatAmount(_alenium, ""),
                _aleniumInput,
                delta => AddStores(geoBase, Loc.T("Alenium"), StrategyConstants.ITEMS_ALENIUM, delta)
            );

            GUILayout.Space(8);
            GUILayout.Label(
                Loc.T("Type an amount, then Add or Remove. Shortcuts: 100k = 100,000, 2m = 2,000,000."),
                s.MutedLabel
            );
        }

        private void DrawBasesTab()
        {
            var s = _s!;
            var current = BuildingSpeedPatch.Multiplier;
            GUILayout.Label(Loc.T("Construction speed (every base)"), s.Section);
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("Current: <b>x{0}</b>", ConstructionService.FormatMultiplier(current)), s.Label, GUILayout.Width(170));
            foreach (var preset in SpeedPresets)
            {
                var style = Mathf.Approximately(current, preset) ? s.AccentButton : s.Button;
                var value = preset;
                if (GUILayout.Button($"x{ConstructionService.FormatMultiplier(preset)}", style, GUILayout.Width(62)))
                    Defer(() => SetSpeed(value));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("Other value"), s.Label, GUILayout.Width(170));
            _speedInput = GUILayout.TextField(_speedInput, 8, s.Field, GUILayout.Width(90));
            if (GUILayout.Button(Loc.T("Apply"), s.AccentButton))
            {
                var raw = _speedInput;
                Defer(() =>
                {
                    if (TryParseAmount(raw, out var value))
                        SetSpeed(value);
                    else
                        Print(Loc.T("Speed: \"{0}\" is not a valid number", raw));
                });
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(
                Loc.T("This setting is not stored in the save: it goes back to x1 when the game restarts."),
                s.MutedLabel
            );

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("Under construction ({0})", _buildings.Count), s.Section);
            GUILayout.FlexibleSpace();
            GUI.enabled = _buildings.Count > 0;
            if (GUILayout.Button(Loc.T("Finish the {0} shown", _buildings.Count), s.AccentButton))
            {
                var targets = _buildings.Select(b => b.Entity).ToList();
                Defer(() => CompleteBuildings(targets));
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (_bases.Count > 1)
                BaseSelector("build", _buildBaseIndex, includeAll: true, i => _buildBaseIndex = i);

            _buildScroll = GUILayout.BeginScrollView(_buildScroll, GUILayout.ExpandHeight(true));
            if (_buildings.Count == 0)
                GUILayout.Label(Loc.T("No building under construction."), s.MutedLabel);
            foreach (var row in _buildings)
            {
                GUILayout.BeginHorizontal(s.Row);
                GUILayout.Label(row.Name, s.Label, GUILayout.Width(190));
                GUILayout.Label(row.Base, s.MutedLabel, GUILayout.Width(120));
                ProgressBar(row.Progress01, 150);
                GUILayout.Label($"{row.Value:0}/{row.Maximum:0} h", s.MutedLabel, GUILayout.Width(80));
                GUILayout.Label(row.TimeLeft, s.Label, GUILayout.Width(100));
                GUILayout.FlexibleSpace();
                var target = row.Entity;
                if (GUILayout.Button(Loc.T("Finish"), s.Button))
                    Defer(() => CompleteBuildings(new List<Entity> { target }));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Label(
                Loc.T("Buildings finish on the next tick: game time must be running."),
                s.MutedLabel
            );
        }

        private void DrawProjectsTab(Tab tab, string command, string noun)
        {
            var s = _s!;
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("Search"), s.Label, GUILayout.Width(80));
            _filter = GUILayout.TextField(_filter, 40, s.Field, GUILayout.Width(220));
            GUILayout.FlexibleSpace();
            var inProgressCount = _projects.Count(p => p.Status == ProjectEntryStatus.InProgress && !p.Waiting);
            GUI.enabled = inProgressCount > 0;
            if (GUILayout.Button(Loc.T("Finish projects in progress (every base)"), s.Button))
                Defer(() => RunCommand($"{command} complete"));
            GUI.enabled = true;
            var creditName = _bases.Count > 0 ? _baseNames[Mathf.Clamp(_projectBaseIndex, 0, _bases.Count - 1)] : "";
            var confirming = _confirmAllTab == tab && _confirmActive;
            if (GUILayout.Button(confirming ? Loc.T("Confirm: finish everything") : Loc.T("Finish everything…"), confirming ? s.DangerButton : s.Button))
            {
                if (confirming)
                    Defer(() =>
                    {
                        _confirmAllUntil = 0f;
                        RunCommand($"{command} complete all @{creditName}");
                    });
                else
                    Defer(() =>
                    {
                        _confirmAllTab = tab;
                        _confirmAllUntil = Time.unscaledTime + ConfirmSeconds;
                    });
            }
            GUILayout.EndHorizontal();

            // Where things land: orders under way deliver to the base whose queue holds them
            // (Base column); everything the panel starts itself is credited to the chosen base.
            if (_bases.Count > 0)
            {
                GUILayout.BeginHorizontal();
                DropdownButton(
                    "project-base",
                    tab == Tab.Engineering ? Loc.T("Deliver to") : Loc.T("Credit to"),
                    _projectBaseIndex,
                    _baseNames.ToArray()
                );
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                DropdownList("project-base", _projectBaseIndex, _baseNames.ToArray(), i => _projectBaseIndex = i);
                GUILayout.Label(
                    tab == Tab.Engineering
                        ? Loc.T("Make 1, Finish (not started) and Finish everything put what they make in the stores of {0}. An order in progress delivers to the base in its Base column.", creditName)
                        : Loc.T("Finish (not started) and Finish everything credit {0}. A project in progress is credited to the base in its Base column.", creditName),
                    s.MutedLabel
                );
            }

            if (confirming)
                GUILayout.Label(
                    tab == Tab.Engineering
                        ? Loc.T("Finishes every unfinished engineering project, locked ones included, and makes one unit of each manufacturable item, delivered to {0}. Click again to confirm.", creditName)
                        : Loc.T("Finishes every unfinished research project at once, locked ones included, credited to {0}. Click again to confirm.", creditName),
                    s.MutedLabel
                );

            var visible = _projects.Where(MatchesFilter).ToList();
            _projectScroll = GUILayout.BeginScrollView(_projectScroll, GUILayout.ExpandHeight(true));
            ProjectGroup(Loc.T("In progress"), visible, ProjectEntryStatus.InProgress, noun);
            ProjectGroup(Loc.T("Available"), visible, ProjectEntryStatus.Available, noun);

            var locked = visible.Count(p => p.Status == ProjectEntryStatus.Locked);
            if (GUILayout.Button($"{(_showLocked ? "▼" : "►")} {Loc.T("Locked ({0})", locked)}", s.Section))
                Defer(() => _showLocked = !_showLocked);
            if (_showLocked)
                ProjectRows(visible, ProjectEntryStatus.Locked, noun);

            var finished = visible.Count(p => p.Status == ProjectEntryStatus.Finished);
            if (GUILayout.Button($"{(_showFinished ? "▼" : "►")} {Loc.T("Finished ({0})", finished)}", s.Section))
                Defer(() => _showFinished = !_showFinished);
            if (_showFinished)
                ProjectRows(visible, ProjectEntryStatus.Finished, noun);
            GUILayout.EndScrollView();
        }

        // ---------------------------------------------------------------- widgets

        private string ResourceRow(string name, string value, string input, Action<float> apply)
        {
            var s = _s!;
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(name, s.Label, GUILayout.Width(180));
            GUILayout.Label(value, s.Value, GUILayout.Width(150));
            GUILayout.Space(16);
            input = GUILayout.TextField(input, 14, s.Field, GUILayout.Width(130));
            if (GUILayout.Button(Loc.T("Add"), s.AccentButton, GUILayout.Width(100)))
                DeferAmount(name, input, amount => apply(amount));
            if (GUILayout.Button(Loc.T("Remove"), s.Button, GUILayout.Width(100)))
                DeferAmount(name, input, amount => apply(-amount));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            return input;
        }

        // Base picker: a drop-down, so any number of bases fits.
        private void BaseSelector(string key, int index, bool includeAll, Action<int> set)
        {
            var labels = includeAll ? new[] { Loc.T("All bases") }.Concat(_baseNames).ToArray() : _baseNames.ToArray();
            if (labels.Length == 0)
                return;
            GUILayout.BeginHorizontal();
            DropdownButton(key, Loc.T("Base"), index, labels);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            DropdownList(key, index, labels, set);
        }

        // Drop-down in two parts, so the button can share a row with other controls:
        // DropdownButton shows the current choice; DropdownList, called after the row, unfolds
        // every choice (wrapping over several lines) while open. Picking one folds it back.
        // Only one drop-down is open at a time; closing the panel or changing tab folds it.
        private void DropdownButton(string key, string caption, int index, string[] labels, float minWidth = 180f)
        {
            var s = _s!;
            if (labels.Length == 0)
                return;
            index = Mathf.Clamp(index, 0, labels.Length - 1);
            var open = _openDropdown == key;
            GUILayout.Label(caption, s.Label, GUILayout.Width(80));
            if (GUILayout.Button($"{labels[index]}   {(open ? "▲" : "▼")}", open ? s.AccentButton : s.Button, GUILayout.MinWidth(minWidth)))
                Defer(() => _openDropdown = open ? null : key);
        }

        private void DropdownList(string key, int index, string[] labels, Action<int> set)
        {
            if (_openDropdown != key || labels.Length == 0)
                return;
            index = Mathf.Clamp(index, 0, labels.Length - 1);
            var chosen = GUILayout.SelectionGrid(index, labels, Mathf.Clamp(labels.Length, 1, 4), _s!.Tab);
            if (chosen != index)
                Defer(() =>
                {
                    set(chosen);
                    _openDropdown = null;
                });
        }

        // Clickable column header: first click sorts by the column, next ones flip the order.
        private bool SortHeader(string label, bool active, bool descending, float width)
        {
            var s = _s!;
            var text = active ? $"{label} {(descending ? "▼" : "▲")}" : label;
            return GUILayout.Button(text, active ? s.HeaderActive : s.Header, GUILayout.Width(width));
        }

        private void ProjectGroup(string title, List<ProjectEntry> entries, ProjectEntryStatus status, string noun)
        {
            var count = entries.Count(p => p.Status == status);
            GUILayout.Label($"{title} ({count})", _s!.Section);
            if (count == 0)
                GUILayout.Label("—", _s.MutedLabel);
            ProjectRows(entries, status, noun);
        }

        private void ProjectRows(List<ProjectEntry> entries, ProjectEntryStatus status, string noun)
        {
            var s = _s!;
            var inProgress = status == ProjectEntryStatus.InProgress;
            foreach (var entry in entries.Where(p => p.Status == status))
            {
                GUILayout.BeginHorizontal(s.Row);
                // Under way: the base whose queue holds the order comes first, so the rows of a
                // base stay together (PanelData sorts them by base, then queue order).
                if (inProgress)
                    GUILayout.Label(entry.Base.Length > 0 ? entry.Base : "—", s.Value, GUILayout.Width(110));
                GUILayout.Label(entry.Display, s.Label, GUILayout.Width(inProgress ? 240 : 270));
                GUILayout.Label(entry.Id, s.MutedLabel, GUILayout.Width(inProgress ? 170 : 210));
                if (inProgress)
                {
                    if (entry.Waiting)
                        GUILayout.Label(Loc.T("Waiting in queue"), s.MutedLabel, GUILayout.Width(110));
                    else
                        ProgressBar(entry.Progress01, 110);
                    // Manufacturing orders: units delivered / ordered.
                    GUILayout.Label(
                        entry.UnitsOrdered > 1 ? Loc.T("{0}/{1} units", entry.UnitsDone, entry.UnitsOrdered) : "",
                        s.MutedLabel,
                        GUILayout.Width(90)
                    );
                }
                GUILayout.FlexibleSpace();
                if (status != ProjectEntryStatus.Finished)
                {
                    if (entry.CanComplete)
                    {
                        var target = entry;
                        // Engineering buttons that start something name the base that receives it.
                        var deliverTo = noun == "Engineering" && status != ProjectEntryStatus.InProgress && _bases.Count > 0
                            ? _baseNames[Mathf.Clamp(_projectBaseIndex, 0, _bases.Count - 1)]
                            : null;
                        var label = entry.Finishing
                            ? Loc.T("Working…")
                            : status != ProjectEntryStatus.InProgress && entry.Repeatable
                                ? deliverTo != null ? Loc.T("Make 1 → {0}", deliverTo) : Loc.T("Make 1")
                                : deliverTo != null ? Loc.T("Finish → {0}", deliverTo) : Loc.T("Finish");
                        if (GUILayout.Button(label, s.Button) && !entry.Finishing)
                            Defer(() => CompleteProject(target, noun));
                    }
                    else if (!entry.Waiting)
                    {
                        GUILayout.Label(Loc.T("use the Aircraft tab"), s.MutedLabel);
                    }
                }
                GUILayout.EndHorizontal();
            }
        }

        private void ProgressBar(float progress01, float width)
        {
            var s = _s!;
            var rect = GUILayoutUtility.GetRect(width, 22f, GUILayout.Width(width), GUILayout.Height(22f));
            if (Event.current.type != EventType.Repaint)
                return;
            var bar = new Rect(rect.x + 2f, rect.y + 4f, rect.width - 4f, rect.height - 8f);
            GUI.DrawTexture(bar, s.BarBack);
            var fill = new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(progress01), bar.height);
            GUI.DrawTexture(fill, progress01 >= 1f ? s.BarFillDone : s.BarFill);
        }

        private void Separator()
        {
            var rect = GUILayoutUtility.GetRect(1f, 9f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(rect.x, rect.y + 4f, rect.width, 1f), _s!.Separator);
        }

        private void DrawLog()
        {
            var s = _s!;
            var lines = _host != null ? _host.Tail(4) : new List<string>();
            foreach (var line in lines)
                GUILayout.Label(line, s.Log);
            for (int i = lines.Count; i < 4; i++)
                GUILayout.Label(" ", s.Log);
            GUILayout.Label(
                Loc.T(
                    "{0}: show/hide · Esc: close · {1}: console · drag the window by its title",
                    Hotkeys.Label(HotkeyAction.Panel),
                    Hotkeys.Label(HotkeyAction.Console)
                ),
                s.MutedLabel
            );
        }

        // ---------------------------------------------------------------- actions

        private void DeferAmount(string name, string raw, Action<float> apply)
        {
            Defer(() =>
            {
                if (!TryParseAmount(raw, out var amount))
                {
                    Print(Loc.T("{0}: \"{1}\" is not a valid amount", name, raw));
                    return;
                }
                apply(amount);
            });
        }

        private void AddCash(float delta)
        {
            if (!TryGetPlayer(out var player))
                return;
            BuiltinCommands.WarnOnce(_host!);
            var value = StrategyContext.AddCash(player, delta);
            Print(value == null ? Loc.T("Funds: component not found") : Loc.T("Funds: {0} → {1} $", Signed(delta), Format(value.Value)));
            Log.Info($"{LogPrefix} panel funds delta={delta} new={value}");
        }

        private void AddOperationPoints(float delta)
        {
            if (!TryGetPlayer(out var player))
                return;
            BuiltinCommands.WarnOnce(_host!);
            var value = StrategyContext.AddOp(player, delta);
            Print(value == null ? Loc.T("Operation points: component not found") : Loc.T("Operation points: {0} → {1}", Signed(delta), Format(value.Value)));
            Log.Info($"{LogPrefix} panel op delta={delta} new={value}");
        }

        private void AddStores(Entity geoBase, string name, IReference<Template> item, float delta)
        {
            if (!StrategyContext.TryGetWorld(out var world) || !geoBase.IsAlive())
                return;
            BuiltinCommands.WarnOnce(_host!);
            var result = StrategyContext.AddStoresItem(world, geoBase, item, delta, out var value);
            var baseName = PanelData.BaseName(geoBase);
            if (result == StrategyContext.ResourceAddResult.NoStackToRemoveFrom)
            {
                Print(Loc.T("{0} ({1}): nothing to remove", name, baseName));
                return;
            }
            Print(Loc.T("{0} ({1}): {2} → {3}", name, baseName, Signed(delta), Format(value)));
            Log.Info($"{LogPrefix} panel stores item={name} base={baseName} delta={delta} new={value}");
        }

        private void SetSpeed(float multiplier)
        {
            if (float.IsNaN(multiplier) || multiplier <= 0f || multiplier > 10000f)
            {
                Print(Loc.T("Speed: the value must be above 0 and at most 10,000"));
                return;
            }
            var before = BuildingSpeedPatch.Multiplier;
            BuildingSpeedPatch.Multiplier = multiplier;
            Print(
                Loc.T("Construction speed: x{0} → x{1}", ConstructionService.FormatMultiplier(before), ConstructionService.FormatMultiplier(multiplier))
            );
            Log.Info($"{LogPrefix} panel build speed before={before} new={multiplier}");
        }

        private void CompleteBuildings(List<Entity> buildings)
        {
            if (!StrategyContext.TryGetWorld(out var world))
                return;
            var alive = buildings.Where(b => b.IsAlive() && ConstructionService.IsConstructing(b)).ToList();
            if (alive.Count == 0)
            {
                Print(Loc.T("Construction: no building to finish"));
                return;
            }
            BuiltinCommands.WarnOnce(_host!);
            foreach (var building in alive)
                ConstructionService.QueueComplete(world, building);
            var names = string.Join(", ", alive.Select(b => $"{ConstructionService.BuildingLabel(b)} [{ConstructionService.BaseLabel(b)}]"));
            Print(Loc.T("Construction: {0} building(s) finish on the next tick ({1})", alive.Count, names));
            Log.Info($"{LogPrefix} panel build complete count={alive.Count} names=[{names}]");
        }

        private void CompleteProject(ProjectEntry entry, string noun)
        {
            if (!StrategyContext.TryGetWorld(out var world))
                return;
            BuiltinCommands.WarnOnce(_host!);
            var credit = _bases.Count > 0 ? _bases[Mathf.Clamp(_projectBaseIndex, 0, _bases.Count - 1)] : null;
            var message = PanelData.CompleteProject(world, entry, credit);
            Print(Loc.T("{0}: {1}", Loc.T(noun), message));
            Log.Info($"{LogPrefix} panel {noun} complete: {message}");
        }

        private void RunCommand(string line)
        {
            if (_host == null)
                return;
            _host.AppendLine($"<color=#7ecfff>> {line}</color>");
            CommandRegistry.Execute(line, _host);
        }

        private bool TryGetPlayer(out Entity player)
        {
            player = null!;
            return StrategyContext.TryGetWorld(out var world) && StrategyContext.TryGetPlayer(world, out player);
        }

        private void Print(string line) => _host?.AppendLine(line);

        // ---------------------------------------------------------------- helpers

        private bool MatchesFilter(ProjectEntry entry)
        {
            if (string.IsNullOrWhiteSpace(_appliedFilter))
                return true;
            var query = _appliedFilter.Trim();
            return entry.Display.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Base.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Accepts "100000", "100 000", "100,000", "1.5k", "2m". Must be > 0.
        public static bool TryParseAmount(string raw, out float amount)
        {
            amount = 0f;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            var text = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace(" ", "").Replace("_", "").TrimStart('x');
            float factor = 1f;
            if (text.EndsWith("k"))
            {
                factor = 1_000f;
                text = text.Substring(0, text.Length - 1);
            }
            else if (text.EndsWith("m"))
            {
                factor = 1_000_000f;
                text = text.Substring(0, text.Length - 1);
            }
            // "1,5" (French decimal) vs "100,000" (thousands): a comma followed by exactly three
            // digits is a thousands separator, anything else is a decimal point.
            var comma = text.LastIndexOf(',');
            if (comma >= 0)
                text = text.Length - comma - 1 == 3 ? text.Replace(",", "") : text.Replace(',', '.');
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return false;
            amount = value * factor;
            return amount > 0f && !float.IsInfinity(amount);
        }

        private static string Format(float value) => value.ToString("#,0", Numbers);

        private static string Signed(float value) => (value >= 0 ? "+" : "−") + Format(Math.Abs(value));

        private static string FormatAmount(float? value, string unit)
        {
            if (value == null)
                return "?";
            return unit.Length > 0 ? $"{Format(value.Value)} {unit}" : Format(value.Value);
        }
    }
}
