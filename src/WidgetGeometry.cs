using System;
using System.Drawing;

namespace NetSpeedFloat
{
    /// <summary>
    /// Pure size arithmetic for the widget, kept separate so it can be unit tested.
    /// Sizes are in device pixels; the reference height is expressed in 96-DPI logical units
    /// and depends on how many rows (and graphs) the widget currently shows.
    /// </summary>
    internal static class WidgetGeometry
    {
        /// <summary>
        /// Resolves the pixel size for a percentage of the reference height while keeping the
        /// current aspect ratio. 100% maps back to exactly the comfortable size for the current
        /// row configuration.
        /// </summary>
        public static Size SizeForPercent(
            int percent,
            float dpiScale,
            int currentWidth,
            int currentHeight,
            float baseLogicalHeight,
            int minWidth,
            int maxWidth,
            int minHeight,
            int maxHeight)
        {
            if (percent <= 0)
            {
                percent = 100;
            }
            if (dpiScale <= 0f)
            {
                dpiScale = 1f;
            }
            if (baseLogicalHeight <= 0f)
            {
                baseLogicalHeight = Settings.DefaultHeight;
            }

            int height = (int)Math.Round(baseLogicalHeight * (percent / 100.0) * dpiScale);
            height = Settings.Clamp(height, minHeight, maxHeight);

            double aspect = currentHeight > 0 && currentWidth > 0
                ? currentWidth / (double)currentHeight
                : Settings.DefaultWidth / (double)Settings.DefaultHeight;

            int width = (int)Math.Round(height * aspect);
            width = Settings.Clamp(width, minWidth, maxWidth);

            return new Size(width, height);
        }

        /// <summary>Percentage of the reference height that a pixel height represents.</summary>
        public static int PercentForHeight(
            int height,
            float dpiScale,
            float baseLogicalHeight,
            int minimum,
            int maximum)
        {
            if (dpiScale <= 0f)
            {
                dpiScale = 1f;
            }
            if (baseLogicalHeight <= 0f)
            {
                baseLogicalHeight = Settings.DefaultHeight;
            }
            double percent = height / (baseLogicalHeight * (double)dpiScale) * 100.0;
            return Settings.Clamp((int)Math.Round(percent), minimum, maximum);
        }
    }
}