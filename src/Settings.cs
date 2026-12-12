using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NetSpeedFloat
{
    /// <summary>
    /// Tiny INI-style settings store. Portable by default (next to the exe); if that
    /// folder is read-only it falls back to %APPDATA%\NetSpeedFloat.
    /// </summary>
    public sealed class Settings
    {
        public const int DefaultWidth = 244;

        /// <summary>Design height of the default configuration (one row plus the overall block).</summary>
        public const int DefaultHeight = 88;

        public const int MinWidth = 170;
        public const int MaxWidth = 960;
        public const int MinHeight = 56;
        public const int MaxHeight = 720;
        public const int DefaultBackgroundOpacity = 94;
        public const int DefaultTextOpacity = 100;

        private string _path;

        public Settings()
        {
            TopMost = true;
            Locked = false;
            HasPosition = false;
            Width = DefaultWidth;
            Height = DefaultHeight;
            BackgroundOpacity = DefaultBackgroundOpacity;
            TextOpacity = DefaultTextOpacity;
            ShowOverallGraph = true;
            Language = Strings.SystemDefault();

            Rows = new List<SpeedRow>();
            SpeedRow row = new SpeedRow();
            row.AllAdapters = true;
            Rows.Add(row);
        }

        public int Left { get; set; }
        public int Top { get; set; }
        public bool HasPosition { get; set; }
        public bool TopMost { get; set; }
        public bool Locked { get; set; }

        /// <summary>Widget width in 96-DPI logical pixels.</summary>
        public int Width { get; set; }

        /// <summary>Widget height in 96-DPI logical pixels.</summary>
        public int Height { get; set; }

        /// <summary>Background (panel) opacity, 0 = fully transparent, 100 = opaque.</summary>
        public int BackgroundOpacity { get; set; }

        /// <summary>Text and graph opacity, 0 = invisible, 100 = opaque.</summary>
        public int TextOpacity { get; set; }

        /// <summary>Whether the overall speed block (small total + graph) is drawn at the top.</summary>
        public bool ShowOverallGraph { get; set; }

        /// <summary>UI language; defaults to the operating system language on first run.</summary>
        public UiLanguage Language { get; set; }

        /// <summary>Configured rows, top to bottom. Always contains at least one row.</summary>
        public List<SpeedRow> Rows { get; private set; }

        /// <summary>Replaces the row list with deep copies, normalising them on the way in.</summary>
        public void SetRows(IEnumerable<SpeedRow> rows)
        {
            Rows.Clear();
            if (rows != null)
            {
                foreach (SpeedRow row in rows)
                {
                    if (row != null)
                    {
                        Rows.Add(row.Clone());
                    }
                }
            }
            SpeedRows.Normalize(Rows);
        }

        public static int Clamp(int value, int minimum, int maximum)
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

        /// <summary>Pulls every value into the supported range; called after loading and before saving.</summary>
        public void Normalize()
        {
            Width = Clamp(Width, MinWidth, MaxWidth);
            Height = Clamp(Height, MinHeight, MaxHeight);
            BackgroundOpacity = Clamp(BackgroundOpacity, 0, 100);
            TextOpacity = Clamp(TextOpacity, 0, 100);
            SpeedRows.Normalize(Rows);
        }

        public string Path { get { return _path; } }

        public static string DefaultPath
        {
            get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NetSpeedFloat.ini"); }
        }

        public static Settings Load()
        {
            string path = ResolveWritablePath();
            Settings settings = LoadFrom(path);
            settings._path = path;
            return settings;
        }

        internal static Settings LoadFrom(string path)
        {
            Settings settings = new Settings();
            settings._path = path;
            settings.Rows.Clear();

            bool rowsSeen = false;
            bool legacySeen = false;
            List<string> legacyIds = new List<string>();
            bool inSection = false;
            int rowIndex = -1;

            try
            {
                if (!File.Exists(path))
                {
                    settings.Normalize();
                    return settings;
                }

                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                        {
                            continue;
                        }

                        if (line[0] == '[')
                        {
                            string section = line.Substring(1).Trim().TrimEnd(']').Trim();
                            rowIndex = -1;
                            inSection = true;
                            if (section.StartsWith("row", StringComparison.OrdinalIgnoreCase))
                            {
                                if (settings.Rows.Count < SpeedRows.MaxRows)
                                {
                                    settings.Rows.Add(new SpeedRow());
                                    rowIndex = settings.Rows.Count - 1;
                                    rowsSeen = true;
                                }
                            }
                            continue;
                        }

                        int separator = line.IndexOf('=');
                        if (separator <= 0)
                        {
                            continue;
                        }

                        string key = line.Substring(0, separator).Trim().ToLowerInvariant();
                        string value = line.Substring(separator + 1).Trim();

                        if (rowIndex >= 0)
                        {
                            ApplyRowKey(settings.Rows[rowIndex], key, value);
                            continue;
                        }
                        if (inSection)
                        {
                            // Unknown section: its keys are not global settings.
                            continue;
                        }

                        switch (key)
                        {
                            case "left":
                                int left;
                                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out left))
                                {
                                    settings.Left = left;
                                    settings.HasPosition = true;
                                }
                                break;
                            case "top":
                                int top;
                                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out top))
                                {
                                    settings.Top = top;
                                    settings.HasPosition = true;
                                }
                                break;
                            case "topmost":
                                settings.TopMost = ReadBool(value, settings.TopMost);
                                break;
                            case "locked":
                                settings.Locked = ReadBool(value, settings.Locked);
                                break;
                            case "adapters":
                                // Legacy single selection: converted into one row below.
                                legacySeen = true;
                                ReadIds(value, legacyIds);
                                break;
                            case "width":
                                settings.Width = ReadInt(value, settings.Width);
                                break;
                            case "height":
                                settings.Height = ReadInt(value, settings.Height);
                                break;
                            case "bgopacity":
                                settings.BackgroundOpacity = ReadInt(value, settings.BackgroundOpacity);
                                break;
                            case "textopacity":
                                settings.TextOpacity = ReadInt(value, settings.TextOpacity);
                                break;
                            case "overallgraph":
                                settings.ShowOverallGraph = ReadBool(value, settings.ShowOverallGraph);
                                break;
                            case "language":
                                settings.Language = ReadLanguage(value, settings.Language);
                                break;
                        }
                    }
                }
            }
            catch
            {
                // A corrupt or unreadable file falls back to defaults.
            }

            if (!rowsSeen)
            {
                settings.Rows.Clear();
                SpeedRow row = new SpeedRow();
                if (legacySeen)
                {
                    row.AllAdapters = false;
                    row.AdapterIds.AddRange(legacyIds);
                }
                else
                {
                    row.AllAdapters = true;
                }
                settings.Rows.Add(row);
            }

            settings.Normalize();
            return settings;
        }

        private static void ApplyRowKey(SpeedRow row, string key, string value)
        {
            switch (key)
            {
                case "label":
                    row.Label = value;
                    break;
                case "all":
                    row.AllAdapters = ReadBool(value, row.AllAdapters);
                    break;
                case "graph":
                    row.ShowGraph = ReadBool(value, row.ShowGraph);
                    break;
                case "adapters":
                    row.AdapterIds.Clear();
                    ReadIds(value, row.AdapterIds);
                    break;
            }
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(_path))
            {
                _path = ResolveWritablePath();
            }
            SaveTo(_path);
        }

        internal void SaveTo(string path)
        {
            Normalize();

            StringBuilder text = new StringBuilder();
            text.AppendLine("# NetSpeedFloat settings");
            if (HasPosition)
            {
                text.AppendLine("left=" + Left.ToString(CultureInfo.InvariantCulture));
                text.AppendLine("top=" + Top.ToString(CultureInfo.InvariantCulture));
            }
            text.AppendLine("topmost=" + (TopMost ? "1" : "0"));
            text.AppendLine("locked=" + (Locked ? "1" : "0"));
            text.AppendLine("width=" + Width.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("height=" + Height.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("bgopacity=" + BackgroundOpacity.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("textopacity=" + TextOpacity.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("overallgraph=" + (ShowOverallGraph ? "1" : "0"));
            text.AppendLine("language=" + (Language == UiLanguage.English ? "en" : "zh"));

            for (int i = 0; i < Rows.Count; i++)
            {
                SpeedRow row = Rows[i];
                text.AppendLine("[row" + i.ToString(CultureInfo.InvariantCulture) + "]");
                text.AppendLine("label=" + (row.Label == null ? string.Empty : row.Label));
                text.AppendLine("all=" + (row.AllAdapters ? "1" : "0"));
                text.AppendLine("graph=" + (row.ShowGraph ? "1" : "0"));
                text.AppendLine("adapters=" + string.Join(",", row.AdapterIds.ToArray()));
            }

            string folder = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            _path = path;
        }

        private static void ReadIds(string value, List<string> target)
        {
            target.Clear();
            foreach (string part in value.Split(','))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                {
                    target.Add(trimmed);
                }
            }
        }

        private static int ReadInt(string value, int fallback)
        {
            int parsed;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static UiLanguage ReadLanguage(string value, UiLanguage fallback)
        {
            if (string.Equals(value, "zh", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "cn", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "chinese", StringComparison.OrdinalIgnoreCase) ||
                value == "中文")
            {
                return UiLanguage.Chinese;
            }
            if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "english", StringComparison.OrdinalIgnoreCase) ||
                value == "英文")
            {
                return UiLanguage.English;
            }
            return fallback;
        }

        private static bool ReadBool(string value, bool fallback)
        {
            if (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (value == "0" || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "no", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return fallback;
        }

        private static string ResolveWritablePath()
        {
            string portable = DefaultPath;
            if (CanWrite(portable))
            {
                return portable;
            }

            try
            {
                string folder = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "NetSpeedFloat");
                Directory.CreateDirectory(folder);
                string roaming = System.IO.Path.Combine(folder, "settings.ini");
                if (CanWrite(roaming))
                {
                    return roaming;
                }
            }
            catch
            {
            }

            return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NetSpeedFloat.ini");
        }

        private static bool CanWrite(string path)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}