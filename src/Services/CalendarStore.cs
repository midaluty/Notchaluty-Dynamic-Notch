using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows.Threading;
using Notch.Core;
using Notch.UI;

namespace Notch.Services
{
    /// <summary>A note or reminder on a date.</summary>
    [DataContract]
    public sealed class CalendarItem
    {
        [DataMember(Order = 1)] public string Id = Guid.NewGuid().ToString("N");
        [DataMember(Order = 2)] public string Date = "";      // yyyy-MM-dd
        [DataMember(Order = 3)] public string Time = "";      // HH:mm, or empty
        [DataMember(Order = 4)] public string Text = "";
        [DataMember(Order = 5)] public bool IsReminder;
        [DataMember(Order = 6)] public bool Notified;
        /// <summary>Colour tag: "red", "orange", "green", "blue", or empty for none.</summary>
        [DataMember(Order = 7)] public string Color = "";

        /// <summary>The colour tag, never null (items saved before colours existed have none).</summary>
        public string Tag { get { return Color ?? ""; } }

        public DateTime Day { get { return DateTime.ParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture); } }

        /// <summary>When a reminder fires: its time, or 09:00 if it has no time.</summary>
        public DateTime When
        {
            get
            {
                TimeSpan t;
                return Day + (TimeSpan.TryParseExact(Time, @"hh\:mm", CultureInfo.InvariantCulture, out t) ? t : TimeSpan.FromHours(9));
            }
        }
    }

    /// <summary>
    /// Notes and reminders stored locally in %LOCALAPPDATA%\NotchIsland\calendar.json, so the
    /// calendar works without any account. (Syncing with an online calendar is optional and not
    /// built in; this store is the place to add it.)
    /// </summary>
    public static class CalendarStore
    {
        static readonly string FilePath = Path.Combine(Settings.DataFolder, "calendar.json");
        static List<CalendarItem> items;
        public static event EventHandler Changed;

        static List<CalendarItem> Items
        {
            get
            {
                if (items == null) items = Load();
                return items;
            }
        }

        public static string Key(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        public static List<CalendarItem> On(DateTime day)
        {
            string k = Key(day);
            return Items.Where(i => i.Date == k).OrderBy(i => i.Time.Length == 0 ? "99" : i.Time).ToList();
        }

        /// <summary>For each date with items: the colour tags used that day, in order ("" = untagged).</summary>
        public static Dictionary<string, List<string>> DayColours()
        {
            Dictionary<string, List<string>> d = new Dictionary<string, List<string>>();
            foreach (CalendarItem i in Items.OrderBy(x => x.Time.Length == 0 ? "99" : x.Time))
            {
                List<string> l;
                if (!d.TryGetValue(i.Date, out l)) d[i.Date] = l = new List<string>();
                if (!l.Contains(i.Tag)) l.Add(i.Tag);
            }
            return d;
        }

        public static HashSet<string> DatesWithItems()
        {
            return new HashSet<string>(Items.Select(i => i.Date));
        }

        /// <summary>Reminders that haven't happened yet, soonest first.</summary>
        public static List<CalendarItem> Upcoming(int max)
        {
            DateTime now = DateTime.Now;
            return Items.Where(i => i.IsReminder && i.When >= now).OrderBy(i => i.When).Take(max).ToList();
        }

        /// <summary>Reminders whose time has come and that haven't been shown yet.</summary>
        public static List<CalendarItem> Due()
        {
            DateTime now = DateTime.Now;
            return Items.Where(i => i.IsReminder && !i.Notified && i.When <= now && i.When > now.AddHours(-12)).ToList();
        }

        public static void Save(CalendarItem item)
        {
            if (!Items.Contains(item)) Items.Add(item);
            Persist();
        }

        public static void Delete(CalendarItem item)
        {
            Items.Remove(item);
            Persist();
        }

        public static void MarkNotified(CalendarItem item)
        {
            item.Notified = true;
            Persist();
        }

        static List<CalendarItem> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<CalendarItem>();
                // ReadAllText drops a byte-order mark (added by some editors), which the JSON reader rejects.
                using (MemoryStream f = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(FilePath))))
                {
                    List<CalendarItem> list = (List<CalendarItem>)new DataContractJsonSerializer(typeof(List<CalendarItem>)).ReadObject(f);
                    return list ?? new List<CalendarItem>();
                }
            }
            catch (Exception)
            {
                // Keep a copy of an unreadable file instead of overwriting it.
                try { File.Copy(FilePath, FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch (Exception) { }
                return new List<CalendarItem>();
            }
        }

        static void Persist()
        {
            try
            {
                Directory.CreateDirectory(Settings.DataFolder);
                string tmp = FilePath + ".tmp";
                using (FileStream f = File.Create(tmp))
                    new DataContractJsonSerializer(typeof(List<CalendarItem>)).WriteObject(f, Items);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception e) { Program.Log(e); }
            if (Changed != null) Changed(null, EventArgs.Empty);
        }
    }

    /// <summary>Checks for due reminders every 30 seconds and shows them on the notch.</summary>
    static class Reminders
    {
        public static void Start(NotchWindow window, Dispatcher dispatcher)
        {
            DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(30) };
            t.Tick += delegate { Check(window); };
            t.Start();
            dispatcher.BeginInvoke(new Action(() => Check(window)), DispatcherPriority.ApplicationIdle);
        }

        static void Check(NotchWindow window)
        {
            foreach (CalendarItem r in CalendarStore.Due())
            {
                window.ShowAlert(r.Text.Length > 60 ? r.Text.Substring(0, 57) + "..." : r.Text);
                CalendarStore.MarkNotified(r);
                break; // one at a time; the next shows on the next check
            }
        }
    }
}
