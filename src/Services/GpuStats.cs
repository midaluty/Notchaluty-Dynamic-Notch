using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Notch.Services
{
    /// <summary>One graphics adapter: name, usage (0-100) and temperature (°C), NaN when unknown.</summary>
    public sealed class GpuInfo
    {
        public string Name;
        public double Usage = double.NaN;
        public double TempC = double.NaN;
        internal uint LuidLow;
        internal int LuidHigh;
        internal string Key { get { return "0x" + LuidHigh.ToString("X8") + "_0x" + LuidLow.ToString("X8"); } }
    }

    /// <summary>
    /// GPU usage and temperature from what Windows itself provides (the same sources as Task Manager):
    ///   usage: the "GPU Engine" performance counters; per adapter, the busiest engine (summed over
    ///          processes), like Task Manager's GPU figure.
    ///   temperature: the graphics kernel's adapter performance data (D3DKMT), on drivers that
    ///          report it (usually dedicated GPUs; integrated ones often don't).
    /// Only sampled while the Stats tab is open; call Sample() off the UI thread.
    /// </summary>
    public static class GpuStats
    {
        static List<GpuInfo> adapters;
        static PerformanceCounterCategory category;
        static bool noCounters;
        static Dictionary<string, CounterSample> prev = new Dictionary<string, CounterSample>();
        static readonly object gate = new object();

        /// <summary>Takes a sample: the adapters that have engines (render GPUs), with usage and temperature.</summary>
        public static List<GpuInfo> Sample()
        {
            lock (gate)
            {
                if (adapters == null) adapters = Enumerate();
                Dictionary<string, double> busiest = ReadUsage(); // adapter key -> busiest engine %
                List<GpuInfo> result = new List<GpuInfo>();
                foreach (GpuInfo a in adapters)
                {
                    double u;
                    bool hasEngines = busiest.TryGetValue(a.Key, out u);
                    if (!noCounters && !hasEngines) continue; // display-only adapters (e.g. virtual displays)
                    if (a.Name.IndexOf("Basic Render", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    a.Usage = hasEngines ? Math.Min(100, Math.Max(0, u)) : double.NaN;
                    a.TempC = ReadTemperature(a);
                    result.Add(a);
                }
                return result;
            }
        }

        /// <summary>Forgets the previous counter sample (the next usage reading starts afresh).</summary>
        public static void Reset()
        {
            lock (gate) { prev = new Dictionary<string, CounterSample>(); }
        }

        // ---------------------------------------------------------------- usage

        static Dictionary<string, double> ReadUsage()
        {
            Dictionary<string, double> busiest = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); // Windows writes the LUID hex in either case
            if (noCounters) return busiest;
            try
            {
                if (category == null)
                {
                    if (!PerformanceCounterCategory.Exists("GPU Engine")) { noCounters = true; return busiest; }
                    category = new PerformanceCounterCategory("GPU Engine");
                }
                InstanceDataCollection util = category.ReadCategory()["Utilization Percentage"];
                if (util == null) return busiest;
                Dictionary<string, double> engines = new Dictionary<string, double>(); // "luid#eng" -> sum over processes
                Dictionary<string, CounterSample> next = new Dictionary<string, CounterSample>();
                foreach (DictionaryEntry e in util)
                {
                    string name = (string)e.Key;
                    InstanceData d = (InstanceData)e.Value;
                    next[name] = d.Sample;
                    int l = name.IndexOf("luid_", StringComparison.Ordinal), g = name.IndexOf("_eng_", StringComparison.Ordinal);
                    if (l < 0 || g < 0 || l + 26 > name.Length) continue;
                    string luid = name.Substring(l + 5, 21);
                    int ge = name.IndexOf('_', g + 5);
                    string eng = ge > 0 ? name.Substring(g + 5, ge - g - 5) : name.Substring(g + 5);
                    string key = luid + "#" + eng;
                    CounterSample before;
                    double v = prev.TryGetValue(name, out before) ? CounterSample.Calculate(before, d.Sample) : 0;
                    if (double.IsNaN(v) || v < 0) v = 0;
                    double sum;
                    engines.TryGetValue(key, out sum);
                    engines[key] = sum + v;
                    if (!busiest.ContainsKey(luid)) busiest[luid] = 0;
                }
                bool first = prev.Count == 0;
                prev = next;
                foreach (KeyValuePair<string, double> kv in engines)
                {
                    string luid = kv.Key.Substring(0, kv.Key.IndexOf('#'));
                    if (kv.Value > busiest[luid]) busiest[luid] = kv.Value;
                }
                if (first) { List<string> keys = new List<string>(busiest.Keys); foreach (string k in keys) busiest[k] = double.NaN; }
            }
            catch (Exception) { noCounters = true; }
            return busiest;
        }

        // ---------------------------------------------------------------- adapters and temperature (D3DKMT)

        const int KMTQAITYPE_ADAPTERREGISTRYINFO = 8, KMTQAITYPE_ADAPTERPERFDATA = 62;

        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] struct ADAPTERINFO { public uint hAdapter; public LUID Luid; public uint NumOfSources; public int PrecisePresent; }
        [StructLayout(LayoutKind.Sequential)] struct ENUMADAPTERS2 { public uint NumAdapters; public IntPtr pAdapters; }
        [StructLayout(LayoutKind.Sequential)] struct OPENADAPTERFROMLUID { public LUID Luid; public uint hAdapter; }
        [StructLayout(LayoutKind.Sequential)] struct CLOSEADAPTER { public uint hAdapter; }
        [StructLayout(LayoutKind.Sequential)] struct QUERYADAPTERINFO { public uint hAdapter; public int Type; public IntPtr pData; public uint DataSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct ADAPTERPERFDATA
        {
            public uint PhysicalAdapterIndex;
            public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PCIEBandwidth;
            public uint FanRPM, Power, Temperature; // Temperature in tenths of a degree Celsius
            public byte PowerStateOverride;
        }

        [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref ENUMADAPTERS2 e);
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref OPENADAPTERFROMLUID o);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref CLOSEADAPTER c);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref QUERYADAPTERINFO q);

        static List<GpuInfo> Enumerate()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            try
            {
                ENUMADAPTERS2 e = new ENUMADAPTERS2();
                if (D3DKMTEnumAdapters2(ref e) != 0 || e.NumAdapters == 0) return list;
                int size = Marshal.SizeOf(typeof(ADAPTERINFO));
                e.pAdapters = Marshal.AllocHGlobal(size * (int)e.NumAdapters);
                try
                {
                    if (D3DKMTEnumAdapters2(ref e) != 0) return list;
                    for (int i = 0; i < e.NumAdapters; i++)
                    {
                        ADAPTERINFO a = (ADAPTERINFO)Marshal.PtrToStructure(new IntPtr(e.pAdapters.ToInt64() + i * size), typeof(ADAPTERINFO));
                        list.Add(new GpuInfo { Name = Tidy(AdapterName(a.hAdapter)) ?? "GPU " + (i + 1), LuidLow = a.Luid.Low, LuidHigh = a.Luid.High });
                        CLOSEADAPTER c = new CLOSEADAPTER { hAdapter = a.hAdapter };
                        D3DKMTCloseAdapter(ref c);
                    }
                }
                finally { Marshal.FreeHGlobal(e.pAdapters); }
            }
            catch (Exception) { } // gdi32 without these exports (very old Windows): no names or temperatures
            return list;
        }

        static string AdapterName(uint hAdapter)
        {
            const int Size = 4 * 260 * 2; // four WCHAR[MAX_PATH]: AdapterString, BiosString, DacType, ChipType
            IntPtr buf = Marshal.AllocHGlobal(Size);
            try
            {
                QUERYADAPTERINFO q = new QUERYADAPTERINFO { hAdapter = hAdapter, Type = KMTQAITYPE_ADAPTERREGISTRYINFO, pData = buf, DataSize = Size };
                if (D3DKMTQueryAdapterInfo(ref q) != 0) return null;
                string s = Marshal.PtrToStringUni(buf);
                return string.IsNullOrEmpty(s) ? null : s.Trim();
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static double ReadTemperature(GpuInfo a)
        {
            OPENADAPTERFROMLUID o = new OPENADAPTERFROMLUID { Luid = new LUID { Low = a.LuidLow, High = a.LuidHigh } };
            try
            {
                if (D3DKMTOpenAdapterFromLuid(ref o) != 0) return double.NaN;
            }
            catch (Exception) { return double.NaN; }
            int size = Marshal.SizeOf(typeof(ADAPTERPERFDATA));
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new ADAPTERPERFDATA(), buf, false);
                QUERYADAPTERINFO q = new QUERYADAPTERINFO { hAdapter = o.hAdapter, Type = KMTQAITYPE_ADAPTERPERFDATA, pData = buf, DataSize = (uint)size };
                if (D3DKMTQueryAdapterInfo(ref q) != 0) return double.NaN;
                ADAPTERPERFDATA p = (ADAPTERPERFDATA)Marshal.PtrToStructure(buf, typeof(ADAPTERPERFDATA));
                double c = p.Temperature / 10.0;
                return c > 0 && c < 150 ? c : double.NaN; // 0 = not reported
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
                CLOSEADAPTER cl = new CLOSEADAPTER { hAdapter = o.hAdapter };
                D3DKMTCloseAdapter(ref cl);
            }
        }

        /// <summary>"NVIDIA GeForce RTX 2050" -> "RTX 2050", "Intel(R) UHD Graphics" -> "Intel UHD Graphics".</summary>
        static string Tidy(string name)
        {
            if (name == null) return null;
            string s = name.Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "").Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", "");
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }
    }
}
