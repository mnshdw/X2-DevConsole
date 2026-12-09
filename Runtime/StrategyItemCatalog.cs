using System;
using System.Collections.Generic;
using System.Linq;
using Artitas;
using Artitas.Components;
using Artitas.Core.Utils;
using Common.Components;
using Common.Taxonomies;
using Common.Utilities.EqualityComparers;
using Xenonauts.Common.Systems;
using Xenonauts.Strategy.Components;

namespace DevConsole.Runtime
{
    public static class StrategyItemCatalog
    {
        public sealed class Item
        {
            public IReference<Template> Reference = null!;
            public string Path = "";
            public string Id = "";
            public string Name = "";
            // Screen code of the template's asset: "ST" for a Geoscape (strategy) template,
            // "GC" for a ground combat one; empty when unknown.
            public string Screen = "";
            public bool IsStrategy => Screen == StrategyScreen;
            public string Label => IsStrategy || Screen.Length == 0 ? $"{Path} ({Name})" : $"{Path} [{Screen}] ({Name})";
        }

        private const string StrategyScreen = "ST";

        // AssetDescriptor's compressed format is "<screen code>-::-<relative path>", eg.
        // "ST-::-item/weapon/laser_lmg_v2.json". The relative path alone is the same for the
        // strategy and ground combat versions of an item.
        private static string ScreenCode(Common.Content.Descriptors.AssetDescriptor? descriptor)
        {
            try
            {
                var compressed = descriptor?.GetCompressedFormat(false, true);
                var end = compressed?.IndexOf("-::-", StringComparison.Ordinal) ?? -1;
                return end > 0 ? compressed!.Substring(0, end) : "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        // Use the live campaign requisition, including mod items and campaign upgrades.
        // Its references wrap templates; the original TemplateReference identifies store stacks.
        public static List<Item> Read(World world, out string status)
        {
            status = "";
            var result = new List<Item>();
            var campaign = world.GetSystem<CampaignLogicSystem>();
            if (campaign == null || !campaign.IsCampaignInitialized || campaign.Campaign == null)
            {
                status = "campaign not initialized yet";
                return result;
            }
            if (!campaign.Campaign.HasItemRequisition())
            {
                status = "campaign has no item requisition";
                return result;
            }
            foreach (var entry in campaign.Campaign.ItemRequisition())
            {
                var template = entry?.Get();
                var reference = template?.Get<TemplateReferenceComponent>()?.value;
                var descriptor = reference?.GetAssetDescriptor();
                var path = descriptor?.GetRelativePath();
                if (reference == null || string.IsNullOrEmpty(path))
                    continue;
                result.Add(new Item
                {
                    Reference = reference,
                    Path = path!.Replace('\\', '/'),
                    Id = System.IO.Path.GetFileNameWithoutExtension(path),
                    Name = template!.Get<NameComponent>()?.value ?? "",
                    Screen = ScreenCode(descriptor),
                });
            }
            if (result.Count == 0)
                status = "campaign item requisition is empty";
            return Deduplicate(result).OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<Item> Deduplicate(IEnumerable<Item> items)
        {
            // RequisitionComponent.Get uses the first entry with this reference identity.
            // Multiple wrappers can name the same item differently (Captured/Stunned Wraith).
            // Use the game's comparer, not filenames, so distinct mod assets stay distinct.
            var distinct = items
                .GroupBy(i => i.Reference, ReferenceIdentityEqualityComparer<Template>.Default)
                .Select(group => group.First())
                .ToList();
            // The requisition also holds the ground combat version of many items (same relative
            // path, "GC" screen). Base stores hold the strategy version, so when both exist only
            // the strategy one is kept; an item that exists only in another screen stays.
            var strategyPaths = new HashSet<string>(
                distinct.Where(i => i.IsStrategy).Select(i => i.Path),
                StringComparer.OrdinalIgnoreCase
            );
            return distinct.Where(i => i.IsStrategy || !strategyPaths.Contains(i.Path)).ToList();
        }

        public static List<Item> Find(List<Item> items, string query, bool exactFirst)
        {
            query = query.Replace('\\', '/');
            if (exactFirst)
            {
                // A full path disambiguates items with the same filename or display name.
                var paths = items.Where(i => string.Equals(i.Path, query, StringComparison.OrdinalIgnoreCase)).ToList();
                if (paths.Count > 0)
                    return paths;
                var exact = items.Where(i => string.Equals(i.Id, query, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i.Name, query, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count > 0)
                    return exact;
            }
            return items.Where(i => i.Path.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || i.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }
    }
}
