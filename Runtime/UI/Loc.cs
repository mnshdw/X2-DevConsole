using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime.UI
{
    // Translation of the GUI panel into the game's language.
    //
    // English is the source language and the key: Loc.T("Close") looks "Close" up in the table
    // of the language chosen in the game and falls back to the English text when the language
    // or the string has no translation. Placeholders use string.Format: Loc.T("{0} selected", n).
    //
    // Tables are JSON objects { "English text": "translation" } embedded in the DLL from
    // Localization/<code>.json (eg. fr.json, de.json, zh-CN.json). A file with the same name in
    // the mod's lang/ folder overrides the embedded one, so a translator can try a translation
    // without rebuilding the mod. See Localization/README.md.
    public static class Loc
    {
        private const string ResourcePrefix = "DevConsole.Localization.";

        private static Dictionary<string, string> _table = new();
        private static string? _loadedFor;

        // Language code reported by the game (I2 Localization), eg. "fr" or "zh-CN".
        public static string GameLanguage
        {
            get
            {
                try
                {
                    return I2.Loc.LocalizationManager.CurrentLanguageCode ?? "";
                }
                catch
                {
                    return "";
                }
            }
        }

        // Language of the loaded table ("en" when falling back to English).
        public static string ActiveLanguage { get; private set; } = "en";

        // Reloads the table when the game's language changed. Cheap: call once per frame.
        public static void Refresh()
        {
            var code = GameLanguage;
            if (code == _loadedFor)
                return;
            _loadedFor = code;
            _table = new Dictionary<string, string>();
            ActiveLanguage = "en";
            foreach (var candidate in Candidates(code))
            {
                var table = Load(candidate);
                if (table == null)
                    continue;
                _table = table;
                ActiveLanguage = candidate;
                break;
            }
            Log.Info($"{LogPrefix} panel language: game='{code}' table='{ActiveLanguage}' strings={_table.Count}");
        }

        public static string T(string english) =>
            _table.TryGetValue(english, out var text) && !string.IsNullOrEmpty(text) ? text : english;

        public static string T(string english, params object[] args)
        {
            var format = T(english);
            try
            {
                return string.Format(CultureInfo.CurrentCulture, format, args);
            }
            catch (FormatException)
            {
                // A broken translation must not break the panel.
                return string.Format(CultureInfo.CurrentCulture, english, args);
            }
        }

        // Tables to try for the game's language, best first: same code ("pt-BR"), then the bare
        // language ("pt"), then any regional variant of it ("pt-BR" for "pt", "zh-CN" for "zh").
        // English needs no table.
        private static IEnumerable<string> Candidates(string code)
        {
            code = (code ?? "").Trim().Replace('_', '-');
            if (code.Length == 0)
                yield break;
            var language = LanguagePart(code);
            if (language.Equals("en", StringComparison.OrdinalIgnoreCase))
                yield break;
            var available = AvailableCodes();
            foreach (var c in available.Where(c => c.Equals(code, StringComparison.OrdinalIgnoreCase)))
                yield return c;
            foreach (var c in available.Where(c => c.Equals(language, StringComparison.OrdinalIgnoreCase)))
                yield return c;
            foreach (var c in available.Where(c => LanguagePart(c).Equals(language, StringComparison.OrdinalIgnoreCase)))
                yield return c;
        }

        // "pt-BR" -> "pt".
        private static string LanguagePart(string code)
        {
            var dash = code.IndexOf('-');
            return dash < 0 ? code : code.Substring(0, dash);
        }

        private static List<string> AvailableCodes()
        {
            var codes = typeof(Loc)
                .Assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(ResourcePrefix) && n.EndsWith(".json"))
                .Select(n => n.Substring(ResourcePrefix.Length, n.Length - ResourcePrefix.Length - ".json".Length))
                .ToList();
            var folder = OverrideFolder();
            if (folder != null)
                codes.AddRange(Directory.GetFiles(folder, "*.json").Select(Path.GetFileNameWithoutExtension));
            return codes.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static Dictionary<string, string>? Load(string code)
        {
            var json = ReadOverride(code) ?? ReadEmbedded(code);
            if (json == null)
                return null;
            try
            {
                var table = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                // Keys starting with "_" are notes for translators (eg. "_language").
                return table?.Where(p => !p.Key.StartsWith("_")).ToDictionary(p => p.Key, p => p.Value);
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix} invalid translation file for '{code}': {ex.Message}");
                return null;
            }
        }

        private static string? ReadEmbedded(string code)
        {
            var assembly = typeof(Loc).Assembly;
            var name = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(n => n.Equals($"{ResourcePrefix}{code}.json", StringComparison.OrdinalIgnoreCase));
            if (name == null)
                return null;
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream == null)
                return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        // <mod>/lang/<code>.json, next to assembly/common/DevConsole.dll.
        private static string? ReadOverride(string code)
        {
            try
            {
                var folder = OverrideFolder();
                var file = folder == null
                    ? null
                    : Directory
                        .GetFiles(folder, "*.json")
                        .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(code, StringComparison.OrdinalIgnoreCase));
                return file != null ? File.ReadAllText(file) : null;
            }
            catch
            {
                return null;
            }
        }

        private static string? OverrideFolder()
        {
            try
            {
                var location = typeof(Loc).Assembly.Location;
                if (string.IsNullOrEmpty(location))
                    return null;
                var modRoot = Directory.GetParent(Path.GetDirectoryName(location)!)?.Parent?.FullName;
                var folder = modRoot == null ? null : Path.Combine(modRoot, "lang");
                return folder != null && Directory.Exists(folder) ? folder : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
