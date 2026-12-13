using System;
using System.Drawing;

namespace NetSpeedFloat
{
    internal sealed class WidgetPalette
    {
        public Color TextColor;
        public Color DownColor;
        public Color UpColor;
        public Color ErrorColor;
        public Color ChromeColor;
        public int OverallTextAlphaScale;
        public int RowLabelAlphaScale;
        public int GripAlphaScale;
        public int BorderAlphaScale;
        public int GridAlphaScale;
    }

    /// <summary>
    /// Foreground color palettes and backdrop luminance helpers so text stays legible
    /// across dark and light backgrounds at any panel opacity.
    /// </summary>
    internal static class WidgetTheme
    {
        public static readonly Color PanelColor = Color.FromArgb(24, 28, 36);

        public const double InitialLightThreshold = 128.0;
        public const double SwitchToLightThreshold = 136.0;
        public const double SwitchToDarkThreshold = 116.0;
        public const int MaxUnblendAlpha = 205;

        public static readonly WidgetPalette DarkBackground = new WidgetPalette
        {
            TextColor = Color.FromArgb(229, 231, 235),
            DownColor = Color.FromArgb(74, 222, 128),
            UpColor = Color.FromArgb(251, 146, 60),
            ErrorColor = Color.FromArgb(248, 113, 113),
            ChromeColor = Color.White,
            OverallTextAlphaScale = 205,
            RowLabelAlphaScale = 170,
            GripAlphaScale = 70,
            BorderAlphaScale = 55,
            GridAlphaScale = 42
        };

        public static readonly WidgetPalette LightBackground = new WidgetPalette
        {
            TextColor = Color.FromArgb(15, 23, 42),
            DownColor = Color.FromArgb(21, 128, 61),
            UpColor = Color.FromArgb(194, 65, 12),
            ErrorColor = Color.FromArgb(185, 28, 28),
            ChromeColor = Color.FromArgb(15, 23, 42),
            OverallTextAlphaScale = 220,
            RowLabelAlphaScale = 195,
            GripAlphaScale = 90,
            BorderAlphaScale = 45,
            GridAlphaScale = 42
        };

        public static WidgetPalette GetPalette(bool isLightEffective)
        {
            return isLightEffective ? LightBackground : DarkBackground;
        }

        public static double PerceivedLuminance(double r, double g, double b)
        {
            return 0.299 * r + 0.587 * g + 0.114 * b;
        }

        public static double PerceivedLuminance(Color color)
        {
            return PerceivedLuminance(color.R, color.G, color.B);
        }

        /// <summary>
        /// Recovers the backdrop color behind a premultiplied ARGB layered surface pixel.
        /// </summary>
        public static Color Unblend(
            byte screenR,
            byte screenG,
            byte screenB,
            byte bufR,
            byte bufG,
            byte bufB,
            byte bufA)
        {
            if (bufA == 0)
            {
                return Color.FromArgb(screenR, screenG, screenB);
            }
            double invAlpha = 1.0 - (bufA / 255.0);
            if (invAlpha <= 0.05)
            {
                return Color.FromArgb(screenR, screenG, screenB);
            }
            int r = Settings.Clamp((int)Math.Round((screenR - bufR) / invAlpha), 0, 255);
            int g = Settings.Clamp((int)Math.Round((screenG - bufG) / invAlpha), 0, 255);
            int b = Settings.Clamp((int)Math.Round((screenB - bufB) / invAlpha), 0, 255);
            return Color.FromArgb(r, g, b);
        }

        public static double EffectiveLuminance(Color backdrop, Color panelColor, int panelAlpha)
        {
            double alpha = Settings.Clamp(panelAlpha, 0, 255) / 255.0;
            double r = alpha * panelColor.R + (1.0 - alpha) * backdrop.R;
            double g = alpha * panelColor.G + (1.0 - alpha) * backdrop.G;
            double b = alpha * panelColor.B + (1.0 - alpha) * backdrop.B;
            return PerceivedLuminance(r, g, b);
        }

        public static bool ChooseLightTheme(double effectiveLuminance, bool hasPrevious, bool previousIsLight)
        {
            if (!hasPrevious)
            {
                return effectiveLuminance >= InitialLightThreshold;
            }
            if (previousIsLight)
            {
                return effectiveLuminance > SwitchToDarkThreshold;
            }
            return effectiveLuminance >= SwitchToLightThreshold;
        }
    }
}
