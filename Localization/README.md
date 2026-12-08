# Translating the Dev Console panel

The GUI panel (Alt+H) follows the language chosen in the game. English is built in;
every other language is a JSON table in this folder, embedded in `DevConsole.dll` at build time.

| File | Language | State |
| --- | --- | --- |
| `fr.json` | Français | reviewed |
| `de.json`, `es.json`, `pl.json`, `pt-BR.json`, `ru.json`, `ja.json`, `ko.json`, `zh-CN.json`, `zh-TW.json` | other game languages | machine translation, corrections welcome |

Console commands (Alt+G) and their output stay in English.

## How a language is chosen

The panel reads the game's language code (for example `fr-FR` or `zh-TW`) and uses the first
table that matches, in this order:

1. the exact code (`pt-BR.json` for `pt-BR`);
2. the language alone (`fr.json` for `fr-FR`);
3. another region of the same language (`zh-CN.json` for `zh`).

If nothing matches, or a string is missing from the table, the panel shows the English text.
The language is checked every frame, so changing it in the game options switches the panel at once.

## File format

```json
{
  "_language": "Français",
  "_note": "Free text for translators.",
  "Close": "Fermer",
  "Under construction ({0})": "En construction ({0})"
}
```

- The key is the English text exactly as it appears in the source code (`Loc.T("...")`).
  Do not change keys; only translate values.
- Keep every placeholder `{0}`, `{1}`… You may move them inside the sentence.
- Keep the rich-text tags `<b>…</b>` and `<color=…>…</color>`.
- Keys starting with `_` are notes and are ignored.
- A missing key or an empty value falls back to English, so a partial table is fine.

## Trying a translation without rebuilding

Put the file in a `lang` folder at the root of the installed mod:

```
Mods/dev_console/
  manifest.json
  assembly/common/DevConsole.dll
  lang/fr.json        <- overrides the embedded fr.json
```

A file there wins over the embedded table with the same name, and a new file (for example
`it.json`) adds a language. Restart the game, or switch the game language back and forth, to
reload it. The game log shows which table was loaded:
`[DevConsole] panel language: game='fr-FR' table='fr' strings=226`.

## Adding or improving a language in the mod

1. Copy `fr.json` to `<code>.json` (the game's code, or its language part) and translate the values.
2. Build: every `Localization/*.json` file is embedded automatically.
3. When new strings are added to the panel, wrap them in `Loc.T("English text")` and add the
   key to the tables you can; the others fall back to English until someone translates them.
