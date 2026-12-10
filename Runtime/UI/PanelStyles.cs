using System.Linq;
using UnityEngine;

namespace DevConsole.Runtime.UI
{
    // IMGUI styles for the GUI panel: dark, flat, readable at the game's resolution.
    public sealed class PanelStyles
    {
        public const int FontSize = 14;

        public static readonly Color Text = new(0.93f, 0.94f, 0.96f);
        public static readonly Color Muted = new(0.62f, 0.66f, 0.72f);
        public static readonly Color Accent = new(0.36f, 0.66f, 0.95f);
        public static readonly Color Good = new(0.42f, 0.80f, 0.52f);
        public static readonly Color Warn = new(1.00f, 0.82f, 0.40f);

        public GUIStyle Window = null!;
        public GUIStyle Title = null!;
        public GUIStyle Section = null!;
        public GUIStyle Label = null!;
        public GUIStyle MutedLabel = null!;
        public GUIStyle Value = null!;
        public GUIStyle Button = null!;
        public GUIStyle AccentButton = null!;
        public GUIStyle DangerButton = null!;
        public GUIStyle Tab = null!;
        public GUIStyle Field = null!;
        public GUIStyle Row = null!;
        public GUIStyle Log = null!;
        public GUIStyle Header = null!;
        public GUIStyle HeaderActive = null!;

        public Texture2D BarBack = null!;
        public Texture2D BarFill = null!;
        public Texture2D BarFillDone = null!;
        public Texture2D Separator = null!;

        public static PanelStyles Create()
        {
            var s = new PanelStyles();
            Font? font = null;
            try
            {
                var fonts = Resources.FindObjectsOfTypeAll<Font>();
                font =
                    fonts.FirstOrDefault(f => f.name == "LegacyRuntime")
                    ?? fonts.FirstOrDefault(f => f.dynamic)
                    ?? fonts.FirstOrDefault();
            }
            catch
            {
                /* best-effort */
            }

            var windowBg = Tex(new Color(0.07f, 0.08f, 0.10f, 0.96f));
            var rowBg = Tex(new Color(1f, 1f, 1f, 0.035f));
            var buttonBg = Tex(new Color(0.20f, 0.23f, 0.28f, 1f));
            var buttonHover = Tex(new Color(0.27f, 0.31f, 0.38f, 1f));
            var buttonActive = Tex(new Color(0.14f, 0.16f, 0.20f, 1f));
            var accentBg = Tex(new Color(0.16f, 0.42f, 0.70f, 1f));
            var accentHover = Tex(new Color(0.21f, 0.50f, 0.82f, 1f));
            var dangerBg = Tex(new Color(0.55f, 0.20f, 0.20f, 1f));
            var dangerHover = Tex(new Color(0.68f, 0.25f, 0.25f, 1f));
            var fieldBg = Tex(new Color(0.03f, 0.04f, 0.05f, 1f));

            s.BarBack = Tex(new Color(0.16f, 0.18f, 0.22f, 1f));
            s.BarFill = Tex(Accent);
            s.BarFillDone = Tex(Good);
            s.Separator = Tex(new Color(1f, 1f, 1f, 0.10f));

            s.Window = new GUIStyle(GUI.skin.window)
            {
                padding = new RectOffset(12, 12, 34, 10),
                border = new RectOffset(2, 2, 2, 2),
                fontSize = FontSize + 2,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperLeft,
                contentOffset = new Vector2(12, -26),
            };
            SetAll(s.Window, windowBg, Text);

            s.Label = new GUIStyle(GUI.skin.label)
            {
                fontSize = FontSize,
                richText = true,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 3, 3),
            };
            s.Label.normal.textColor = Text;

            s.MutedLabel = new GUIStyle(s.Label) { wordWrap = true, fontSize = FontSize - 1 };
            s.MutedLabel.normal.textColor = Muted;

            s.Value = new GUIStyle(s.Label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };

            s.Title = new GUIStyle(s.Label) { fontSize = FontSize + 3, fontStyle = FontStyle.Bold };
            s.Section = new GUIStyle(s.Label)
            {
                fontSize = FontSize + 1,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(2, 2, 8, 4),
            };
            s.Section.normal.textColor = Accent;

            s.Button = new GUIStyle(GUI.skin.button)
            {
                fontSize = FontSize,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(10, 10, 5, 5),
                margin = new RectOffset(3, 3, 2, 2),
                border = new RectOffset(1, 1, 1, 1),
                richText = true,
            };
            SetStates(s.Button, buttonBg, buttonHover, buttonActive, accentBg, accentHover);

            s.AccentButton = new GUIStyle(s.Button);
            SetStates(s.AccentButton, accentBg, accentHover, buttonActive, accentBg, accentHover);

            s.DangerButton = new GUIStyle(s.Button);
            SetStates(s.DangerButton, dangerBg, dangerHover, buttonActive, dangerBg, dangerHover);

            s.Tab = new GUIStyle(s.Button) { padding = new RectOffset(10, 10, 7, 7), margin = new RectOffset(2, 2, 0, 6) };
            SetStates(s.Tab, buttonActive, buttonHover, buttonActive, accentBg, accentHover);

            s.Field = new GUIStyle(GUI.skin.textField)
            {
                fontSize = FontSize,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(8, 8, 5, 5),
                margin = new RectOffset(3, 3, 2, 2),
            };
            SetAll(s.Field, fieldBg, Text);
            s.Field.focused.background = fieldBg;
            s.Field.focused.textColor = Color.white;

            s.Row = new GUIStyle { padding = new RectOffset(6, 6, 2, 2), margin = new RectOffset(0, 0, 1, 1) };
            s.Row.normal.background = rowBg;

            s.Log = new GUIStyle(s.MutedLabel) { richText = true, fontSize = FontSize - 1 };

            // Column headers that sort the table when clicked.
            s.Header = new GUIStyle(s.Label) { fontStyle = FontStyle.Bold, fontSize = FontSize - 1 };
            s.Header.normal.textColor = Muted;
            s.Header.hover.textColor = Text;
            s.Header.active.textColor = Accent;
            s.HeaderActive = new GUIStyle(s.Header);
            s.HeaderActive.normal.textColor = Accent;
            s.HeaderActive.hover.textColor = Accent;

            if (font != null)
            {
                foreach (
                    var style in new[]
                    {
                        s.Window, s.Title, s.Section, s.Label, s.MutedLabel, s.Value,
                        s.Button, s.AccentButton, s.DangerButton, s.Tab, s.Field, s.Log, s.Header, s.HeaderActive,
                    }
                )
                    style.font = font;
            }
            return s;
        }

        private static void SetAll(GUIStyle style, Texture2D bg, Color text)
        {
            foreach (var state in new[] { style.normal, style.hover, style.active, style.focused, style.onNormal, style.onHover, style.onActive, style.onFocused })
            {
                state.background = bg;
                state.textColor = text;
            }
        }

        private static void SetStates(GUIStyle style, Texture2D normal, Texture2D hover, Texture2D active, Texture2D on, Texture2D onHover)
        {
            style.normal.background = normal;
            style.hover.background = hover;
            style.active.background = active;
            style.focused.background = normal;
            style.onNormal.background = on;
            style.onHover.background = onHover;
            style.onActive.background = on;
            style.onFocused.background = on;
            foreach (var state in new[] { style.normal, style.hover, style.active, style.focused, style.onNormal, style.onHover, style.onActive, style.onFocused })
                state.textColor = Text;
        }

        public static Texture2D Tex(Color color)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, color);
            t.Apply();
            return t;
        }
    }
}
