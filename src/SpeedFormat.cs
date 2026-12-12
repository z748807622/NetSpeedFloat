using System;
using System.Globalization;

namespace NetSpeedFloat
{
    /// <summary>Human readable byte-per-second formatting.</summary>
    public static class SpeedFormat
    {
        private static readonly string[] Units = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };

        public static string Format(double bytesPerSecond)
        {
            if (double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond) || bytesPerSecond <= 0)
            {
                return "0 B/s";
            }

            double value = bytesPerSecond;
            int unitIndex = 0;
            while (value >= 1024.0 && unitIndex < Units.Length - 1)
            {
                value /= 1024.0;
                unitIndex++;
            }

            if (unitIndex == 0)
            {
                return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture) + " B/s";
            }

            return value.ToString("0.0", CultureInfo.InvariantCulture) + " " + Units[unitIndex];
        }
    }
}
