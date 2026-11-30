using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Notch.Services
{
    /// <summary>
    /// Master volume and mute of the default playback device, via the Windows Core Audio API
    /// (IMMDeviceEnumerator / IAudioEndpointVolume) - the same setting as the taskbar volume slider.
    /// </summary>
    public static class Audio
    {
        static Guid context = Guid.Empty;

        /// <summary>The default output's volume control, or null if there's no audio output.</summary>
        static IAudioEndpointVolume Endpoint()
        {
            try
            {
                IMMDeviceEnumerator e = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                if (e.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out device) != 0 || device == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                if (device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0) return null;
                return (IAudioEndpointVolume)o;
            }
            catch (COMException) { return null; }
        }

        /// <summary>0-100, or -1 if there's no audio output.</summary>
        public static int GetVolume(out bool muted)
        {
            muted = false;
            IAudioEndpointVolume v = Endpoint();
            if (v == null) return -1;
            float level;
            if (v.GetMasterVolumeLevelScalar(out level) != 0) return -1;
            v.GetMute(out muted);
            return (int)Math.Round(level * 100);
        }

        public static void SetVolume(int percent)
        {
            IAudioEndpointVolume v = Endpoint();
            if (v == null) return;
            v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, percent)) / 100f, ref context);
            if (percent > 0) v.SetMute(false, ref context); // moving the slider up unmutes, like Windows does
        }

        public static void SetMute(bool mute)
        {
            IAudioEndpointVolume v = Endpoint();
            if (v != null) v.SetMute(mute, ref context);
        }

        // ---------------------------------------------------------------- change notifications

        /// <summary>
        /// The volume or mute of the default output changed (by anything: keys, the mixer, an app).
        /// Raised on the UI thread. Windows tells us (IAudioEndpointVolumeCallback), so nothing polls,
        /// except a check every 15 s that the default output is still the same device.
        /// </summary>
        public static event EventHandler VolumeChanged;

        static Dispatcher ui;
        static IAudioEndpointVolume watched;
        static VolumeCallback callback;
        static IntPtr callbackPtr;
        static string watchedId;

        public static void Watch(Dispatcher dispatcher)
        {
            ui = dispatcher;
            callback = new VolumeCallback();
            callbackPtr = Marshal.GetComInterfaceForObject(callback, typeof(IAudioEndpointVolumeCallback));
            Rewatch();
            DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(15) };
            t.Tick += delegate { Rewatch(); };
            t.Start();
        }

        /// <summary>Follows the default output: when it changes (e.g. headphones), listen to the new one.</summary>
        static void Rewatch()
        {
            try
            {
                IMMDeviceEnumerator e = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                if (e.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return;
                string id;
                if (device.GetId(out id) != 0 || id == watchedId) return;
                if (watched != null) { try { watched.UnregisterControlChangeNotify(callbackPtr); } catch (Exception) { } }
                watched = null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return;
                watched = (IAudioEndpointVolume)o;
                watchedId = id;
                watched.RegisterControlChangeNotify(callbackPtr);
            }
            catch (Exception) { }
        }

        static void RaiseVolumeChanged()
        {
            if (ui != null) ui.BeginInvoke(new Action(() => { if (VolumeChanged != null) VolumeChanged(null, EventArgs.Empty); }));
        }

        [ComVisible(true)]
        sealed class VolumeCallback : IAudioEndpointVolumeCallback
        {
            public int OnNotify(IntPtr data) { RaiseVolumeChanged(); return 0; }
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr notifyData);
        }

        // ---------------------------------------------------------------- output level meter

        static IAudioMeterInformation meter;
        static DateTime meterCheckedAt;

        /// <summary>
        /// The current output level of the default playback device, 0-1 (peak since the last call,
        /// like the green bar in Windows' sound settings). 0 if there's no output. Cheap to call often.
        /// </summary>
        public static float Peak()
        {
            // Re-resolve the device now and then, in case the default output changed (e.g. headphones).
            if (meter == null || DateTime.UtcNow - meterCheckedAt > TimeSpan.FromSeconds(5))
            {
                meterCheckedAt = DateTime.UtcNow;
                meter = Meter();
            }
            if (meter == null) return 0;
            float v;
            try { if (meter.GetPeakValue(out v) != 0) { meter = null; return 0; } }
            catch (COMException) { meter = null; return 0; }
            catch (InvalidCastException) { meter = null; return 0; }
            return Math.Max(0, Math.Min(1, v));
        }

        static IAudioMeterInformation Meter()
        {
            try
            {
                IMMDeviceEnumerator e = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                if (e.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out device) != 0 || device == null) return null;
                Guid iid = typeof(IAudioMeterInformation).GUID;
                object o;
                if (device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0) return null;
                return (IAudioMeterInformation)o;
            }
            catch (COMException) { return null; }
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }

        // ---- Core Audio COM interfaces (only the methods used, in vtable order) ----

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDB, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDB, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }
}
