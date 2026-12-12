using System;
using System.Collections.Generic;
using System.Text;

namespace NetSpeedFloat
{
    /// <summary>
    /// One configurable line of the widget: which adapters it covers, its caption, and
    /// whether it draws its own trend graph.
    /// </summary>
    public sealed class SpeedRow
    {
        /// <summary>
        /// Runtime identity (not persisted). It keeps the row's curve alive while the user
        /// renames or reorders rows.
        /// </summary>
        public int Id;

        /// <summary>User supplied caption; empty means "use the automatic name".</summary>
        public string Label = string.Empty;

        /// <summary>True to track every eligible adapter, including ones that appear later.</summary>
        public bool AllAdapters;

        /// <summary>Interface ids used when <see cref="AllAdapters"/> is false.</summary>
        public List<string> AdapterIds = new List<string>();

        /// <summary>True to paint this row's trend as a filled wave behind its text.</summary>
        public bool ShowGraph;

        public SpeedRow Clone()
        {
            SpeedRow copy = new SpeedRow();
            copy.Id = Id;
            copy.Label = Label == null ? string.Empty : Label;
            copy.AllAdapters = AllAdapters;
            copy.AdapterIds = AdapterIds == null ? new List<string>() : new List<string>(AdapterIds);
            copy.ShowGraph = ShowGraph;
            return copy;
        }
    }

    /// <summary>
    /// Row list helpers: sanitising, captions and per-row aggregation. Kept free of WinForms
    /// so the self-test can exercise it directly.
    /// </summary>
    internal static class SpeedRows
    {
        public const int MaxRows = 8;
        public const int MaxLabelLength = 24;

        private const int AutoLabelBudget = 18;

