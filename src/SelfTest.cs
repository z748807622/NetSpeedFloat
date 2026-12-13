using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;

namespace NetSpeedFloat
{
    internal static class SelfTest
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            Console.WriteLine("NetSpeedFloat self-test");
            Console.WriteLine("========================");

            Strings.SetLanguage(UiLanguage.Chinese);

            TestStrings();
            TestFormatting();
            TestSamplerDeltas();
            TestSamplerInterfaceChanges();
            TestSamplerPerAdapter();
            TestSettings();
            TestRowModel();
            TestRowAggregation();
            TestWidgetLayout();
            TestWaveGeometry();
            TestWaveContrast();
            TestScrimFollowsPanel();
            TestLightBackdropContrast();
            TestSurfaceSampling();
            TestWidgetGeometry();
            TestAdapterEnumeration();
            TestLiveSampling();

            Console.WriteLine("------------------------");
            Console.WriteLine("Passed: " + _passed.ToString(CultureInfo.InvariantCulture) +
                              "  Failed: " + _failed.ToString(CultureInfo.InvariantCulture));
            return _failed == 0 ? 0 : 1;
        }

        private static void TestStrings()
        {
            Strings.SetLanguage(UiLanguage.Chinese);
            Check(Strings.Language == UiLanguage.Chinese, "starts in Chinese");
            Equal("\u9000\u51fa", Strings.MenuExit, "Chinese menu text");
            Equal("\u5168\u90e8\u7f51\u5361", Strings.AllAdapters, "Chinese adapter label");

            Equal("language", Strings.MenuLanguage, "Chinese UI shows the English word");
            Equal("\u4e2d\u6587", Strings.LanguageChinese, "Chinese entry is stable");
            Equal("English", Strings.LanguageEnglish, "English entry is stable");

            Strings.SetLanguage(UiLanguage.English);
            Check(Strings.Language == UiLanguage.English, "switches to English");
            Equal("\u8bed\u8a00", Strings.MenuLanguage, "English UI shows the Chinese word");
            Equal("Exit", Strings.MenuExit, "English menu text");
            Equal("All adapters", Strings.AllAdapters, "English adapter label");
            Check(Strings.BalloonLockedText.Length > 0 && Strings.RowsTitle.Length > 0, "English strings are not empty");

            string formatted = Strings.Format(Strings.RowsHint, SpeedRows.MaxRows);
            Check(formatted.Contains(SpeedRows.MaxRows.ToString(CultureInfo.InvariantCulture)),
                "language format inserts values");

            UiLanguage system = Strings.SystemDefault();
            Check(system == UiLanguage.Chinese || system == UiLanguage.English, "system default is a supported language");

            Strings.SetLanguage(UiLanguage.Chinese);
            Equal("\u5168\u90e8\u7f51\u5361", Strings.AllAdapters, "language switches back");
        }

        private static void TestFormatting()
        {
            Equal("0 B/s", SpeedFormat.Format(0), "format zero");
            Equal("0 B/s", SpeedFormat.Format(-1), "format negative");
            Equal("0 B/s", SpeedFormat.Format(double.NaN), "format NaN");
            Equal("0 B/s", SpeedFormat.Format(double.PositiveInfinity), "format infinity");
            Equal("1023 B/s", SpeedFormat.Format(1023), "format bytes");
            Equal("1.0 KB/s", SpeedFormat.Format(1024), "format KB");
            Equal("1.5 KB/s", SpeedFormat.Format(1536), "format fractional KB");
            Equal("1.0 MB/s", SpeedFormat.Format(1024 * 1024), "format MB");
            Equal("1.5 GB/s", SpeedFormat.Format(1.5 * 1024 * 1024 * 1024), "format GB");
        }

        private static void TestSamplerDeltas()
        {
            SpeedSampler sampler = new SpeedSampler();
            List<InterfaceCounters> first = new List<InterfaceCounters>();
            first.Add(Counter("nic1", 1000, 500));

            SpeedSample baseline = sampler.SampleCore(first, 1.0);
            Check(baseline.DownBytesPerSec == 0 && baseline.UpBytesPerSec == 0, "baseline is zero");

            List<InterfaceCounters> second = new List<InterfaceCounters>();
            second.Add(Counter("nic1", 1000 + 2 * 1024 * 1024, 500 + 2048));

            SpeedSample delta = sampler.SampleCore(second, 1.0);
            Close(2 * 1024 * 1024, delta.DownBytesPerSec, "download delta");
            Close(2048, delta.UpBytesPerSec, "upload delta");

            SpeedSample scaled = sampler.SampleCore(
                new List<InterfaceCounters> { Counter("nic1", 1000 + 5 * 1024 * 1024, 500 + 5120) },
                2.0);
            Close(1.5 * 1024 * 1024, scaled.DownBytesPerSec, "rate uses elapsed seconds");

            SpeedSample zeroElapsed = sampler.SampleCore(
                new List<InterfaceCounters> { Counter("nic1", 999999999, 888888888) },
                0);
            Check(zeroElapsed.DownBytesPerSec == 0 && zeroElapsed.UpBytesPerSec == 0, "zero elapsed is safe");
            sampler.SampleCore(second, 1.0);
        }

        private static void TestSamplerInterfaceChanges()
        {
            SpeedSampler sampler = new SpeedSampler();
            sampler.SampleCore(new List<InterfaceCounters> { Counter("nic1", 1000, 500) }, 1.0);

            List<InterfaceCounters> second = new List<InterfaceCounters>();
            second.Add(Counter("nic1", 2000, 600));
            second.Add(Counter("nic2", 99999999, 99999999));
            SpeedSample added = sampler.SampleCore(second, 1.0);
            Close(1000, added.DownBytesPerSec, "new adapter has no lifetime spike");
            Close(100, added.UpBytesPerSec, "new adapter upload has no lifetime spike");

            SpeedSample reset = sampler.SampleCore(
                new List<InterfaceCounters> { Counter("nic1", 10, 5) },
                1.0);
            Check(reset.DownBytesPerSec == 0 && reset.UpBytesPerSec == 0, "counter reset is clamped");

            SpeedSample afterReset = sampler.SampleCore(
                new List<InterfaceCounters> { Counter("nic1", 110, 15) },
                1.0);
            Close(100, afterReset.DownBytesPerSec, "sampling recovers after reset");
            Close(10, afterReset.UpBytesPerSec, "upload recovers after reset");
        }

        private static void TestSamplerPerAdapter()
        {
            SpeedSampler sampler = new SpeedSampler();
            List<InterfaceCounters> first = new List<InterfaceCounters>();
            first.Add(Counter("nic1", 1000, 500));
            first.Add(Counter("nic2", 5000, 100));

            List<AdapterSample> baseline = sampler.SampleAdaptersCore(first, 1.0);
            Check(baseline.Count == 2, "per-adapter baseline returns every adapter");
            Check(FindSample(baseline, "nic1").DownBytesPerSec == 0 &&
                  FindSample(baseline, "nic2").UpBytesPerSec == 0, "per-adapter baseline is zero");

            List<InterfaceCounters> second = new List<InterfaceCounters>();
            second.Add(Counter("nic1", 1000 + 1024, 500 + 512));
            second.Add(Counter("nic2", 5000 + 2 * 1024 * 1024, 100));

            List<AdapterSample> rates = sampler.SampleAdaptersCore(second, 2.0);
            Close(512, FindSample(rates, "nic1").DownBytesPerSec, "per-adapter download delta");
            Close(256, FindSample(rates, "nic1").UpBytesPerSec, "per-adapter upload delta");
            Close(1024 * 1024, FindSample(rates, "nic2").DownBytesPerSec, "second adapter is measured on its own");
            Check(FindSample(rates, "nic2").UpBytesPerSec == 0, "idle direction stays zero");

            List<InterfaceCounters> third = new List<InterfaceCounters>();
            third.Add(Counter("nic1", 1000 + 1024 + 1024, 500 + 512));
            third.Add(Counter("nic2", 5000 + 2 * 1024 * 1024, 100));
            third.Add(Counter("nic3", 123456789, 987654321));
            List<AdapterSample> added = sampler.SampleAdaptersCore(third, 1.0);
            Check(FindSample(added, "nic3").DownBytesPerSec == 0, "new adapter starts at zero");
            Close(1024, FindSample(added, "nic1").DownBytesPerSec, "existing adapter keeps its delta");

            List<InterfaceCounters> fourth = new List<InterfaceCounters>();
            fourth.Add(Counter("nic1", 1000 + 1024 + 1024, 500 + 512));
            List<AdapterSample> pruned = sampler.SampleAdaptersCore(fourth, 1.0);
            Check(pruned.Count == 1 && pruned[0].Id == "nic1", "removed adapters are pruned");

            List<InterfaceCounters> reset = new List<InterfaceCounters>();
            reset.Add(Counter("nic1", 10, 5));
            Check(sampler.SampleAdaptersCore(reset, 1.0)[0].DownBytesPerSec == 0, "counter reset is clamped per adapter");
        }

        private static void TestSettings()
        {
            string folder = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "NetSpeedFloat.Test." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                string path = System.IO.Path.Combine(folder, "settings.ini");

                Settings saved = new Settings();
                saved.HasPosition = true;
                saved.Left = -1200;
                saved.Top = 40;
                saved.TopMost = false;
                saved.Locked = true;
                saved.ShowOverallGraph = false;
                saved.Language = UiLanguage.English;
                saved.Width = 305;
                saved.Height = 240;
                saved.BackgroundOpacity = 35;
                saved.TextOpacity = 62;

                SpeedRow first = new SpeedRow();
                first.Label = "\u5168\u90e8";
                first.AllAdapters = true;
                first.ShowGraph = true;

                SpeedRow second = new SpeedRow();
                second.Label = "\u6709\u7ebf = \u4e3b";
                second.AdapterIds.Add("id-one");
                second.AdapterIds.Add("id-two");

                saved.SetRows(new SpeedRow[] { first, second });
                saved.SaveTo(path);

                Settings loaded = Settings.LoadFrom(path);
                Check(loaded.HasPosition && loaded.Left == -1200 && loaded.Top == 40, "settings position round-trip");
                Check(!loaded.TopMost && loaded.Locked, "settings booleans round-trip");
                Check(loaded.Width == 305 && loaded.Height == 240, "widget size round-trip");
                Check(loaded.BackgroundOpacity == 35 && loaded.TextOpacity == 62, "opacity round-trip");
                Check(!loaded.ShowOverallGraph, "overall graph flag round-trip");
                Check(loaded.Rows.Count == 2, "row count round-trip");
                Check(loaded.Rows[0].Label == "\u5168\u90e8" && loaded.Rows[0].AllAdapters && loaded.Rows[0].ShowGraph,
                    "first row round-trip");
                Check(loaded.Rows[1].Label == "\u6709\u7ebf = \u4e3b", "label with an equals sign round-trip");
                Check(!loaded.Rows[1].AllAdapters &&
                      loaded.Rows[1].AdapterIds.Count == 2 &&
                      loaded.Rows[1].AdapterIds[0] == "id-one" &&
                      loaded.Rows[1].AdapterIds[1] == "id-two", "row adapter list round-trip");
                Check(loaded.Rows[0].Id != 0 && loaded.Rows[0].Id != loaded.Rows[1].Id, "row ids are assigned on load");
                Check(loaded.Language == UiLanguage.English, "language round-trip");

                File.WriteAllText(path, "topmost=1\nlocked=0\nadapters=id-one,id-two\n", new UTF8Encoding(false));
                Settings legacy = Settings.LoadFrom(path);
                Check(legacy.Rows.Count == 1 && !legacy.Rows[0].AllAdapters && legacy.Rows[0].AdapterIds.Count == 2,
                    "legacy adapter list becomes one row");
                Check(legacy.ShowOverallGraph, "legacy file keeps the overall graph");

                File.WriteAllText(path, "topmost=1\n", new UTF8Encoding(false));
                Settings plain = Settings.LoadFrom(path);
                Check(plain.Rows.Count == 1 && plain.Rows[0].AllAdapters, "legacy file without adapters tracks everything");

                File.WriteAllText(path, "adapters=\n", new UTF8Encoding(false));
                Settings none = Settings.LoadFrom(path);
                Check(!none.Rows[0].AllAdapters && none.Rows[0].AdapterIds.Count == 0,
                    "empty legacy adapter list means none");

                StringBuilder many = new StringBuilder();
                many.AppendLine("overallgraph=0");
                for (int i = 0; i < 12; i++)
                {
                    many.AppendLine("[row" + i.ToString(CultureInfo.InvariantCulture) + "]");
                    many.AppendLine("label=r" + i.ToString(CultureInfo.InvariantCulture));
                    many.AppendLine("all=0");
                    many.AppendLine("graph=0");
                    many.AppendLine("adapters=id" + i.ToString(CultureInfo.InvariantCulture));
                }
                many.AppendLine("[other]");
                many.AppendLine("label=ignored");
                File.WriteAllText(path, many.ToString(), new UTF8Encoding(false));

                Settings capped = Settings.LoadFrom(path);
                Check(capped.Rows.Count == SpeedRows.MaxRows, "extra row sections are ignored");
                Check(!capped.ShowOverallGraph, "global key before the sections still applies");
                Check(capped.Rows[0].Label == "r0" && capped.Rows[0].AdapterIds[0] == "id0", "row order follows the file");
                Check(capped.Rows[SpeedRows.MaxRows - 1].Label == "r7", "the last accepted row is kept");

                File.WriteAllText(
                    path,
                    "this is not an ini\nleft=abc\ntopmost=1\nwidth=1\nheight=99999\nbgopacity=250\ntextopacity=-20\n",
                    new UTF8Encoding(false));
                Settings corrupt = Settings.LoadFrom(path);
                Check(!corrupt.HasPosition, "corrupt position ignored");
                Check(corrupt.TopMost, "corrupt booleans fall back");
                Check(corrupt.Width == Settings.MinWidth && corrupt.Height == Settings.MaxHeight, "size is clamped");
                Check(corrupt.BackgroundOpacity == 100 && corrupt.TextOpacity == 0, "opacity is clamped");
                Check(corrupt.Rows.Count == 1 && corrupt.Rows[0].AllAdapters, "corrupt file falls back to one row");

                string missing = System.IO.Path.Combine(folder, "missing.ini");
                Settings absent = Settings.LoadFrom(missing);
                Check(absent.Rows.Count == 1 && absent.Rows[0].AllAdapters && absent.ShowOverallGraph,
                    "missing file uses defaults");
                Check(absent.Width == Settings.DefaultWidth && absent.Height == Settings.DefaultHeight,
                    "defaults use the new design size");

                Check(Settings.Clamp(-5, 0, 100) == 0 &&
                      Settings.Clamp(250, 0, 100) == 100 &&
                      Settings.Clamp(42, 0, 100) == 42, "clamp helper");

                File.WriteAllText(path, "language=fr\n", new UTF8Encoding(false));
                Check(Settings.LoadFrom(path).Language == new Settings().Language,
                    "unknown language falls back to the system default");
                File.WriteAllText(path, "language=zh\ntopmost=1\n", new UTF8Encoding(false));
                Check(Settings.LoadFrom(path).Language == UiLanguage.Chinese, "language=zh is parsed");
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch
                {
                }
            }
        }

        private static void TestRowModel()
        {
            SpeedRow fresh = new SpeedRow();
            Check(!fresh.AllAdapters && fresh.AdapterIds.Count == 0 && !fresh.ShowGraph && fresh.Label.Length == 0,
                "row defaults");

            Equal("a b", SpeedRows.CleanLabel("  a\r\n\tb  "), "label cleans control characters");
            Check(SpeedRows.CleanLabel(new string('x', 40)).Length == SpeedRows.MaxLabelLength, "label is capped");

            List<SpeedRow> rows = new List<SpeedRow>();
            for (int i = 0; i < 12; i++)
            {
                rows.Add(new SpeedRow());
            }
            rows.Add(null);
            SpeedRows.Normalize(rows);
            Check(rows.Count == SpeedRows.MaxRows, "row list is capped");
            Check(UniqueIds(rows), "row ids are unique and non-zero");

            SpeedRow duplicate = new SpeedRow();
            duplicate.AdapterIds.Add(" a ");
            duplicate.AdapterIds.Add("a");
            duplicate.AdapterIds.Add(string.Empty);
            duplicate.AdapterIds.Add("b");
            List<SpeedRow> single = new List<SpeedRow>();
            single.Add(duplicate);
            SpeedRows.Normalize(single);
            Check(single[0].AdapterIds.Count == 2 &&
                  single[0].AdapterIds[0] == "a" &&
                  single[0].AdapterIds[1] == "b", "adapter ids are trimmed and de-duplicated");

            List<SpeedRow> empty = new List<SpeedRow>();
            SpeedRows.Normalize(empty);
            Check(empty.Count == 1 && empty[0].AllAdapters, "an empty row list becomes one all-adapters row");

            SpeedRow source = new SpeedRow();
            source.Label = "x";
            source.AdapterIds.Add("a");
            SpeedRow copy = source.Clone();
            copy.Label = "y";
            copy.AdapterIds.Add("b");
            Check(source.Label == "x" && source.AdapterIds.Count == 1, "clone is deep");

            List<AdapterInfo> adapters = SyntheticAdapters();
            Check(!SpeedRows.ShowLabels(new List<SpeedRow> { new SpeedRow() }), "single unnamed row hides the caption");
            SpeedRow named = new SpeedRow();
            named.Label = "\u603b";
            Check(SpeedRows.ShowLabels(new List<SpeedRow> { named }), "a named row shows the caption");
            Check(SpeedRows.ShowLabels(new List<SpeedRow> { new SpeedRow(), new SpeedRow() }), "two rows show captions");

            Check(SpeedRows.ResolveLabel(named, adapters) == "\u603b", "alias wins");
            SpeedRow allRow = new SpeedRow();
            allRow.AllAdapters = true;
            Check(SpeedRows.ResolveLabel(allRow, adapters) == "\u5168\u90e8\u7f51\u5361", "all-adapters label");
            Check(SpeedRows.ResolveLabel(new SpeedRow(), adapters) == "\u672a\u9009\u62e9\u7f51\u5361", "empty label");

            SpeedRow oneNic = new SpeedRow();
            oneNic.AdapterIds.Add("a");
            Equal("WLAN", SpeedRows.ResolveLabel(oneNic, adapters), "single adapter label");

            SpeedRow manyNics = new SpeedRow();
            manyNics.AdapterIds.Add("a");
            manyNics.AdapterIds.Add("b");
            Equal("WLAN\u3001Ethernet", SpeedRows.ResolveLabel(manyNics, adapters), "multiple adapter label");
            Equal("2 \u5f20\u7f51\u5361", SpeedRows.Describe(manyNics, adapters), "describe counts adapters");
            Equal("\u5168\u90e8\u7f51\u5361", SpeedRows.Describe(allRow, adapters), "describe all adapters");
            Equal("\u672a\u9009\u62e9", SpeedRows.Describe(new SpeedRow(), adapters), "describe no adapters");

            Strings.SetLanguage(UiLanguage.English);
            Equal("All adapters", SpeedRows.ResolveLabel(allRow, adapters), "English all-adapters label");
            Equal("No adapters", SpeedRows.ResolveLabel(new SpeedRow(), adapters), "English empty label");
            Equal("2 adapters", SpeedRows.Describe(manyNics, adapters), "English adapter count");
            Equal("WLAN, Ethernet", SpeedRows.ResolveLabel(manyNics, adapters), "English adapter list");
            Strings.SetLanguage(UiLanguage.Chinese);
        }

        private static void TestRowAggregation()
        {
            List<AdapterSample> samples = new List<AdapterSample>();
            samples.Add(new AdapterSample("a", "WLAN", 1000, 100));
            samples.Add(new AdapterSample("b", "Ethernet", 2000, 200));
            samples.Add(new AdapterSample("c", "vEthernet", 4000, 400));

            SpeedRow row = new SpeedRow();
            row.AdapterIds.Add("b");
            SpeedSample one = SpeedRows.Aggregate(row, samples);
            Check(one.DownBytesPerSec == 2000 && one.UpBytesPerSec == 200, "row sums only its own adapters");

            SpeedRow allRow = new SpeedRow();
            allRow.AllAdapters = true;
            Check(SpeedRows.Aggregate(allRow, samples).DownBytesPerSec == 7000, "all-adapters row sums everything");

            Check(SpeedRows.Aggregate(new SpeedRow(), samples).DownBytesPerSec == 0, "empty row is zero");

            SpeedRow missing = new SpeedRow();
            missing.AdapterIds.Add("gone");
            Check(SpeedRows.Aggregate(missing, samples).DownBytesPerSec == 0, "missing adapter contributes nothing");

            SpeedRow first = new SpeedRow();
            first.AdapterIds.Add("a");
            first.AdapterIds.Add("b");
            SpeedRow second = new SpeedRow();
            second.AdapterIds.Add("b");
            second.AdapterIds.Add("c");
            List<SpeedRow> rows = new List<SpeedRow>();
            rows.Add(first);
            rows.Add(second);

            SpeedSample overall = SpeedRows.AggregateOverall(rows, samples);
            Check(overall.DownBytesPerSec == 7000, "overall counts a shared adapter once");
            Check(overall.UpBytesPerSec == 700, "overall upload is de-duplicated");

            rows.Add(allRow);
            Check(SpeedRows.AggregateOverall(rows, samples).DownBytesPerSec == 7000, "overall with an all-adapters row is everything");

            Check(!SpeedRows.NothingSelected(rows), "configured rows count as selected");
            Check(SpeedRows.NothingSelected(new List<SpeedRow> { new SpeedRow() }), "empty rows mean nothing selected");
        }

        private static void TestWidgetLayout()
        {
            Check(Near(WidgetLayout.LogicalHeight(true, false, 1), 88f), "default design height");
            Check(Near(WidgetLayout.LogicalHeight(false, false, 1), 58f), "header off design height");
            Check(Near(WidgetLayout.LogicalHeight(true, true, 1), 104f), "row label design height");
            Check(Near(WidgetLayout.LogicalHeight(true, true, 2), 158f), "two rows design height");
            Check(Near(WidgetLayout.LogicalHeight(true, true, 3), 212f), "three rows design height");
            Check(Near(WidgetLayout.LogicalHeight(false, true, 2), 128f), "two rows with the header off");
            Check(Near(WidgetLayout.LogicalHeight(true, false, 8), 354f), "eight rows without labels");

            float eightHeight = WidgetLayout.LogicalHeight(true, true, SpeedRows.MaxRows);
            Check(Near(eightHeight, 482f), "eight labelled rows design height");
            Check(eightHeight <= Settings.MaxHeight, "eight labelled rows fit the maximum window height");
            Console.WriteLine("  8 labelled rows need " + eightHeight.ToString(CultureInfo.InvariantCulture) + " design px");

            WidgetLayoutPlan plan = WidgetLayout.Compute(244f, 88f, true, false, new bool[] { false });
            Check(plan.HasHeader, "header is planned");
            Check(plan.Rows.Length == 1, "one row is planned");
            Check(Inside(plan.Header, 244f, 88f), "header fits");
            Check(Near(plan.Header.Height, 26f), "header is one compact band");
            Check(Inside(plan.Rows[0].Text, 244f, 88f), "row text fits");
            Check(Near(plan.Rows[0].Text.Top, 42f), "row starts under the header band");
            Check(Near(plan.Rows[0].Text.Bottom, 76f), "the last row ends at the bottom padding");
            Check(plan.Rows[0].Graph.Top <= plan.Rows[0].Text.Top + 0.01f &&
                  plan.Rows[0].Graph.Bottom >= plan.Rows[0].Text.Bottom - 0.01f,
                "the wave area covers the numbers");

            WidgetLayoutPlan noHeader = WidgetLayout.Compute(244f, 58f, false, false, new bool[] { false });
            Check(!noHeader.HasHeader, "header can be switched off");
            Check(Math.Abs(noHeader.Rows[0].Text.Top - 12f) < 0.6f, "rows start at the top padding without a header");

            WidgetLayoutPlan labelled = WidgetLayout.Compute(244f, 104f, true, true, new bool[] { false });
            Check(labelled.Rows[0].HasLabel && labelled.Rows[0].Label.Bottom <= labelled.Rows[0].Text.Top + 0.01f,
                "label sits above the numbers");
            Check(Inside(labelled.Rows[0].Label, 244f, 104f), "label fits");
            Check(labelled.Rows[0].Graph.Top <= labelled.Rows[0].Label.Top + 0.01f,
                "the wave area covers the label");

            bool[] graphs = new bool[] { true, false, true };
            WidgetLayoutPlan mixed = WidgetLayout.Compute(260f, 212f, true, true, graphs);
            Check(mixed.Rows.Length == 3, "three rows are planned");
            Check(mixed.Rows[0].HasGraph && !mixed.Rows[1].HasGraph && mixed.Rows[2].HasGraph,
                "row graphs follow their flags");
            Check(Below(mixed.Rows[0], mixed.Rows[1]) && Below(mixed.Rows[1], mixed.Rows[2]), "rows do not overlap");
            Check(Near(mixed.Rows[0].Graph.Top, 42f) && Near(mixed.Rows[0].Graph.Bottom, 92f),
                "a graph row is one alias-plus-numbers block");
            Check(Inside(mixed.Rows[2].Graph, 260f, 212f), "the last graph fits");
            Check(Near(mixed.Rows[2].Text.Bottom, 200f), "the last row ends at the bottom padding");

            WidgetLayoutPlan withoutGraphs = WidgetLayout.Compute(260f, 212f, true, true, new bool[] { false, false, false });
            Check(Near(withoutGraphs.Rows[0].Text.Top, mixed.Rows[0].Text.Top) &&
                  Near(withoutGraphs.Rows[1].Text.Top, mixed.Rows[1].Text.Top) &&
                  Near(withoutGraphs.Rows[2].Text.Top, mixed.Rows[2].Text.Top),
                "graph switches do not move the rows");

            float squeezedHeight = WidgetLayout.LogicalHeight(true, true, graphs.Length) * 0.6f;
            WidgetLayoutPlan squeezed = WidgetLayout.Compute(170f, squeezedHeight, true, true, graphs);
            Check(Inside(squeezed.Rows[0].Label, 170f, squeezedHeight) &&
                  Inside(squeezed.Rows[2].Graph, 170f, squeezedHeight), "60% height still fits");

            WidgetLayoutPlan empty = WidgetLayout.Compute(244f, 88f, false, false, new bool[0]);
            Check(empty.Rows.Length == 0 && !empty.HasHeader, "no rows is safe");
        }

        private static void TestWaveGeometry()
        {
            RectangleF plot = new RectangleF(10f, 5f, 100f, 20f);
            List<double> zeros = new List<double>();
            for (int i = 0; i < 60; i++)
            {
                zeros.Add(0);
            }

            PointF[] flat = WaveGeometry.SamplePoints(plot, zeros, 1024);
            Check(flat.Length == 60, "the wave samples every history point");
            Check(Near(flat[0].X, plot.Left) && Near(flat[flat.Length - 1].X, plot.Right),
                "the wave spans the full width");
            Check(Near(flat[30].Y, plot.Bottom - 1f), "zero traffic sits on the baseline");

            List<double> spike = new List<double>(zeros);
            spike[30] = 1024;
            PointF[] peaked = WaveGeometry.SamplePoints(plot, spike, 1024);
            Check(Near(peaked[30].Y, plot.Top + 1f), "the peak reaches the top inset");
            Check(Near(peaked[0].Y, plot.Bottom - 1f), "the rest of the line stays on the baseline");

            List<double> odd = new List<double>(zeros);
            odd[5] = double.NaN;
            odd[6] = double.PositiveInfinity;
            odd[7] = -50;
            PointF[] cleaned = WaveGeometry.SamplePoints(plot, odd, 1024);
            Check(Near(cleaned[5].Y, plot.Bottom - 1f) && Near(cleaned[6].Y, plot.Bottom - 1f) &&
                  Near(cleaned[7].Y, plot.Bottom - 1f), "non-finite and negative values count as zero");

            List<double> alternating = new List<double>();
            for (int i = 0; i < 60; i++)
            {
                alternating.Add(i % 2 == 0 ? 0 : 1024);
            }

            using (GraphicsPath curve = WaveGeometry.BuildCurve(plot, alternating, 1024))
            {
                RectangleF bounds = curve.GetBounds();
                Check(bounds.Top >= plot.Top - 0.6f && bounds.Bottom <= plot.Bottom + 0.6f &&
                      bounds.Left >= plot.Left - 0.6f && bounds.Right <= plot.Right + 0.6f,
                    "the smoothed curve stays inside the plot");
            }

            using (GraphicsPath area = WaveGeometry.BuildArea(plot, alternating, 1024))
            {
                RectangleF bounds = area.GetBounds();
                Check(Math.Abs(bounds.Width - plot.Width) < 0.6f &&
                      Math.Abs(bounds.Bottom - plot.Bottom) < 0.6f &&
                      bounds.Top <= plot.Top + 1.6f,
                    "the filled area fills the plot");
            }
        }

        private static void TestWaveContrast()
        {
            Color panel = WidgetPalette.Background;
            Color fill = WidgetPalette.Blend(WidgetPalette.Up, panel, WidgetPalette.WaveFillTopAlpha);
            fill = WidgetPalette.Blend(WidgetPalette.Down, fill, WidgetPalette.WaveFillTopAlpha);

            double digitsOnFill = WidgetPalette.ContrastRatio(WidgetPalette.Text, fill);
            Check(digitsOnFill >= 4.5, "digits stay readable over the wave fill");

            Color scrimmed = WidgetPalette.Blend(panel, fill, WidgetPalette.TextScrimAlpha);
            Check(WidgetPalette.ContrastRatio(WidgetPalette.Text, scrimmed) >= 7.0,
                "the soft plate keeps the digits crisp");

            Color greenStroke = WidgetPalette.Blend(WidgetPalette.Down, fill, WidgetPalette.WaveStrokeAlpha);
            Color greenScrimmed = WidgetPalette.Blend(panel, greenStroke, WidgetPalette.TextScrimAlpha);
            Check(WidgetPalette.ContrastRatio(WidgetPalette.Text, greenScrimmed) >= 4.5,
                "a green wave line behind the digits still leaves contrast");

            Color orangeStroke = WidgetPalette.Blend(WidgetPalette.Up, fill, WidgetPalette.WaveStrokeAlpha);
            Color orangeScrimmed = WidgetPalette.Blend(panel, orangeStroke, WidgetPalette.TextScrimAlpha);
            Check(WidgetPalette.ContrastRatio(WidgetPalette.Text, orangeScrimmed) >= 4.5,
                "an orange wave line behind the digits still leaves contrast");

            Color labelScrim = WidgetPalette.Blend(panel, fill, WidgetPalette.LabelScrimAlpha);
            Color alias = WidgetPalette.Blend(WidgetPalette.Text, labelScrim, WidgetPalette.LabelAlpha);
            Check(WidgetPalette.ContrastRatio(alias, labelScrim) >= 4.5, "the alias stays readable over the wave");

            Console.WriteLine(
                "  contrast: digits " + digitsOnFill.ToString("F2", CultureInfo.InvariantCulture) +
                ", scrimmed " + WidgetPalette.ContrastRatio(WidgetPalette.Text, scrimmed).ToString("F2", CultureInfo.InvariantCulture) +
                ", alias " + WidgetPalette.ContrastRatio(alias, labelScrim).ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The plate behind the numbers has to follow the panel opacity. It used to be driven by
        /// the text opacity alone, so a completely transparent panel still painted a dark band.
        /// </summary>
        private static void TestScrimFollowsPanel()
        {
            int full = WidgetPalette.ScrimAlpha(255, 255, WidgetPalette.TextScrimAlpha);
            Check(full == WidgetPalette.TextScrimAlpha, "a fully opaque panel keeps the designed plate");

            Check(WidgetPalette.ScrimAlpha(0, 255, WidgetPalette.TextScrimAlpha) == 0,
                "a transparent panel leaves no plate behind the numbers");
            Check(WidgetPalette.ScrimAlpha(255, 0, WidgetPalette.TextScrimAlpha) == 0,
                "faint text also fades its own plate");
            Check(WidgetPalette.ScrimAlpha(0, 255, WidgetPalette.LabelScrimAlpha) == 0,
                "the alias plate disappears with the panel too");

            int half = WidgetPalette.ScrimAlpha(128, 255, WidgetPalette.TextScrimAlpha);
            Check(half > 0 && half < full && Math.Abs(half * 2 - full) <= 1,
                "the plate scales linearly with the panel opacity");

            int quarter = WidgetPalette.ScrimAlpha(64, 255, WidgetPalette.TextScrimAlpha);
            Check(quarter < half, "a fainter panel means a fainter plate");
        }

        /// <summary>With a light backdrop the numbers switch to the dark set; prove it stays readable.</summary>
        private static void TestLightBackdropContrast()
        {
            Check(WidgetPalette.IsSurfaceLight(WidgetPalette.RelativeLuminance(Color.White)),
                "white counts as a light backdrop");
            Check(!WidgetPalette.IsSurfaceLight(WidgetPalette.RelativeLuminance(Color.Black)),
                "black counts as a dark backdrop");
            Check(!WidgetPalette.IsSurfaceLight(
                WidgetPalette.RelativeLuminance(WidgetPalette.Blend(WidgetPalette.Background, Color.White, 128))),
                "a half-dark panel counts as a dark backdrop");

            double onWhite = WidgetPalette.ContrastRatio(WidgetPalette.TextOnLight, Color.White);
            Check(onWhite >= 7.0, "dark digits stay readable on a white wallpaper");

            double whiteOnWhite = WidgetPalette.ContrastRatio(WidgetPalette.Text, Color.White);
            Check(whiteOnWhite < 1.5 && onWhite > 4.0 * whiteOnWhite,
                "the old white text was the reason the digits vanished on white");

            double muted = WidgetPalette.ContrastRatio(WidgetPalette.TextOnLightMuted, Color.White);
            Check(muted >= 7.0, "the alias stays readable on white");

            double error = WidgetPalette.ContrastRatio(WidgetPalette.ErrorOnLight, Color.White);
            Check(error >= 4.5, "the error line stays readable on white");

            Color plate = WidgetPalette.Lighten(WidgetPalette.TextScrimOnLight, 128);
            double digitsOnPlate = WidgetPalette.ContrastRatio(WidgetPalette.TextOnLight, plate);
            Check(digitsOnPlate >= 7.0, "the light plate keeps the dark digits crisp");

            // A busy backdrop (the visual test paints magenta/yellow stripes) still has to work.
            Color magenta = Color.FromArgb(255, 0, 200);
            Color stripes = WidgetPalette.Blend(WidgetPalette.Down, magenta, WidgetPalette.WaveFillTopAlpha);
            double onStripes = WidgetPalette.ContrastRatio(WidgetPalette.TextOnLight, stripes);
            Check(onStripes >= 3.0, "dark digits stay visible without the plate over the coloured stripes");

            Color plateOnStripes = WidgetPalette.Blend(plate, stripes, WidgetPalette.TextScrimAlpha);
            double digitsOnPlateStripes = WidgetPalette.ContrastRatio(WidgetPalette.TextOnLight, plateOnStripes);
            Check(digitsOnPlateStripes >= 4.5, "the light plate keeps the digits readable over the stripes");

            Color dimGreen = WidgetPalette.Darken(WidgetPalette.Down, 0.55);
            double arrow = WidgetPalette.ContrastRatio(dimGreen, Color.White);
            Check(arrow >= 4.5, "the darkened download accent is visible on white");

            Color dimOrange = WidgetPalette.Darken(WidgetPalette.Up, 0.62);
            double upArrow = WidgetPalette.ContrastRatio(dimOrange, Color.White);
            Check(upArrow >= 3.0, "the darkened upload accent is visible on white");

            Console.WriteLine(
                "  light backdrop: digits " + onWhite.ToString("F2", CultureInfo.InvariantCulture) +
                ", plate " + digitsOnPlate.ToString("F2", CultureInfo.InvariantCulture) +
                ", stripes " + onStripes.ToString("F2", CultureInfo.InvariantCulture) +
                "/" + digitsOnPlateStripes.ToString("F2", CultureInfo.InvariantCulture) +
                ", arrows " + arrow.ToString("F2", CultureInfo.InvariantCulture) +
                "/" + upArrow.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>"Whole white wall" or "black wallpaper" or "nothing measurable" on a plain white background."</summary>
        private static void TestSurfaceSampling()
        {
            using (Bitmap white = new Bitmap(48, 32))
            using (Graphics g = Graphics.FromImage(white))
            {
                g.Clear(Color.White);
                Check(WidgetPalette.SampleLuminance(white) > 0.95, "a white backdrop measures as white");
                Check(WidgetPalette.IsSurfaceLight(WidgetPalette.SampleLuminance(white)),
                    "a white backdrop switches to the dark text set");
            }

            using (Bitmap black = new Bitmap(48, 32))
            using (Graphics g = Graphics.FromImage(black))
            {
                g.Clear(Color.Black);
                Check(WidgetPalette.SampleLuminance(black) < 0.05, "a black backdrop measures as black");
                Check(!WidgetPalette.IsSurfaceLight(WidgetPalette.SampleLuminance(black)),
                    "a black backdrop keeps the white text set");
            }

            using (Bitmap clear = new Bitmap(48, 32))
            using (Graphics g = Graphics.FromImage(clear))
            {
                g.Clear(Color.Transparent);
                Check(Math.Abs(WidgetPalette.SampleLuminance(clear) - 0.5) < 0.001,
                    "nothing measurable keeps last frame's choice");
            }

            Check(Math.Abs(WidgetPalette.SampleLuminance(null) - 0.5) < 0.001, "a missing sample is safe");
        }

        private static void TestWidgetGeometry()
        {
            System.Drawing.Size design = WidgetGeometry.SizeForPercent(
                100, 1f, 244, 98, 98f, Settings.MinWidth, Settings.MaxWidth, Settings.MinHeight, Settings.MaxHeight);
            Check(design.Width == 244 && design.Height == 98, "100% keeps the design size");

            System.Drawing.Size large = WidgetGeometry.SizeForPercent(
                150, 1f, 244, 98, 98f, Settings.MinWidth, Settings.MaxWidth, Settings.MinHeight, Settings.MaxHeight);
            Check(large.Width == 366 && large.Height == 147, "150% scales both edges");

            System.Drawing.Size small = WidgetGeometry.SizeForPercent(
                50, 1f, 244, 98, 98f, Settings.MinWidth, Settings.MaxWidth, Settings.MinHeight, Settings.MaxHeight);
            Check(small.Height == Settings.MinHeight, "50% stops at the minimum height");
            Check(small.Width >= Settings.MinWidth, "50% stays above the minimum width");

            // Same widget on a 150% display.
            System.Drawing.Size hidpi = WidgetGeometry.SizeForPercent(
                100, 1.5f, 366, 147, 98f, 255, 1440, 84, 720);
            Check(hidpi.Width == 366 && hidpi.Height == 147, "100% keeps the DPI-scaled size");

            // A custom aspect ratio is preserved.
            System.Drawing.Size wide = WidgetGeometry.SizeForPercent(
                100, 1f, 400, 100, 98f, Settings.MinWidth, Settings.MaxWidth, Settings.MinHeight, Settings.MaxHeight);
            Check(wide.Height == 98 && wide.Width == 392, "custom aspect ratio is preserved");

            // A taller configuration uses its own reference height.
            System.Drawing.Size tall = WidgetGeometry.SizeForPercent(
                100, 1f, 260, 245, 245f, Settings.MinWidth, Settings.MaxWidth, Settings.MinHeight, Settings.MaxHeight);
            Check(tall.Height == 245 && tall.Width == 260, "the reference height follows the row configuration");

            Check(WidgetGeometry.PercentForHeight(98, 1f, 98f, 60, 250) == 100, "height to percent");
            Check(WidgetGeometry.PercentForHeight(147, 1.5f, 98f, 60, 250) == 100, "height to percent at 150% DPI");
            Check(WidgetGeometry.PercentForHeight(10, 1f, 98f, 60, 250) == 60, "percent is clamped low");
            Check(WidgetGeometry.PercentForHeight(4000, 1f, 98f, 60, 250) == 250, "percent is clamped high");
            Check(WidgetGeometry.PercentForHeight(98, 0f, 98f, 60, 250) == 100, "zero dpi scale is safe");
            Check(WidgetGeometry.PercentForHeight(147, 1f, 245f, 60, 250) == 60, "percent is relative to the configured height");
        }

        private static void TestAdapterEnumeration()
        {
            List<AdapterInfo> adapters = SpeedSampler.GetAdapters();
            bool onlySelectable = true;
            foreach (AdapterInfo adapter in adapters)
            {
                if (adapter.Type == NetworkInterfaceType.Loopback ||
                    adapter.Type == NetworkInterfaceType.Tunnel ||
                    string.IsNullOrEmpty(adapter.DisplayName))
                {
                    onlySelectable = false;
                }
            }
            Check(onlySelectable, "adapter list excludes loopback/tunnel");
            Console.WriteLine("  selectable adapters: " + adapters.Count.ToString(CultureInfo.InvariantCulture));

            SpeedSampler filtered = new SpeedSampler();
            filtered.SetSelection(new string[0]);
            SpeedSample sample = filtered.Sample();
            Check(sample.DownBytesPerSec == 0 && sample.UpBytesPerSec == 0, "empty adapter selection samples zero");
        }

        private static void TestLiveSampling()
        {
            SpeedSampler sampler = new SpeedSampler();
            sampler.Sample();
            Thread.Sleep(1200);
            SpeedSample sample = sampler.Sample();
            bool finite = !double.IsNaN(sample.DownBytesPerSec) && !double.IsInfinity(sample.DownBytesPerSec) &&
                          !double.IsNaN(sample.UpBytesPerSec) && !double.IsInfinity(sample.UpBytesPerSec);
            Check(finite && sample.DownBytesPerSec >= 0 && sample.UpBytesPerSec >= 0, "live sampling is finite and non-negative");
            Console.WriteLine("  live: down=" + SpeedFormat.Format(sample.DownBytesPerSec) +
                              " up=" + SpeedFormat.Format(sample.UpBytesPerSec));

            SpeedSampler perAdapter = new SpeedSampler();
            List<AdapterSample> first = perAdapter.SampleAdapters();
            Thread.Sleep(1200);
            List<AdapterSample> second = perAdapter.SampleAdapters();
            bool allFinite = true;
            for (int i = 0; i < second.Count; i++)
            {
                AdapterSample item = second[i];
                if (double.IsNaN(item.DownBytesPerSec) || double.IsInfinity(item.DownBytesPerSec) ||
                    double.IsNaN(item.UpBytesPerSec) || double.IsInfinity(item.UpBytesPerSec) ||
                    item.DownBytesPerSec < 0 || item.UpBytesPerSec < 0)
                {
                    allFinite = false;
                }
            }
            Check(first.Count == second.Count && allFinite, "per-adapter live sampling is finite and non-negative");
            Console.WriteLine("  live adapters: " + second.Count.ToString(CultureInfo.InvariantCulture));
        }

        private static List<AdapterInfo> SyntheticAdapters()
        {
            List<AdapterInfo> list = new List<AdapterInfo>();

            AdapterInfo wireless = new AdapterInfo();
            wireless.Id = "a";
            wireless.Name = "WLAN";
            wireless.Description = "Wireless";
            wireless.IsUp = true;
            wireless.Type = NetworkInterfaceType.Wireless80211;
            list.Add(wireless);

            AdapterInfo wired = new AdapterInfo();
            wired.Id = "b";
            wired.Name = "Ethernet";
            wired.Description = "Wired";
            wired.IsUp = true;
            wired.Type = NetworkInterfaceType.Ethernet;
            list.Add(wired);

            return list;
        }

        private static AdapterSample FindSample(IList<AdapterSample> samples, string id)
        {
            for (int i = 0; i < samples.Count; i++)
            {
                if (string.Equals(samples[i].Id, id, StringComparison.Ordinal))
                {
                    return samples[i];
                }
            }
            return new AdapterSample(id, string.Empty, double.NaN, double.NaN);
        }

        private static bool UniqueIds(IList<SpeedRow> rows)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Id == 0 || !seen.Add(rows[i].Id))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool Near(float actual, float expected)
        {
            return Math.Abs(actual - expected) < 0.01f;
        }

        private static bool Inside(System.Drawing.RectangleF rect, float width, float height)
        {
            return rect.Left >= -0.5f &&
                   rect.Top >= -0.5f &&
                   rect.Right <= width + 0.5f &&
                   rect.Bottom <= height + 0.5f &&
                   rect.Width >= 0f &&
                   rect.Height >= 0f;
        }

        private static bool Below(RowSlice upper, RowSlice lower)
        {
            return SliceBottom(upper) <= SliceTop(lower) + 0.01f;
        }

        private static float SliceTop(RowSlice slice)
        {
            return slice.Graph.Top;
        }

        private static float SliceBottom(RowSlice slice)
        {
            return slice.Graph.Bottom;
        }

        private static InterfaceCounters Counter(string id, long received, long sent)
        {
            InterfaceCounters counters = new InterfaceCounters();
            counters.Id = id;
            counters.Name = id;
            counters.BytesReceived = received;
            counters.BytesSent = sent;
            return counters;
        }

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("PASS  " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("FAIL  " + name);
            }
        }

        private static void Equal(string expected, string actual, string name)
        {
            bool ok = string.Equals(expected, actual, StringComparison.Ordinal);
            Check(ok, name + (ok ? "" : " (expected '" + expected + "', got '" + actual + "')"));
        }

        private static void Close(double expected, double actual, string name)
        {
            double tolerance = Math.Abs(expected) * 0.000001 + 0.001;
            bool ok = Math.Abs(expected - actual) <= tolerance;
            Check(ok, name + (ok ? "" : " (expected " + expected.ToString(CultureInfo.InvariantCulture) +
                                        ", got " + actual.ToString(CultureInfo.InvariantCulture) + ")"));
        }
    }
}
