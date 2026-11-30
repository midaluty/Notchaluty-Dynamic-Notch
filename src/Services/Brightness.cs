using System;
using System.Management;
using System.Threading;
using System.Threading.Tasks;

namespace Notch.Services
{
    /// <summary>
    /// Display brightness through Windows' WMI brightness classes (WmiMonitorBrightness /
    /// WmiMonitorBrightnessMethods). This covers built-in laptop screens; most external monitors
    /// don't expose brightness to Windows this way, and then the slider says "Unavailable".
    /// All WMI calls run off the UI thread.
    /// </summary>
    public static class Brightness
    {
        static int pending = -1;      // latest value the user asked for
        static ManagementEventWatcher watcher;

        /// <summary>
        /// The screen's brightness changed (keys, Windows' slider, Control Center): the new value, on
        /// the UI thread. Only screens that report brightness to Windows (built-in laptop panels).
        /// </summary>
        public static event Action<int> Changed;

        public static void Watch(System.Windows.Threading.Dispatcher ui)
        {
            Task.Run(() =>
            {
                try
                {
                    ManagementEventWatcher w = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                    w.EventArrived += (s, e) =>
                    {
                        int v;
                        try { v = Convert.ToInt32(e.NewEvent["Brightness"]); } catch (Exception) { return; }
                        ui.BeginInvoke(new Action(() => { if (Changed != null) Changed(v); }));
                    };
                    w.Start();
                    watcher = w;
                }
                catch (Exception) { } // no brightness events on this PC (e.g. desktop monitors)
            });
        }
        static int worker;            // 1 while a background set is running

        /// <summary>0-100, or -1 if the display doesn't support it.</summary>
        public static Task<int> GetAsync()
        {
            return Task.Run(() =>
            {
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    using (ManagementObjectCollection results = s.Get())
                        foreach (ManagementObject o in results)
                            using (o) return Convert.ToInt32(o["CurrentBrightness"]);
                }
                catch (ManagementException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Runtime.InteropServices.COMException) { }
                return -1;
            });
        }

        /// <summary>Sets brightness; rapid slider moves are coalesced so only the latest value is applied.</summary>
        public static void Set(int percent)
        {
            Interlocked.Exchange(ref pending, Math.Max(0, Math.Min(100, percent)));
            if (Interlocked.CompareExchange(ref worker, 1, 0) != 0) return;
            Task.Run(() =>
            {
                try
                {
                    int value;
                    while ((value = Interlocked.Exchange(ref pending, -1)) >= 0)
                    {
                        try
                        {
                            using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                            using (ManagementObjectCollection results = s.Get())
                                foreach (ManagementObject o in results)
                                    using (o) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)value });
                        }
                        catch (Exception) { }
                    }
                }
                finally { Interlocked.Exchange(ref worker, 0); }
            });
        }
    }
}
