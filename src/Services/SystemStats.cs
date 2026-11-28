using System;
using System.Runtime.InteropServices;
using Notch.Core;

namespace Notch.Services
{
    /// <summary>
    /// CPU, RAM and battery from standard Windows APIs. Cheap system calls; the notch only samples
    /// while it is hovered or open, so the idle notch costs nothing.
    /// </summary>
    public static class SystemStats
    {
        /// <summary>0-100, NaN until two CPU samples exist.</summary>
        public static double Cpu = double.NaN;
        public static double Ram = double.NaN;
        public static long RamUsedBytes, RamTotalBytes;
        /// <summary>0-100, or -1 if unknown.</summary>
        public static int Battery = -1;
        public static bool HasBattery, Charging, PluggedIn;

        static long prevIdle, prevKernel, prevUser;
        static DateTime lastSample;

        /// <summary>
        /// Samples unless that happened under 0.8 s ago (the hover row and the Stats tab share the
        /// readings, so the CPU figure always covers a sensible interval).
        /// </summary>
        public static void SampleIfStale()
        {
            if ((DateTime.UtcNow - lastSample).TotalMilliseconds >= 800) Sample();
        }

        public static void Sample()
        {
            lastSample = DateTime.UtcNow;
            // CPU: share of non-idle time since the last sample (kernel time includes idle time).
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                if (prevKernel != 0)
                {
                    long total = (kernel - prevKernel) + (user - prevUser);
                    if (total > 0) Cpu = Clamp(100.0 * (total - (idle - prevIdle)) / total);
                }
                prevIdle = idle; prevKernel = kernel; prevUser = user;
            }

            // RAM: physical memory in use (matches Task Manager's Memory figure).
            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            if (Native.GlobalMemoryStatusEx(ref m) && m.ullTotalPhys > 0)
            {
                RamTotalBytes = (long)m.ullTotalPhys;
                RamUsedBytes = (long)(m.ullTotalPhys - m.ullAvailPhys);
                Ram = Clamp(100.0 * RamUsedBytes / RamTotalBytes);
            }

            // Battery: GetSystemPowerStatus. BatteryFlag 128 = no system battery; 255 = unknown.
            Native.SYSTEM_POWER_STATUS p;
            if (Native.GetSystemPowerStatus(out p))
            {
                HasBattery = p.BatteryFlag != 128 && p.BatteryFlag != 255;
                Battery = HasBattery && p.BatteryLifePercent <= 100 ? p.BatteryLifePercent : -1;
                PluggedIn = p.ACLineStatus == 1;
                Charging = HasBattery && (p.BatteryFlag & 8) != 0;
            }
            else
            {
                HasBattery = false;
                Battery = -1;
            }
        }

        static double Clamp(double v) { return v < 0 ? 0 : v > 100 ? 100 : v; }
    }
}
