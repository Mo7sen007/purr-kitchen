using System;
using Godot;

namespace PurrKitchen.UI
{
    /// <summary>
    /// The one place the palette lives (spec §5). Every screen builds its
    /// styles from here so UI/world colors stay consistent.
    /// </summary>
    public static class ThemeFactory
    {
        public static readonly Color DeepPurple = new Color("#3B2A5C");
        public static readonly Color RoyalPurple = new Color("#7B5EA7");
        public static readonly Color Lavender = new Color("#C9B8E8");
        public static readonly Color LightGreen = new Color("#B8F0C0");
        public static readonly Color Mint = new Color("#7FD6A4");
        public static readonly Color Cream = new Color("#FFF8EC");
        public static readonly Color Peach = new Color("#FFB88C");
        public static readonly Color Night = new Color("#1E1530"); // text on light surfaces
        public static readonly Color Danger = new Color("#FF9AA8");

        public static Color Hex(string h, Color fallback)
        {
            // Tiny "#RRGGBB" parser (Godot C# Color has no Html() helper in 4.8).
            try
            {
                string x = (h ?? "").Trim().TrimStart('#');
                if (x.Length == 6)
                    return new Color(Convert.ToInt32(x.Substring(0, 2), 16) / 255f,
                        Convert.ToInt32(x.Substring(2, 2), 16) / 255f,
                        Convert.ToInt32(x.Substring(4, 2), 16) / 255f);
            }
            catch (Exception) { }
            return fallback;
        }

        public static StyleBoxFlat Panel(Color bg, int radius = 20, Color border = default, int borderW = 0)
        {
            var s = new StyleBoxFlat { BgColor = bg, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
                CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
                ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 14, ContentMarginBottom = 14 };
            if (borderW > 0) { s.BorderColor = border; s.SetBorderWidthAll(borderW); }
            s.ShadowColor = new Color(0, 0, 0, 0.25f); s.ShadowSize = 4; s.ShadowOffset = new Vector2(0, 2);
            return s;
        }

        private static void StyleButton(Button b, Color bg, Color font, int fontSize)
        {
            b.AddThemeStyleboxOverride("normal", Panel(bg, 16));
            b.AddThemeStyleboxOverride("hover", Panel(bg.Lightened(0.12f), 16));
            b.AddThemeStyleboxOverride("pressed", Panel(bg.Darkened(0.12f), 16));
            b.AddThemeStyleboxOverride("disabled", Panel(new Color(bg, 0.45f), 16));
            b.AddThemeColorOverride("font_color", font);
            b.AddThemeColorOverride("font_hover_color", font);
            b.AddThemeColorOverride("font_disabled_color", new Color(font, 0.6f));
            b.AddThemeFontSizeOverride("font_size", fontSize);
            b.CustomMinimumSize = new Vector2(0, 56); // comfy touch target
        }

        public static Button PrimaryButton(string text, int fontSize = 26)
        {
            var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
            StyleButton(b, RoyalPurple, Cream, fontSize);
            return b;
        }

        public static Button SecondaryButton(string text, int fontSize = 22)
        {
            var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
            StyleButton(b, Lavender, Night, fontSize);
            return b;
        }

        public static Button DangerButton(string text, int fontSize = 22)
        {
            var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
            StyleButton(b, Danger, Night, fontSize);
            return b;
        }

        public static Button ChipButton(string text, bool selected)
        {
            var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, ToggleMode = true, ButtonPressed = selected };
            StyleButton(b, selected ? Mint : Lavender, Night, 22);
            b.CustomMinimumSize = new Vector2(0, 48);
            return b;
        }

        public static Label Label(string text, int size = 24, Color? color = null, bool boldLike = false)
        {
            var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            l.AddThemeFontSizeOverride("font_size", size);
            l.AddThemeColorOverride("font_color", color ?? Cream);
            if (boldLike) l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.35f));
            return l;
        }

        public static PanelContainer Card(Color bg)
        {
            var p = new PanelContainer();
            p.AddThemeStyleboxOverride("panel", Panel(bg));
            return p;
        }

        public static ProgressBar Bar(Color fill, float max = 100)
        {
            var bar = new ProgressBar { MinValue = 0, MaxValue = max, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 18) };
            bar.AddThemeStyleboxOverride("background", Panel(new Color(0, 0, 0, 0.3f), 9));
            var f = Panel(fill, 9); f.ContentMarginTop = 0; f.ContentMarginBottom = 0;
            bar.AddThemeStyleboxOverride("fill", f);
            return bar;
        }
    }
}
