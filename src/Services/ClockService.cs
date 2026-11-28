using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Media;
using System.Windows.Threading;
using Notch.Core;
using Notch.UI;

namespace Notch.Services
{
    public enum TimerState { Idle, Running, Paused, Done }

    /// <summary>One alarm: a time of day and whether it's on.</summary>
    public sealed class AlarmEntry
    {
        public int Minutes;      // after midnight
        public bool On;
        public DateTime Next;    // when it rings next (only while On)
        public string Text { get { return (Minutes / 60).ToString("00") + ":" + (Minutes % 60).ToString("00"); } }
    }

    /// <summary>
    /// The countdown timer, the alarms and the stopwatch. They keep going while the panel is closed.
    ///
    /// Cheap when idle: there is one timer, and it is off unless a countdown is running or the
    /// an alarm is on. Even then it doesn't tick: it is set to wake at the next event (at most a
    /// minute ahead, so sleep or clock changes are caught). The Clock tab redraws its ring with
    /// its own short timer, only while it's on screen and counting down.
    ///
    /// The stopwatch needs no timer at all (it's a running System.Diagnostics.Stopwatch).
    ///
    /// Saved in notch.ini [Clock]: the last timer length, the alarms and Chime.
    /// </summary>
    public static class ClockService
    {
        public static event EventHandler Changed;
        /// <summary>A countdown or the alarm went off (argument: true for the alarm).</summary>
        public static event Action<bool> Finished;

        static NotchWindow window;
        static DispatcherTimer wake;

        public static TimerState State = TimerState.Idle;
        public static TimeSpan Duration = TimeSpan.FromMinutes(5);
        static DateTime endsAt;
        static TimeSpan pausedLeft;

        public static readonly List<AlarmEntry> Alarms = new List<AlarmEntry>();
        public static bool Chime = true;

        /// <summary>The Clock tab's view: 0 timer, 1 alarm, 2 stopwatch (kept while the tab is rebuilt).</summary>
        public static int View;

        /// <summary>True while the Clock tab is on screen (then it shows the pulse itself).</summary>
        public static bool TabVisible;

        public static void Start(NotchWindow w, Dispatcher dispatcher)
        {
            window = w;
            wake = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
            wake.Tick += delegate { Check(); };
            int secs = Settings.GetInt("Clock", "Timer", 300);
            Duration = TimeSpan.FromSeconds(Math.Max(1, Math.Min(MaxSeconds, secs)));
            Chime = Settings.GetBool("Clock", "Chime", true);
            // Alarms=07:00|1;08:30|0
            foreach (string part in Settings.Get("Clock", "Alarms", "").Split(';'))
            {
                string[] kv = part.Split('|');
                int m;
                if (kv.Length == 0 || !TryParseTime(kv[0], out m)) continue;
                AlarmEntry a = new AlarmEntry { Minutes = m, On = kv.Length > 1 && kv[1].Trim() == "1" };
                if (a.On) a.Next = NextAt(m);
                Alarms.Add(a);
            }
            Arm();
        }

        public const int MaxSeconds = 24 * 3600 - 1;

        // ---------------------------------------------------------------- timer

        /// <summary>Time left: the full length when idle, 0 when done.</summary>
        public static TimeSpan Remaining
        {
            get
            {
                if (State == TimerState.Running) { TimeSpan t = endsAt - DateTime.Now; return t < TimeSpan.Zero ? TimeSpan.Zero : t; }
                if (State == TimerState.Paused) return pausedLeft;
                if (State == TimerState.Done) return TimeSpan.Zero;
                return Duration;
            }
        }

        /// <summary>How much of the ring is left, 1 (full) to 0 (empty).</summary>
        public static double Fraction
        {
            get { return Duration.TotalMilliseconds <= 0 ? 0 : Math.Max(0, Math.Min(1, Remaining.TotalMilliseconds / Duration.TotalMilliseconds)); }
        }

        public static DateTime EndsAt { get { return endsAt; } }