        /// <summary>
        /// Drops invalid rows, trims labels, de-duplicates adapter ids, caps the list and makes
        /// sure at least one row exists. Missing row ids are filled in.
        /// </summary>
        public static void Normalize(IList<SpeedRow> rows)
        {
            if (rows == null)
            {
                return;
            }

            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i] == null)
                {
                    rows.RemoveAt(i);
                }
            }

            while (rows.Count > MaxRows)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            if (rows.Count == 0)
            {
                SpeedRow fallback = new SpeedRow();
                fallback.AllAdapters = true;
                rows.Add(fallback);
            }

            HashSet<int> used = new HashSet<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                SpeedRow row = rows[i];
                row.Label = CleanLabel(row.Label);
                if (row.AdapterIds == null)
                {
                    row.AdapterIds = new List<string>();
                }
                CleanIds(row.AdapterIds);
                if (row.Id != 0)
                {
                    used.Add(row.Id);
                }
            }

            int next = 1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Id != 0)
                {
                    continue;
                }
                while (used.Contains(next))
                {
                    next++;
                }
                rows[i].Id = next;
                used.Add(next);
            }
        }

        public static List<SpeedRow> Clone(IList<SpeedRow> rows)
        {
            List<SpeedRow> copy = new List<SpeedRow>();
            if (rows == null)
            {
                return copy;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] != null)
                {
                    copy.Add(rows[i].Clone());
                }
            }
            return copy;
        }

        /// <summary>Captions are only useful with more than one row, or when the user named a row.</summary>
        public static bool ShowLabels(IList<SpeedRow> rows)
        {
            if (rows == null || rows.Count == 0)
            {
                return false;
            }
            if (rows.Count > 1)
            {
                return true;
            }
            return rows[0] != null && !string.IsNullOrEmpty(rows[0].Label);
        }

        /// <summary>Caption drawn above the row: the alias when present, otherwise a derived name.</summary>
        public static string ResolveLabel(SpeedRow row, IList<AdapterInfo> adapters)
        {
            if (row == null)
            {
                return string.Empty;
            }
            if (!string.IsNullOrEmpty(row.Label))
            {
                return row.Label;
            }
            if (row.AllAdapters)
            {
                return Strings.AllAdapters;
            }
            if (row.AdapterIds == null || row.AdapterIds.Count == 0)
            {
                return Strings.NoAdapters;
            }
            if (row.AdapterIds.Count == 1)
            {
                return NameOf(row.AdapterIds[0], adapters);
            }

            StringBuilder text = new StringBuilder();
            for (int i = 0; i < row.AdapterIds.Count; i++)
            {
                string name = NameOf(row.AdapterIds[i], adapters);
                if (text.Length == 0)
                {
                    if (name.Length > AutoLabelBudget)
                    {
                        text.Append(name.Substring(0, AutoLabelBudget)).Append('\u2026');
                        break;
                    }
                    text.Append(name);
                    continue;
                }
                if (text.Length + 1 + name.Length > AutoLabelBudget)
                {
                    text.Append('\u2026');
                    break;
                }
                text.Append(Strings.ListSeparator).Append(name);
            }
            return text.ToString();
        }

        /// <summary>Short adapter summary used by the settings dialog.</summary>
        public static string Describe(SpeedRow row, IList<AdapterInfo> adapters)
        {
            if (row == null)
            {
                return string.Empty;
            }
            if (row.AllAdapters)
            {
                return Strings.AllAdapters;
            }
            if (row.AdapterIds == null || row.AdapterIds.Count == 0)
            {
                return Strings.NoneSelected;
            }
            if (row.AdapterIds.Count == 1)
            {
                return DisplayNameOf(row.AdapterIds[0], adapters);
            }
            return Strings.Format(Strings.AdapterCount, row.AdapterIds.Count);
        }

        /// <summary>Speed of a single row, summing only the adapters it covers.</summary>
        public static SpeedSample Aggregate(SpeedRow row, IList<AdapterSample> samples)
        {
            if (row == null || samples == null)
            {
                return new SpeedSample(0, 0);
            }
            if (row.AllAdapters)
            {
                return Sum(samples, null);
            }
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            if (row.AdapterIds != null)
            {
                for (int i = 0; i < row.AdapterIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(row.AdapterIds[i]))
                    {
                        ids.Add(row.AdapterIds[i]);
                    }
                }
            }
            return Sum(samples, ids);
        }

        /// <summary>
        /// Overall speed: the union of every row's adapters, each adapter counted once. A row
        /// that tracks all adapters makes the union "everything".
        /// </summary>
        public static SpeedSample AggregateOverall(IList<SpeedRow> rows, IList<AdapterSample> samples)
        {
            if (rows == null || samples == null)
            {
                return new SpeedSample(0, 0);
            }

            bool all = false;
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
            {
                SpeedRow row = rows[i];
                if (row == null)
                {
                    continue;
                }
                if (row.AllAdapters)
                {
                    all = true;
                    continue;
                }
                if (row.AdapterIds == null)
                {
                    continue;
                }
                for (int k = 0; k < row.AdapterIds.Count; k++)
                {
                    if (!string.IsNullOrEmpty(row.AdapterIds[k]))
                    {
                        ids.Add(row.AdapterIds[k]);
                    }
                }
            }

            return Sum(samples, all ? null : ids);
        }

        /// <summary>True when no row can ever report traffic (all rows have an empty selection).</summary>
        public static bool NothingSelected(IList<SpeedRow> rows)
        {
            if (rows == null || rows.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                SpeedRow row = rows[i];
                if (row == null)
                {
                    continue;
                }
                if (row.AllAdapters)
                {
                    return false;
                }
                if (row.AdapterIds != null && row.AdapterIds.Count > 0)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Trims, collapses whitespace, drops control characters and caps the length.</summary>
        public static string CleanLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return string.Empty;
            }

            StringBuilder text = new StringBuilder(label.Length);
            bool lastSpace = false;
            for (int i = 0; i < label.Length; i++)
            {
                char c = label[i];
                if (char.IsControl(c) || c == '\u00a0')
                {
                    c = ' ';
                }
                if (c == ' ')
                {
                    if (lastSpace || text.Length == 0)
                    {
                        continue;
                    }
                    lastSpace = true;
                }
                else
                {
                    lastSpace = false;
                }
                text.Append(c);
                if (text.Length >= MaxLabelLength)
                {
                    break;
                }
            }

            return text.ToString().TrimEnd();
        }

        private static void CleanIds(List<string> ids)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = ids.Count - 1; i >= 0; i--)
            {
                string id = ids[i];
                if (id == null)
                {
                    ids.RemoveAt(i);
                    continue;
                }
                id = id.Trim();
                if (id.Length == 0)
                {
                    ids.RemoveAt(i);
                    continue;
                }
                ids[i] = id;
            }

            for (int i = ids.Count - 1; i >= 0; i--)
            {
                if (!seen.Add(ids[i]))
                {
                    ids.RemoveAt(i);
                }
            }
        }

        private static string NameOf(string id, IList<AdapterInfo> adapters)
        {
            if (adapters != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                {
                    AdapterInfo adapter = adapters[i];
                    if (adapter == null || !string.Equals(adapter.Id, id, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    string name = adapter.Name;
                    if (string.IsNullOrEmpty(name))
                    {
                        name = adapter.Description;
                    }
                    if (!string.IsNullOrEmpty(name))
                    {
                        return name;
                    }
                }
            }
            return Strings.UnknownAdapter;
        }

        private static string DisplayNameOf(string id, IList<AdapterInfo> adapters)
        {
            if (adapters != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                {
                    AdapterInfo adapter = adapters[i];
                    if (adapter != null && string.Equals(adapter.Id, id, StringComparison.Ordinal))
                    {
                        return adapter.DisplayName;
                    }
                }
            }
            return Strings.UnknownAdapter;
        }

        private static SpeedSample Sum(IList<AdapterSample> samples, HashSet<string> ids)
        {
            double down = 0;
            double up = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                AdapterSample sample = samples[i];
                if (sample == null)
                {
                    continue;
                }
                if (ids != null && !ids.Contains(sample.Id))
                {
                    continue;
                }
                down += sample.DownBytesPerSec;
                up += sample.UpBytesPerSec;
            }
            return new SpeedSample(down, up);
        }
    }
}