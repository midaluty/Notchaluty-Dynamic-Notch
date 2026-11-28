using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Notch.Core;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Notch.Services
{
    /// <summary>
    /// Wi-Fi, Bluetooth and the other radios through the documented Windows.Devices.Radios API
    /// (the same switches as Quick Settings). Changes made elsewhere arrive through StateChanged.
    ///
    /// Airplane mode: Windows has no public API for its own airplane-mode switch. What apps can
    /// do is switch every radio Windows lets them control (Wi-Fi, Bluetooth, mobile broadband...),
    /// which is what airplane mode does. AirplaneOn is only true when every one of those radios
    /// actually reports Off, never just because we asked.
    /// </summary>
    public static class Radios
    {
        public static Radio WiFi, Bluetooth;
        /// <summary>Every radio Windows exposes to this app.</summary>
        public static readonly List<Radio> All = new List<Radio>();
        /// <summary>Null when radios are accessible, otherwise why not.</summary>
        public static string Problem;
        public static event EventHandler Changed;

        static Dispatcher ui;
        static Task loading;
        static readonly HashSet<Radio> restoreOnExit = new HashSet<Radio>(); // radios that were on before "airplane mode"
        public static bool Switching;

        public static Task EnsureLoaded(Dispatcher dispatcher)
        {
            ui = dispatcher;
            if (loading == null) loading = Load();
            return loading;
        }

        static async Task Load()
        {
            try
            {
                RadioAccessStatus access = await WinRt.AsTask(Radio.RequestAccessAsync());
                if (access != RadioAccessStatus.Allowed)
                {
                    Problem = access == RadioAccessStatus.DeniedBySystem
                        ? "Blocked by Windows policy"
                        : "Not allowed: turn on Settings > Privacy & security > Radios";
                    return;
                }
                IReadOnlyList<Radio> all = await WinRt.AsTask(Radio.GetRadiosAsync());
                foreach (Radio r in all)
                {
                    All.Add(r);
                    if (r.Kind == RadioKind.WiFi && WiFi == null) WiFi = r;
                    else if (r.Kind == RadioKind.Bluetooth && Bluetooth == null) Bluetooth = r;
                    r.StateChanged += delegate { Raise(); };
                }
            }
            catch (Exception) { Problem = "Radios unavailable"; }
            Raise();
        }

        static void Raise()
        {
            if (ui != null) ui.BeginInvoke(new Action(() => { if (Changed != null) Changed(null, EventArgs.Empty); }));
        }

        public static async Task Toggle(Radio r)
        {
            if (r == null) return;
            RadioState target = r.State == RadioState.On ? RadioState.Off : RadioState.On;
            try { await WinRt.AsTask(r.SetStateAsync(target)); } catch (Exception) { }
            Raise();
        }

        /// <summary>Radios that can be switched (not disabled in Device Manager or by hardware).</summary>
        static IEnumerable<Radio> Switchable { get { return All.Where(r => r.State != RadioState.Disabled); } }

        /// <summary>True only when every switchable radio really reports Off.</summary>
        public static bool AirplaneOn { get { return Switchable.Any() && Switchable.All(r => r.State == RadioState.Off); } }

        /// <summary>Names of the radios still on (e.g. after a switch that Windows refused for one of them).</summary>
        public static List<string> StillOn { get { return Switchable.Where(r => r.State == RadioState.On).Select(Name).ToList(); } }

        public static string Name(Radio r)
        {
            switch (r.Kind)
            {
                case RadioKind.WiFi: return "Wi-Fi";
                case RadioKind.Bluetooth: return "Bluetooth";
                case RadioKind.MobileBroadband: return "Cellular";
                case RadioKind.FM: return "FM";
                default: return r.Name;
            }
        }

        /// <summary>
        /// "Airplane mode" on: switch every radio off, remembering which were on. Off: switch those
        /// back on (all of them if we don't know). Returns the radios that couldn't be switched.
        /// </summary>
        public static async Task<List<string>> SetAirplane(bool on)
        {
            List<string> failed = new List<string>();
            Switching = true;
            Raise();
            try
            {
                List<Radio> targets;
                if (on)
                {
                    targets = Switchable.Where(r => r.State == RadioState.On).ToList();
                    restoreOnExit.Clear();
                    foreach (Radio r in targets) restoreOnExit.Add(r);
                }
                else
                {
                    targets = Switchable.Where(r => restoreOnExit.Count == 0 || restoreOnExit.Contains(r)).ToList();
                }
                foreach (Radio r in targets)
                {
                    RadioAccessStatus result = RadioAccessStatus.Unspecified;
                    try { result = await WinRt.AsTask(r.SetStateAsync(on ? RadioState.Off : RadioState.On)); } catch (Exception) { }
                    if (result != RadioAccessStatus.Allowed) failed.Add(Name(r));
                }
                if (!on) restoreOnExit.Clear();
            }
            finally { Switching = false; }
            Raise();
            return failed;
        }

        /// <summary>The connected Wi-Fi network's name, or null (Windows may hide it without location permission).</summary>
        public static string WiFiNetworkName()
        {
            try
            {
                ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile();
                if (p != null && p.IsWlanConnectionProfile) return p.ProfileName;
            }
            catch (Exception) { }
            return null;
        }
    }
}
