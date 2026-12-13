using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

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

        // The light-backdrop set. The panel itself stays dark; only the text layer switches,
        // otherwise white numbers on a white wallpaper would be invisible.

        /// <summary>Body text over a light backdrop.</summary>
        public static readonly Color TextOnLight = Color.FromArgb(17, 24, 39);

        /// <summary>Alias and total line over a light backdrop.</summary>
        public static readonly Color TextOnLightMuted = Color.FromArgb(31, 41, 55);

        /// <summary>Error text over a light backdrop.</summary>
        public static readonly Color ErrorOnLight = Color.FromArgb(185, 28, 28);

        /// <summary>Panel colour of the soft plate behind the numbers on the dark set.</summary>
        public static readonly Color TextScrimOnDark = Background;

        /// <summary>Soft plate behind the numbers on the light set, so they keep their contrast.</summary>
        public static readonly Color TextScrimOnLight = Color.FromArgb(250, 250, 251);

        /// <summary>Border drawn around the panel on the dark set.</summary>
        public static readonly Color BorderOnDark = Color.White;

        /// <summary>Border drawn around the panel on the light set (a white hairline would vanish).</summary>
        public static readonly Color BorderOnLight = Color.FromArgb(15, 23, 42);

        /// <summary>Average relative luminance of a backdrop lighter than this count as "light".</summary>
        public const double LightSurfaceThreshold = 0.55;

        /// <summary>Panel opacity at or above this keeps the panel dark enough for the dark set.</summary>
        public const int OpaquePanelOpacity = 55;

        /// <summary>Alpha of the wave fill at the top of a row, at full text opacity.</summary>
        public const int WaveFillTopAlpha = 72;

        /// <summary>Alpha of the wave fill at the baseline, so the area fades into the panel.</summary>
        public const int WaveFillBottomAlpha = 32;

        /// <summary>Alpha of the thin curve drawn on top of the fill.</summary>
        public const int WaveStrokeAlpha = 130;

        /// <summary>Strongest alpha of the soft plate behind the numbers, at full panel and text opacity.</summary>
        public const int TextScrimAlpha = 96;

        /// <summary>Lighter plate behind the small alias above the numbers.</summary>
        public const int LabelScrimAlpha = 80;

        /// <summary>Alpha of the small alias above the numbers.</summary>
        public const int LabelAlpha = 190;

        /// <summary>Alpha of the total line at the top of the widget.</summary>
        public const int OverallAlpha = 205;

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Clamp(alpha, 0, 255), color);
        }

        /// <summary>
        /// Strength of the plate behind text: it fades with the panel opacity <em>and</em> the text
        /// opacity, so a fully transparent panel never leaves a stray dark band behind the numbers.
        /// </summary>
        public static int ScrimAlpha(int backgroundAlpha, int foregroundAlpha, int maxAlpha)
        {
            return Clamp(backgroundAlpha, 0, 255) * Clamp(foregroundAlpha, 0, 255) * Clamp(maxAlpha, 0, 255)
                / (255 * 255);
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

        /// <summary><paramref name="color"/> laid over white with <paramref name="alpha"/>.</summary>
        public static Color Lighten(Color color, int alpha)
        {
            return Blend(color, Color.White, alpha);
        }

        /// <summary>Scales a colour towards black; used to darken the accent colours on light backdrops.</summary>
        public static Color Darken(Color color, double factor)
        {
            double f = factor;
            if (f < 0.0)
            {
                f = 0.0;
            }
            if (f > 1.0)
            {
                f = 1.0;
            }
            return Color.FromArgb(
                color.A,
                (int)Math.Round(Clamp(color.R, 0, 255) * f),
                (int)Math.Round(Clamp(color.G, 0, 255) * f),
                (int)Math.Round(Clamp(color.B, 0, 255) * f));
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

        /// <summary>
        /// Mean relative luminance of a backdrop sample. Fully transparent pixels (the part of the
        /// capture the window itself occupied) are skipped; a sample with nothing to measure
        /// returns 0.5 so the caller keeps its previous choice instead of flipping at random.
        /// </summary>
        public static double SampleLuminance(Bitmap bitmap)
        {
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                return 0.5;
            }

            int step = Math.Max(1, Math.Min(bitmap.Width, bitmap.Height) / 24);
            BitmapData data = null;
            try
            {
                // One 32-bit ARGB pixel per Int32: channels stored as A, R, G, B within the value.
                data = bitmap.LockBits(
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);

                byte[] pixels = new byte[data.Stride * bitmap.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                double total = 0.0;
                int count = 0;
                for (int y = 0; y < bitmap.Height; y += step)
                {
                    int row = y * data.Stride;
                    for (int x = 0; x < bitmap.Width; x += step)
                    {
                        int offset = row + x * 4;
                        if (pixels[offset + 3] < 32)
                        {
                            continue;
                        }
                        total += RelativeLuminance(Color.FromArgb(255, pixels[offset + 2], pixels[offset + 1], pixels[offset]));
                        count++;
                    }
                }

                if (count == 0)
                {
                    return 0.5;
                }
                return total / count;
            }
            catch (Exception)
            {
                return 0.5;
            }
            finally
            {
                if (data != null)
                {
                    try
                    {
                        bitmap.UnlockBits(data);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        /// <summary>True when text on this backdrop should be dark; false for the white set.</summary>
        public static bool IsSurfaceLight(double luminance)
        {
            return luminance >= LightSurfaceThreshold;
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

        internal static int Clamp(int value, int minimum, int maximum)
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
