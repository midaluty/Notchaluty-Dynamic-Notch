using System;
using System.Diagnostics;

namespace Notch.Services
{
    /// <summary>
    /// Disk activity: how busy the disks are (0-100), like Task Manager's "Active time", from the
    /// PhysicalDisk "% Idle Time" counter (active = 100 - idle). Only read while the Stats tab is
    /// open; call Sample() off the UI thread.
    /// </summary>
    public static class DiskStats
    {
        static PerformanceCounter idle;
        static bool unavailable;
        static readonly object gate = new object();

        /// <summary>Percent active since the previous call; NaN on the first call or if unavailable.</summary>
        public static double Sample()
        {
            lock (gate)
            {
                if (unavailable) return double.NaN;
                try
                {
                    if (idle == null)
                    {
                        idle = new PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total", true);
                        idle.NextValue(); // the first value is always 0: it needs two samples
                        return double.NaN;
                    }
                    double v = 100 - idle.NextValue();
                    return Math.Max(0, Math.Min(100, v));
                }
                catch (Exception) { unavailable = true; return double.NaN; }
            }
        }

        /// <summary>Starts afresh (the next reading covers the time from now).</summary>
        public static void Reset()
        {
            lock (gate)
            {
                if (idle != null) { idle.Dispose(); idle = null; }
            }
        }
    }
}