        /// <summary>Sets a new length (and resets the timer to it).</summary>
        public static void SetDuration(TimeSpan d)
        {
            Duration = TimeSpan.FromSeconds(Math.Max(1, Math.Min(MaxSeconds, Math.Round(d.TotalSeconds))));
            State = TimerState.Idle;
            Settings.Set("Clock", "Timer", ((int)Duration.TotalSeconds).ToString(CultureInfo.InvariantCulture));
            Arm();
            Raise();
        }

        /// <summary>The merged play/pause button.</summary>
        public static void PlayPause()
        {
            if (State == TimerState.Running)
            {
                pausedLeft = Remaining;
                State = TimerState.Paused;
            }
            else
            {
                TimeSpan left = State == TimerState.Paused ? pausedLeft : Duration;
                endsAt = DateTime.Now + left;
                State = TimerState.Running;
            }
            Arm();
            Raise();
        }

        public static void Reset()
        {
            State = TimerState.Idle;
            Arm();
            Raise();
        }

        // ---------------------------------------------------------------- alarms

        static DateTime NextAt(int minutes)
        {
            DateTime t = DateTime.Today.AddMinutes(minutes);
            return t > DateTime.Now ? t : t.AddDays(1);
        }

        /// <summary>Adds an alarm at 00:00, switched off until its time is set.</summary>
        public static AlarmEntry AddAlarm()
        {
            AlarmEntry a = new AlarmEntry { Minutes = 0, On = false };
            Alarms.Add(a);
            SaveAlarms();
            Raise();
            return a;
        }

        public static void SetAlarm(AlarmEntry a, int minutes, bool on)
        {
            a.Minutes = ((minutes % 1440) + 1440) % 1440;
            a.On = on;
            if (on) a.Next = NextAt(a.Minutes);
            SaveAlarms();
            Arm();
            Raise();
        }

        public static void RemoveAlarm(AlarmEntry a)
        {
            Alarms.Remove(a);
            SaveAlarms();
            Arm();
            Raise();
        }

        static void SaveAlarms()
        {
            List<string> parts = new List<string>();
            foreach (AlarmEntry a in Alarms) parts.Add(a.Text + "|" + (a.On ? "1" : "0"));
            Settings.Set("Clock", "Alarms", string.Join(";", parts));
        }

        // ---------------------------------------------------------------- stopwatch

        static readonly Stopwatch watch = new Stopwatch();
        /// <summary>Lap times (each lap's own length), oldest first.</summary>
        public static readonly List<TimeSpan> Laps = new List<TimeSpan>();
        static TimeSpan lapStart;

        public static TimeSpan Elapsed { get { return watch.Elapsed; } }
        public static bool WatchRunning { get { return watch.IsRunning; } }

        public static void StartStopWatch()
        {
            if (watch.IsRunning) watch.Stop(); else watch.Start();
            Raise();
        }

        public static void Lap()
        {
            if (!watch.IsRunning) return;
            TimeSpan now = watch.Elapsed;
            Laps.Add(now - lapStart);
            lapStart = now;
            Raise();
        }

        public static void ResetStopwatch()
        {
            watch.Reset();
            Laps.Clear();
            lapStart = TimeSpan.Zero;
            Raise();
        }

        /// <summary>mm:ss (minutes keep counting past 59), or mm:ss.cc with hundredths.</summary>
        public static string FormatWatch(TimeSpan t, bool hundredths)
        {
            long cs = (long)(t.TotalMilliseconds / 10);
            long m = cs / 6000, sec = cs / 100 % 60, c = cs % 100;
            string r = m.ToString("00") + ":" + sec.ToString("00");
            return hundredths ? r + "." + c.ToString("00") : r;
        }

        public static void SetChime(bool on)
        {
            Chime = on;
            Settings.Set("Clock", "Chime", on ? "1" : "0");
            Raise();
        }

