using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;

namespace NetSpeedFloat
{
    /// <summary>A single down/up speed reading in bytes per second.</summary>
    public sealed class SpeedSample
    {
        public SpeedSample(double downBytesPerSec, double upBytesPerSec)
        {
            DownBytesPerSec = downBytesPerSec;
            UpBytesPerSec = upBytesPerSec;
        }

        public double DownBytesPerSec { get; private set; }
        public double UpBytesPerSec { get; private set; }
    }

    /// <summary>An adapter offered in the tray multi-select menu.</summary>
    public sealed class AdapterInfo
    {
        public string Id;
        public string Name;
        public string Description;
        public bool IsUp;
        public NetworkInterfaceType Type;

        public string DisplayName
        {
            get
            {
                string name = string.IsNullOrEmpty(Name) ? Description : Name;
                if (string.IsNullOrEmpty(name))
                {
                    name = "(unnamed adapter)";
                }
                if (!IsUp)
                {
                    name += "（未连接）";
                }
                return name;
            }
        }
    }

    /// <summary>One adapter's own rate. Rows aggregate these into their own numbers.</summary>
    public sealed class AdapterSample
    {
        public AdapterSample(string id, string name, double downBytesPerSec, double upBytesPerSec)
        {
            Id = id;
            Name = name;
            DownBytesPerSec = downBytesPerSec;
            UpBytesPerSec = upBytesPerSec;
        }

        public string Id { get; private set; }
        public string Name { get; private set; }
        public double DownBytesPerSec { get; private set; }
        public double UpBytesPerSec { get; private set; }
    }

    /// <summary>Interface counters used by the sampler. Internal so the self-test can call SampleCore.</summary>
    internal struct InterfaceCounters
    {
        public string Id;
        public string Name;
        public long BytesReceived;
        public long BytesSent;
    }

    /// <summary>
    /// Samples total traffic of selected interfaces and turns counter deltas into
    /// bytes/second. Per-interface baselines avoid counting the lifetime total of a
    /// newly appeared adapter as a traffic spike.
    /// </summary>
    public sealed class SpeedSampler
    {
        private sealed class LastCounters
        {
            public long BytesReceived;
            public long BytesSent;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, LastCounters> _last = new Dictionary<string, LastCounters>(StringComparer.Ordinal);
        private readonly Stopwatch _clock = new Stopwatch();
        private HashSet<string> _selection;
        private bool _hasBaseline;

        public SpeedSampler()
        {
            _clock.Start();
        }

        /// <summary>
        /// null means "every eligible adapter, including ones that appear later".
        /// A non-null set (even empty) limits sampling to those interface ids.
        /// </summary>
        public void SetSelection(IEnumerable<string> interfaceIds)
        {
            lock (_sync)
            {
                HashSet<string> selection = null;
                if (interfaceIds != null)
                {
                    selection = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string id in interfaceIds)
                    {
                        if (!string.IsNullOrEmpty(id))
                        {
                            selection.Add(id);
                        }
                    }
                }

                _selection = selection;
                ResetLocked();
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                ResetLocked();
            }
        }

        public SpeedSample Sample()
        {
            lock (_sync)
            {
                List<InterfaceCounters> counters = ReadCounters(_selection);
                double elapsed = _clock.Elapsed.TotalSeconds;
                _clock.Restart();
                return SampleCore(counters, elapsed);
            }
        }

        /// <summary>
        /// Rates of every eligible adapter, keyed by interface id. The widget asks for this
        /// once per tick and lets each row add up the adapters it covers.
        /// </summary>
        public List<AdapterSample> SampleAdapters()
        {
            lock (_sync)
            {
                List<InterfaceCounters> counters = ReadCounters(null);
                double elapsed = _clock.Elapsed.TotalSeconds;
                _clock.Restart();
                return SampleAdaptersCore(counters, elapsed);
            }
        }

        internal SpeedSample SampleCore(IList<InterfaceCounters> counters, double elapsedSeconds)
        {
            List<AdapterSample> rates = SampleAdaptersCore(counters, elapsedSeconds);
            return Sum(rates, _selection);
        }

