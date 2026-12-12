using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace NetSpeedFloat
{
    /// <summary>
    /// Turns a speed history into a smooth, filled wave. Pure GDI+ geometry with no WinForms
    /// dependency, so the self-test can check the sampling and the overshoot clamping directly.
    /// </summary>
    internal static class WaveGeometry
    {
        /// <summary>
        /// Projects the history onto <paramref name="plot"/>: x spans the full width, y falls
        /// between the top and bottom insets. Non-finite or negative values count as zero.
        /// </summary>
        public static PointF[] SamplePoints(RectangleF plot, IList<double> history, double maximum)
        {
            int count = history == null ? 0 : history.Count;
            if (count == 0)
            {
                return new PointF[0];
            }

            PointF[] points = new PointF[count];
            float step = count > 1 ? plot.Width / (count - 1) : 0f;
            float inset = Math.Min(1f, plot.Height / 4f);
            float usable = plot.Height - inset * 2f;
            if (usable < 0f)
            {
                usable = 0f;
            }

            for (int i = 0; i < count; i++)
            {
                double value = history[i];
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
                {
                    value = 0.0;
                }

                float ratio = maximum <= 0.0 ? 0f : (float)(value / maximum);
                if (ratio > 1f)
                {
                    ratio = 1f;
                }

                float x = count > 1 ? plot.Left + i * step : plot.Right;
                float y = plot.Bottom - inset - ratio * usable;
                points[i] = new PointF(x, y);
            }

            return points;
        }

        /// <summary>Open path of the smoothed curve, ready to be stroked.</summary>
        public static GraphicsPath BuildCurve(RectangleF plot, IList<double> history, double maximum)
        {
            GraphicsPath path = new GraphicsPath();
            PointF[] points = SamplePoints(plot, history, maximum);
            AddSmooth(path, points, plot);
            return path;
        }

        /// <summary>Closed path of the filled area underneath the smoothed curve.</summary>
        public static GraphicsPath BuildArea(RectangleF plot, IList<double> history, double maximum)
        {
            GraphicsPath path = new GraphicsPath();
            PointF[] points = SamplePoints(plot, history, maximum);
            AddSmooth(path, points, plot);
            if (points.Length > 0)
            {
                path.AddLine(points[points.Length - 1].X, points[points.Length - 1].Y, plot.Right, plot.Bottom);
                path.AddLine(plot.Right, plot.Bottom, plot.Left, plot.Bottom);
                path.CloseFigure();
            }
            return path;
        }

        /// <summary>
        /// Catmull-Rom (tension 1/6) converted to cubic Béziers. Control points are clamped
        /// vertically so a spike cannot overshoot below the baseline or above the plot.
        /// </summary>
        private static void AddSmooth(GraphicsPath path, PointF[] points, RectangleF plot)
        {
            if (points.Length == 0)
            {
                return;
            }

            path.StartFigure();
            if (points.Length == 1)
            {
                path.AddLine(points[0].X - 0.5f, points[0].Y, points[0].X + 0.5f, points[0].Y);
                return;
            }

            for (int i = 0; i < points.Length - 1; i++)
            {
                PointF p0 = i > 0 ? points[i - 1] : points[i];
                PointF p1 = points[i];
                PointF p2 = points[i + 1];
                PointF p3 = i + 2 < points.Length ? points[i + 2] : points[i + 1];

                float c1x = p1.X + (p2.X - p0.X) / 6f;
                float c1y = ClampY(p1.Y + (p2.Y - p0.Y) / 6f, plot);
                float c2x = p2.X - (p3.X - p1.X) / 6f;
                float c2y = ClampY(p2.Y - (p3.Y - p1.Y) / 6f, plot);

                path.AddBezier(p1, new PointF(c1x, c1y), new PointF(c2x, c2y), p2);
            }
        }

        private static float ClampY(float y, RectangleF plot)
        {
            if (y < plot.Top)
            {
                return plot.Top;
            }
            if (y > plot.Bottom)
            {
                return plot.Bottom;
            }
            return y;
        }
    }
}