        /// <summary>Reads 7:30, 07:30, 730 or 0730 (24-hour).</summary>
        public static bool TryParseTime(string s, out int minutes)
        {
            minutes = 0;
            s = (s ?? "").Trim().Replace('.', ':');
            int h, m;
            if (s.Contains(":"))
            {
                string[] p = s.Split(':');
                if (p.Length != 2 || !int.TryParse(p[0], out h) || !int.TryParse(p[1], out m)) return false;
            }
            else
            {
                if (s.Length < 1 || s.Length > 4 || !int.TryParse(s, out h)) return false;
                if (s.Length <= 2) m = 0; else { m = h % 100; h /= 100; }
            }
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        // ---------------------------------------------------------------- wake-ups

        /// <summary>Sets the single timer to wake at the next event, or stops it when there's none.</summary>
        static void Arm()
        {
            if (wake == null) return;
            wake.Stop();
            DateTime next = DateTime.MaxValue;
            if (State == TimerState.Running) next = endsAt;
            foreach (AlarmEntry a in Alarms) if (a.On && a.Next < next) next = a.Next;
            if (next == DateTime.MaxValue) return; // nothing to wait for: no timer at all
            double ms = (next - DateTime.Now).TotalMilliseconds;
            wake.Interval = TimeSpan.FromMilliseconds(Math.Max(15, Math.Min(60000, ms + 5)));
            wake.Start();
        }

        static void Check()
        {
            DateTime now = DateTime.Now;
            bool timerDone = State == TimerState.Running && now >= endsAt;
            AlarmEntry due = null;
            foreach (AlarmEntry a in Alarms) if (a.On && now >= a.Next) { a.On = false; due = a; } // each rings once
            if (timerDone) State = TimerState.Done;
            if (due != null) SaveAlarms();
            Arm();
            if (timerDone || due != null) Raise();
            if (timerDone) Notify(false, null);
            if (due != null) Notify(true, due);
        }

        static void Notify(bool alarm, AlarmEntry entry)
        {
            if (Chime) PlayChime(alarm);
            if (!TabVisible) View = alarm ? 1 : 0; // "Open Clock" shows the one that went off
            string text = alarm ? "Alarm · " + entry.Text : "Timer done · " + Human(Duration);
            if (window != null)
            {
                if (!window.PanelOpen) window.ShowAlert(text, true);
                else if (!TabVisible) window.ShowMessage(alarm ? "Alarm" : "Timer done", text, "Open Clock", delegate { window.OpenTab(typeof(Notch.UI.Tabs.ClockTab)); });
            }
            if (Finished != null) Finished(alarm);
        }

        static SoundPlayer player;

        static void PlayChime(bool alarm)
        {
            try
            {
                string media = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
                string file = System.IO.Path.Combine(media, alarm ? "Alarm01.wav" : "Windows Notify Calendar.wav");
                if (!System.IO.File.Exists(file)) { SystemSounds.Asterisk.Play(); return; }
                if (player != null) player.Dispose();
                player = new SoundPlayer(file);
                player.Play(); // asynchronous
            }
            catch (Exception e) { Program.Log(e); }
        }

        /// <summary>5:00, 25:00, 1:05:00.</summary>
        public static string Format(TimeSpan t)
        {
            int s = (int)Math.Ceiling(Math.Max(0, t.TotalSeconds) - 0.001);
            int h = s / 3600, m = s / 60 % 60, sec = s % 60;
            return h > 0 ? h + ":" + m.ToString("00") + ":" + sec.ToString("00") : m.ToString("00") + ":" + sec.ToString("00");
        }

        /// <summary>5 min, 1 h 30 min, 45 sec, 2 min 30 sec.</summary>
        static string Human(TimeSpan t)
        {
            int s = (int)Math.Round(t.TotalSeconds), h = s / 3600, m = s / 60 % 60, sec = s % 60;
            string r = (h > 0 ? h + " h " : "") + (m > 0 ? m + " min " : "") + (sec > 0 ? sec + " sec" : "");
            return r.Trim();
        }

        static void Raise() { if (Changed != null) Changed(null, EventArgs.Empty); }
    }
}