        /// <summary>Per-adapter deltas. The first reading only establishes baselines.</summary>
        internal List<AdapterSample> SampleAdaptersCore(IList<InterfaceCounters> counters, double elapsedSeconds)
        {
            List<AdapterSample> result = new List<AdapterSample>();
            if (counters == null)
            {
                counters = new List<InterfaceCounters>();
            }

            if (!_hasBaseline)
            {
                Store(counters);
                _hasBaseline = true;
                return ZeroSamples(counters, result);
            }

            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds <= 0)
            {
                Store(counters);
                return ZeroSamples(counters, result);
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (InterfaceCounters current in counters)
            {
                if (string.IsNullOrEmpty(current.Id))
                {
                    continue;
                }

                seen.Add(current.Id);
                long downBytes = 0;
                long upBytes = 0;

                LastCounters previous;
                if (_last.TryGetValue(current.Id, out previous))
                {
                    if (current.BytesReceived > previous.BytesReceived)
                    {
                        downBytes = current.BytesReceived - previous.BytesReceived;
                    }
                    if (current.BytesSent > previous.BytesSent)
                    {
                        upBytes = current.BytesSent - previous.BytesSent;
                    }
                }

                result.Add(new AdapterSample(
                    current.Id,
                    current.Name,
                    downBytes / elapsedSeconds,
                    upBytes / elapsedSeconds));
            }

            Store(counters);
            Prune(seen);

            return result;
        }

        private static List<AdapterSample> ZeroSamples(IList<InterfaceCounters> counters, List<AdapterSample> result)
        {
            foreach (InterfaceCounters current in counters)
            {
                if (string.IsNullOrEmpty(current.Id))
                {
                    continue;
                }
                result.Add(new AdapterSample(current.Id, current.Name, 0, 0));
            }
            return result;
        }

        private static SpeedSample Sum(IList<AdapterSample> rates, HashSet<string> selection)
        {
            double down = 0;
            double up = 0;
            if (rates != null)
            {
                foreach (AdapterSample rate in rates)
                {
                    if (rate == null)
                    {
                        continue;
                    }
                    if (selection != null && !selection.Contains(rate.Id))
                    {
                        continue;
                    }
                    down += rate.DownBytesPerSec;
                    up += rate.UpBytesPerSec;
                }
            }
            return new SpeedSample(down, up);
        }

        /// <summary>All adapters worth showing in the selector (loopback/tunnel excluded).</summary>
        public static List<AdapterInfo> GetAdapters()
        {
            List<AdapterInfo> result = new List<AdapterInfo>();
            NetworkInterface[] interfaces;

            try
            {
                interfaces = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch
            {
                return result;
            }

            foreach (NetworkInterface nic in interfaces)
            {
                try
                {
                    if (!IsSelectable(nic))
                    {
                        continue;
                    }

                    AdapterInfo info = new AdapterInfo();
                    info.Id = nic.Id;
                    info.Name = nic.Name;
                    info.Description = nic.Description;
                    info.IsUp = nic.OperationalStatus == OperationalStatus.Up;
                    info.Type = nic.NetworkInterfaceType;
                    result.Add(info);
                }
                catch
                {
                }
            }

            result.Sort(CompareAdapters);
            return result;
        }

        private static int CompareAdapters(AdapterInfo a, AdapterInfo b)
        {
            if (a.IsUp != b.IsUp)
            {
                return a.IsUp ? -1 : 1;
            }
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
        }

        internal static bool IsSelectable(NetworkInterface nic)
        {
            return nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                   nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel;
        }

        private void ResetLocked()
        {
            _last.Clear();
            _hasBaseline = false;
            _clock.Restart();
        }

        private void Store(IList<InterfaceCounters> counters)
        {
            foreach (InterfaceCounters current in counters)
            {
                if (string.IsNullOrEmpty(current.Id))
                {
                    continue;
                }

                LastCounters value = new LastCounters();
                value.BytesReceived = current.BytesReceived;
                value.BytesSent = current.BytesSent;
                _last[current.Id] = value;
            }
        }

        private void Prune(HashSet<string> seen)
        {
            List<string> gone = null;
            foreach (string key in _last.Keys)
            {
                if (!seen.Contains(key))
                {
                    if (gone == null)
                    {
                        gone = new List<string>();
                    }
                    gone.Add(key);
                }
            }

            if (gone != null)
            {
                foreach (string key in gone)
                {
                    _last.Remove(key);
                }
            }
        }

        private static List<InterfaceCounters> ReadCounters(HashSet<string> selection)
        {
            List<InterfaceCounters> result = new List<InterfaceCounters>();
            NetworkInterface[] interfaces;

            try
            {
                interfaces = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch
            {
                return result;
            }

            foreach (NetworkInterface nic in interfaces)
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    if (!IsSelectable(nic))
                    {
                        continue;
                    }
                    if (selection != null && !selection.Contains(nic.Id))
                    {
                        continue;
                    }

                    IPInterfaceStatistics stats = nic.GetIPStatistics();
                    InterfaceCounters item = new InterfaceCounters();
                    item.Id = nic.Id;
                    item.Name = nic.Name;
                    item.BytesReceived = stats.BytesReceived;
                    item.BytesSent = stats.BytesSent;
                    result.Add(item);
                }
                catch
                {
                    // A single flaky adapter must not stop the whole sample.
                }
            }

            return result;
        }
    }
}
