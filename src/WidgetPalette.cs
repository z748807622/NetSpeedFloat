using System;
using System.Drawing;

namespace NetSpeedFloat
{
    /// <summary>
    /// Shared colours plus the translucency and contrast maths. Kept free of WinForms so the
    /// self-test can prove that the wave drawn behind the numbers never ruins their contrast.
    /// </summary>
    internal static class WidgetPalette
    {
        public static readonly Color Background = Color.FromArgb(24, 28, 36);
        public static readonly Color Down = Color.FromArgb(74, 222, 128);
        public static readonly Color Up = Color.FromArgb(251, 146, 60);
        public static readonly Color Text = Color.FromArgb(229, 231, 235);
        public static readonly Color Error = Color.FromArgb(230, 248, 113, 113);

        /// <summary>Alpha of the wave fill at the top of a row, at full text opacity.</summary>
        public const int WaveFillTopAlpha = 72;

        /// <summary>Alpha of the wave fill at the baseline, so the area fades into the panel.</summary>
        public const int WaveFillBottomAlpha = 32;

        /// <summary>Alpha of the thin curve drawn on top of the fill.</summary>
        public const int WaveStrokeAlpha = 130;

        /// <summary>Strongest alpha of the soft dark plate that sits behind the numbers.</summary>
        public const int TextScrimAlpha = 96;

        /// <summary>Lighter plate behind the small alias above the numbers.</summary>
        public const int LabelScrimAlpha = 80;

        /// <summary>Alpha of the small alias above the numbers.</summary>
        public const int LabelAlpha = 190;

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Clamp(alpha, 0, 255), color);
        }

        /// <summary>Source-over compositing of a translucent colour on an opaque one.</summary>
        public static Color Blend(Color foreground, Color background, int alpha)
        {
            int a = Clamp(alpha, 0, 255);
            int keep = 255 - a;
            return Color.FromArgb(
                (foreground.R * a + background.R * keep + 127) / 255,
                (foreground.G * a + background.G * keep + 127) / 255,
                (foreground.B * a + background.B * keep + 127) / 255);
        }

        /// <summary>WCAG 2.x relative luminance of an opaque colour.</summary>
        public static double RelativeLuminance(Color color)
        {
            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }

        /// <summary>WCAG contrast ratio, between 1 and 21.</summary>
        public static double ContrastRatio(Color first, Color second)
        {
            double a = RelativeLuminance(first);
            double b = RelativeLuminance(second);
            if (a < b)
            {
                double swap = a;
                a = b;
                b = swap;
            }
            return (a + 0.05) / (b + 0.05);
        }

        private static double Channel(int value)
        {
            double c = Clamp(value, 0, 255) / 255.0;
            if (c <= 0.04045)
            {
                return c / 12.92;
            }
            return Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        private static int Clamp(int value, int minimum, int maximum)
        {
            if (value < minimum)
            {
                return minimum;
            }
            if (value > maximum)
            {
                return maximum;
            }
            return value;
        }
    }
}