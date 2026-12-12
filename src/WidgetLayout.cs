using System;
using System.Collections.Generic;
using System.Drawing;

namespace NetSpeedFloat
{
    /// <summary>Rectangles of one row inside the widget.</summary>
    internal struct RowSlice
    {
        public RectangleF Label;
        public RectangleF Text;
        public RectangleF Graph;
        public bool HasLabel;
        public bool HasGraph;
    }

    /// <summary>Everything the renderer needs to place the header and every row.</summary>
    internal sealed class WidgetLayoutPlan
    {
        public bool HasHeader;
        public RectangleF HeaderText;
        public RectangleF HeaderGraph;
        public RowSlice[] Rows;
    }

    /// <summary>
    /// Pure layout arithmetic for the stacked widget. Sizes are 96-DPI design units that get
    /// multiplied by <see cref="Scale"/>, which is derived from the window height and the
    /// height the current configuration needs, so the content always fills the window exactly.
    /// </summary>
    internal static class WidgetLayout
    {
        public const float PadX = 12f;
        public const float PadY = 12f;
        public const float Gap = 4f;

        public const float HeaderTextHeight = 14f;
        public const float HeaderTextGap = 2f;
        public const float HeaderGraphHeight = 20f;

        public const float RowLabelHeight = 14f;
        public const float RowLabelGap = 2f;
        public const float RowTextHeight = 34f;
        public const float RowGraphGap = 3f;
        public const float RowGraphHeight = 20f;

        /// <summary>Height in design units that the given configuration wants.</summary>
        public static float LogicalHeight(bool showHeader, bool showLabels, IList<bool> rowGraphs)
        {
            float height = PadY * 2f;
            if (showHeader)
            {
                height += HeaderTextHeight + HeaderTextGap + HeaderGraphHeight + Gap;
            }

            int count = rowGraphs == null ? 0 : rowGraphs.Count;
            for (int i = 0; i < count; i++)
            {
                if (showLabels)
                {
                    height += RowLabelHeight + RowLabelGap;
                }
                height += RowTextHeight;
                if (rowGraphs[i])
                {
                    height += RowGraphGap + RowGraphHeight;
                }
                if (i < count - 1)
                {
                    height += Gap;
                }
            }

            return height;
        }

        /// <summary>Design units to device pixels: height / required height, kept in a sane range.</summary>
        public static float Scale(float height, bool showHeader, bool showLabels, IList<bool> rowGraphs)
        {
            float logical = LogicalHeight(showHeader, showLabels, rowGraphs);
            if (logical <= 0f)
            {
                return 1f;
            }
            float scale = height / logical;
            if (scale < 0.2f)
            {
                return 0.2f;
            }
            if (scale > 8f)
            {
                return 8f;
            }
            return scale;
        }

        public static WidgetLayoutPlan Compute(
            float width,
            float height,
            bool showHeader,
            bool showLabels,
            IList<bool> rowGraphs)
        {
            WidgetLayoutPlan plan = new WidgetLayoutPlan();
            int count = rowGraphs == null ? 0 : rowGraphs.Count;
            plan.Rows = new RowSlice[count];

            float scale = Scale(height, showHeader, showLabels, rowGraphs);
            float padX = PadX * scale;
            float padY = PadY * scale;
            float gap = Gap * scale;

            float innerWidth = width - padX * 2f;
            if (innerWidth < 0f)
            {
                innerWidth = 0f;
            }

            float y = padY;
            if (showHeader)
            {
                plan.HasHeader = true;
                plan.HeaderText = new RectangleF(padX, y, innerWidth, HeaderTextHeight * scale);
                y += HeaderTextHeight * scale + HeaderTextGap * scale;
                plan.HeaderGraph = new RectangleF(padX, y, innerWidth, HeaderGraphHeight * scale);
                y += HeaderGraphHeight * scale + gap;
            }

            for (int i = 0; i < count; i++)
            {
                RowSlice slice = new RowSlice();
                if (showLabels)
                {
                    slice.HasLabel = true;
                    slice.Label = new RectangleF(padX, y, innerWidth, RowLabelHeight * scale);
                    y += (RowLabelHeight + RowLabelGap) * scale;
                }

                slice.Text = new RectangleF(padX, y, innerWidth, RowTextHeight * scale);
                y += RowTextHeight * scale;

                if (rowGraphs[i])
                {
                    y += RowGraphGap * scale;
                    slice.HasGraph = true;
                    slice.Graph = new RectangleF(padX, y, innerWidth, RowGraphHeight * scale);
                    y += RowGraphHeight * scale;
                }

                plan.Rows[i] = slice;
                if (i < count - 1)
                {
                    y += gap;
                }
            }

            return plan;
        }
    }
}