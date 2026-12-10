using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Common.RPG;
using DevConsole.Runtime.Commands;
using UnityEngine;
using Xenonauts.Common.Components.Item;
using Xenonauts.Common.Systems;
using Xenonauts.Strategy.Components;
using Xenonauts.Strategy.Factories;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    // Panique (regional panic, via the `panic` command) and Objets (base stores, any item).
    public partial class DevPanel
    {
        private const int MaxItemRows = 60; // per page

        private sealed class RegionRow
        {
            public string Id = "";
            public string Name = "";
            public float Value;
            public float Maximum;
            public string Status = "";
        }

        private sealed class ItemRow
        {
            public StrategyItemCatalog.Item Item = null!;
            public string Name = "";
            public float Stock;
            public StrategyItemCatalog.Manufacture Manufacture;
        }

        private readonly List<RegionRow> _regions = new();
        private string _panicInput = "10";

        private List<StrategyItemCatalog.Item>? _itemCatalog;
        private string _itemCatalogStatus = "";
        // Refreshed with the stock (research can unlock a project while the tab is open).
        private Dictionary<Artitas.Core.Utils.IReference<Artitas.Template>, StrategyItemCatalog.Manufacture> _manufacture = new();
        private readonly List<ItemRow> _items = new();
        private int _itemMatches;
        private int _itemsBaseIndex;
        private string _itemInput = "10";
        private Vector2 _panicScroll;
        private Vector2 _itemScroll;

        // ---------------------------------------------------------------- panic

        private void RefreshPanic(World world)
        {
            _regions.Clear();
            foreach (Entity region in world.RegisterFamily(StrategyArchetypes.PoliticalGeoRegion))
            {
                var relations = region.RegionalRelations();
                _regions.Add(
                    new RegionRow
                    {
                        Id = region.GeoRegion().value.ToString(),
                        Name = region.HasName() ? region.Name().value : region.GeoRegion().value.ToString(),
                        Value = relations.Value,
                        Maximum = relations.Maximum,
                        Status = region.RelationshipStatus().value.ToString(),
                    }
                );
            }
            _regions.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        private void DrawPanicTab()
        {
            var s = _s!;
            GUILayout.Label(Loc.T("Panic by region"), s.Section);
            GUILayout.BeginHorizontal(s.Row);
            GUILayout.Label(Loc.T("Amount"), s.Label, GUILayout.Width(150));
            _panicInput = GUILayout.TextField(_panicInput, 6, s.Field, GUILayout.Width(80));
            GUILayout.Space(20);
            GUILayout.Label(Loc.T("All regions"), s.Label, GUILayout.Width(150));
            if (GUILayout.Button(Loc.T("Add"), s.Button, GUILayout.Width(90)))
                DeferPanic("all", +1);
            if (GUILayout.Button(Loc.T("Remove"), s.AccentButton, GUILayout.Width(90)))
                DeferPanic("all", -1);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(Loc.T("Remove lowers panic, Add raises it."), s.MutedLabel);

            _panicScroll = GUILayout.BeginScrollView(_panicScroll, GUILayout.ExpandHeight(true));
            if (_regions.Count == 0)
                GUILayout.Label(Loc.T("No region found."), s.MutedLabel);
            foreach (var region in _regions)
            {
                GUILayout.BeginHorizontal(s.Row);
                GUILayout.Label(region.Name, s.Label, GUILayout.Width(200));
                ProgressBar(region.Maximum > 0f ? region.Value / region.Maximum : 0f, 160);
                GUILayout.Label($"{region.Value:0} / {region.Maximum:0}", s.Value, GUILayout.Width(90));
                GUILayout.Label(region.Status, s.MutedLabel, GUILayout.Width(110));
                GUILayout.FlexibleSpace();
                var id = region.Id;
                if (GUILayout.Button(Loc.T("Add"), s.Button, GUILayout.Width(90)))
                    DeferPanic(id, +1);
                if (GUILayout.Button(Loc.T("Remove"), s.AccentButton, GUILayout.Width(90)))
                    DeferPanic(id, -1);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private void DeferPanic(string region, int sign)
        {
            var raw = _panicInput;
            Defer(() =>
            {
                if (!TryParseAmount(raw, out var amount) || amount < 1f)
                {
                    Print(Loc.T("Panic: \"{0}\" is not a valid amount", raw));
                    return;
                }
                RunCommand($"panic {sign * (int)Math.Round(amount)} {region}");
            });
        }

        // ---------------------------------------------------------------- items

        private static readonly Dictionary<string, string> ItemCategoryLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["weapon"] = "Weapons",
            ["ammo"] = "Ammo",
            ["armour"] = "Armour",
            ["armor"] = "Armour",
            ["attachment"] = "Attachments",
            ["aircraft_equipment"] = "Aircraft equipment",
            ["corpse"] = "Corpses",
            ["vehicle"] = "Vehicles",
            ["resource"] = "Resources",
            ["resources"] = "Resources",
            ["alien"] = "Aliens",
            ["misc"] = "Misc",
        };

        private sealed class ItemCategory
        {
            public string Key = "";
            public string Label = "";
            public int Count;
        }

        private readonly Dictionary<StrategyItemCatalog.Item, string> _itemCategoryOf = new();
        private readonly List<ItemCategory> _itemCategories = new();
        private readonly Dictionary<StrategyItemCatalog.Item, float> _stockCache = new();
        private Entity? _stockCacheBase;
        private float _stockCacheUntil;
        private int _itemCategory; // 0 = every category
        private bool _itemsInStockOnly;
        private int _itemPage;
        private int _itemPages = 1;
        private int _itemsInStock;
        private int _itemSort = 2; // 0 name, 1 id, 2 stock
        private bool _itemSortDesc = true;

        private void RefreshItems(World world)
        {
            _items.Clear();
            _itemMatches = 0;
            _itemsInStock = 0;
            if (_itemCatalog == null)
            {
                _itemCatalog = StrategyItemCatalog.Read(world, out _itemCatalogStatus);
                BuildItemCategories(_itemCatalog);
                _stockCache.Clear();
                _stockCacheUntil = 0f;
            }
            _itemsBaseIndex = Mathf.Clamp(_itemsBaseIndex, 0, Mathf.Max(0, _bases.Count - 1));
            _itemCategory = Mathf.Clamp(_itemCategory, 0, _itemCategories.Count);
            if (_bases.Count == 0)
                return;
            var geoBase = _bases[_itemsBaseIndex];

            // Reading every stack is not free: refresh the stock of the whole catalog at most every 2 s.
            if (_stockCacheBase != geoBase || Time.unscaledTime >= _stockCacheUntil)
            {
                _stockCache.Clear();
                foreach (var item in _itemCatalog)
                    _stockCache[item] = PanelData.ReadStores(geoBase, item.Reference);
                _manufacture = StrategyItemCatalog.ManufactureStatus(world);
                _stockCacheBase = geoBase;
                _stockCacheUntil = Time.unscaledTime + 2f;
            }

            var category = _itemCategory > 0 ? _itemCategories[_itemCategory - 1].Key : null;
            var matches = new List<ItemRow>();
            foreach (var item in _itemCatalog)
            {
                if (category != null && _itemCategoryOf.TryGetValue(item, out var cat) && cat != category)
                    continue;
                // Name in the game's language, then the English one in brackets; both searchable.
                var name = item.DisplayName;
                if (!MatchesText(item.Name) && !MatchesText(item.LocalName) && !MatchesText(item.Path))
                    continue;
                _stockCache.TryGetValue(item, out var stock);
                var inStock = IsInStock(stock);
                if (inStock)
                    _itemsInStock++;
                if (_itemsInStockOnly && !inStock)
                    continue;
                _manufacture.TryGetValue(item.Reference, out var manufacture);
                matches.Add(new ItemRow { Item = item, Name = name, Stock = stock, Manufacture = manufacture });
            }
            // Default: what the base actually holds first (unlimited items count as none).
            matches.Sort((a, b) =>
            {
                var c = _itemSort switch
                {
                    1 => string.Compare(a.Item.Id, b.Item.Id, StringComparison.OrdinalIgnoreCase),
                    2 => SortableStock(a.Stock).CompareTo(SortableStock(b.Stock)),
                    3 => a.Manufacture.CompareTo(b.Manufacture),
                    _ => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                };
                if (_itemSortDesc)
                    c = -c;
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            _itemMatches = matches.Count;
            _itemPages = Mathf.Max(1, (matches.Count + MaxItemRows - 1) / MaxItemRows);
            _itemPage = Mathf.Clamp(_itemPage, 0, _itemPages - 1);
            _items.AddRange(matches.Skip(_itemPage * MaxItemRows).Take(MaxItemRows));
        }

        private static float SortableStock(float stock) => IsInStock(stock) ? stock : -1f;

        private void ItemHeader(int column, string label, float width)
        {
            if (SortHeader(label, _itemSort == column, _itemSortDesc, width))
                Defer(() =>
                {
                    if (_itemSort == column)
                        _itemSortDesc = !_itemSortDesc;
                    else
                    {
                        _itemSort = column;
                        _itemSortDesc = column == 2 || column == 3;
                    }
                    _itemPage = 0;
                });
        }

        private static bool IsInStock(float stock) => stock > 0f && !float.IsInfinity(stock);

        private void BuildItemCategories(List<StrategyItemCatalog.Item> catalog)
        {
            _itemCategoryOf.Clear();
            _itemCategories.Clear();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in catalog)
            {
                var key = CategoryKey(item.Path);
                _itemCategoryOf[item] = key;
                counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
            }
            foreach (var pair in counts)
                _itemCategories.Add(new ItemCategory { Key = pair.Key, Label = CategoryLabel(pair.Key), Count = pair.Value });
            _itemCategories.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        }

        // ".../item/<category>/.../file.json" -> category; otherwise the parent folder.
        private static string CategoryKey(string path)
        {
            var parts = path.Split('/');
            var index = Array.FindIndex(parts, p => p.Equals("item", StringComparison.OrdinalIgnoreCase) || p.Equals("items", StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && index + 1 < parts.Length - 1)
                return parts[index + 1].ToLowerInvariant();
            return parts.Length > 1 ? parts[parts.Length - 2].ToLowerInvariant() : "other";
        }

        private static string CategoryLabel(string key)
        {
            if (ItemCategoryLabels.TryGetValue(key, out var label))
                return label;
            var words = key.Replace('_', ' ').Replace('-', ' ').Trim();
            return words.Length == 0 ? "Other" : char.ToUpperInvariant(words[0]) + words.Substring(1);
        }

        // Whether engineering can make the item: green when its project is unlocked, amber when
        // research still locks it, a dash when no engineering project makes it.
        private static string ManufactureText(StrategyItemCatalog.Manufacture manufacture) =>
            manufacture switch
            {
                StrategyItemCatalog.Manufacture.Producible => $"<color=#6ccf85>{Loc.T("Producible")}</color>",
                StrategyItemCatalog.Manufacture.Locked => $"<color=#ffd166>{Loc.T("Locked")}</color>",
                _ => "<color=#8a93a6>—</color>",
            };

        private static string FormatStock(float stock) => float.IsPositiveInfinity(stock) ? Loc.T("unlimited") : Format(stock);

        private void DrawItemsTab()
        {
            var s = _s!;
            if (_bases.Count == 0)
            {
                GUILayout.Label(Loc.T("No base."), s.MutedLabel);
                return;
            }
            GUILayout.Label(Loc.T("Base stores"), s.Section);
            BaseSelector(
                "items",
                _itemsBaseIndex,
                includeAll: false,
                i =>
                {
                    _itemsBaseIndex = i;
                    _itemPage = 0;
                }
            );

            GUILayout.Label(
                Loc.T("Stock, Add and Remove are those of {0} only.", _baseNames[Mathf.Clamp(_itemsBaseIndex, 0, _baseNames.Count - 1)]),
                s.MutedLabel
            );

            if (_itemCategories.Count > 0)
            {
                var labels = new[] { Loc.T("All ({0})", _itemCatalog?.Count ?? 0) }
                    .Concat(_itemCategories.Select(c => $"{Loc.T(c.Label)} ({c.Count})"))
                    .ToArray();
                var chosen = GUILayout.SelectionGrid(Mathf.Clamp(_itemCategory, 0, labels.Length - 1), labels, 5, s.Tab);
                if (chosen != _itemCategory)
                    Defer(() =>
                    {
                        _itemCategory = chosen;
                        _itemPage = 0;
                        _itemScroll = Vector2.zero;
                    });
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("Search"), s.Label, GUILayout.Width(80));
            _filter = GUILayout.TextField(_filter, 40, s.Field, GUILayout.Width(220));
            GUILayout.Space(16);
            var stockOnly = GUILayout.Toggle(_itemsInStockOnly, " " + Loc.T("In stock only"), s.Label);
            if (stockOnly != _itemsInStockOnly)
                Defer(() =>
                {
                    _itemsInStockOnly = stockOnly;
                    _itemPage = 0;
                });
            GUILayout.FlexibleSpace();
            GUILayout.Label(Loc.T("Amount"), s.Label, GUILayout.Width(70));
            _itemInput = GUILayout.TextField(_itemInput, 8, s.Field, GUILayout.Width(80));
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_itemCatalogStatus))
                GUILayout.Label(Loc.T("Catalog unavailable: {0}", _itemCatalogStatus), s.MutedLabel);

            GUILayout.BeginHorizontal();
            GUILayout.Space(6);
            ItemHeader(0, Loc.T("Name"), 330);
            ItemHeader(1, Loc.T("Identifier"), 160);
            ItemHeader(2, Loc.T("Stock"), 70);
            ItemHeader(3, Loc.T("Manufacture"), 110);
            GUILayout.EndHorizontal();

            _itemScroll = GUILayout.BeginScrollView(_itemScroll, GUILayout.ExpandHeight(true));
            if (_items.Count == 0 && string.IsNullOrEmpty(_itemCatalogStatus))
                GUILayout.Label(
                    _itemsInStockOnly ? Loc.T("No item in stock here with these filters.") : Loc.T("No item matches the filters."),
                    s.MutedLabel
                );
            foreach (var row in _items)
            {
                GUILayout.BeginHorizontal(s.Row);
                GUILayout.Label(row.Name, IsInStock(row.Stock) ? s.Label : s.MutedLabel, GUILayout.Width(330));
                var id = row.Item.IsStrategy || row.Item.Screen.Length == 0 ? row.Item.Id : $"{row.Item.Id} [{row.Item.Screen}]";
                GUILayout.Label(id, s.MutedLabel, GUILayout.Width(160));
                GUILayout.Label(FormatStock(row.Stock), s.Value, GUILayout.Width(70));
                GUILayout.Label(ManufactureText(row.Manufacture), s.Label, GUILayout.Width(110));
                GUILayout.FlexibleSpace();
                var item = row.Item;
                if (GUILayout.Button(Loc.T("Add"), s.AccentButton, GUILayout.Width(90)))
                    DeferItem(item, +1);
                if (GUILayout.Button(Loc.T("Remove"), s.Button, GUILayout.Width(90)))
                    DeferItem(item, -1);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            GUILayout.Label(
                Loc.T("{0} item(s), {1} of them in stock in this base. Click a column title to sort.", _itemMatches, _itemsInStock),
                s.MutedLabel
            );
            GUILayout.FlexibleSpace();
            if (_itemPages > 1)
            {
                if (GUILayout.Button("◄", s.Button, GUILayout.Width(40)) && _itemPage > 0)
                    Defer(() =>
                    {
                        _itemPage--;
                        _itemScroll = Vector2.zero;
                    });
                GUILayout.Label(Loc.T("Page {0} / {1}", _itemPage + 1, _itemPages), s.Label, GUILayout.Width(100));
                if (GUILayout.Button("►", s.Button, GUILayout.Width(40)) && _itemPage < _itemPages - 1)
                    Defer(() =>
                    {
                        _itemPage++;
                        _itemScroll = Vector2.zero;
                    });
            }
            GUILayout.EndHorizontal();
        }

        private void DeferItem(StrategyItemCatalog.Item item, int sign)
        {
            var raw = _itemInput;
            var baseIndex = _itemsBaseIndex;
            Defer(() =>
            {
                if (!TryParseAmount(raw, out var amount) || amount < 1f)
                {
                    Print(Loc.T("Items: \"{0}\" is not a valid amount", raw));
                    return;
                }
                if (!StrategyContext.TryGetWorld(out var world) || baseIndex >= _bases.Count)
                    return;
                var geoBase = _bases[baseIndex];
                if (!geoBase.IsAlive() || !geoBase.GetSlot(MainBaseSlots.Stores()).IsSet)
                {
                    Print(Loc.T("Items: this base has no stores"));
                    return;
                }
                BuiltinCommands.WarnOnce(_host!);
                var delta = sign * (float)Math.Round(amount);
                var result = StrategyContext.AddStoresItem(world, geoBase, item.Reference, delta, out var value);
                _stockCacheUntil = 0f; // show the new quantity right away
                var name = item.DisplayName;
                var baseName = PanelData.BaseName(geoBase);
                if (result == StrategyContext.ResourceAddResult.NoStackToRemoveFrom)
                {
                    Print(Loc.T("Items ({0}): no \"{1}\" to remove", baseName, name));
                    return;
                }
                Print(Loc.T("Items ({0}): {1} {2} → {3}", baseName, name, Signed(delta), FormatStock(value)));
                Log.Info($"{LogPrefix} panel item base={baseName} path={item.Path} delta={delta} new={value}");
            });
        }
    }
}
