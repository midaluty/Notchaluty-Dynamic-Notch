using System;
using System.Collections.Generic;
using Notch.Core;

namespace Notch.Services
{
    public enum HomeWidget { Reminders, Timer, AiUsage }

    public sealed class ReminderItem
    {
        public string Text;
        public bool Done;
    }

    /// <summary>
    /// The Home tab's settings in notch.ini: which widget is in each slot ([Home]) and the quick
    /// reminders ([Reminders]). Text is stored with ; | and % escaped (%3B %7C %25), so it survives
    /// the INI format.
    /// </summary>
    public static class HomeStore
    {
        public static event EventHandler Changed;

        public static HomeWidget[] Slots = { HomeWidget.Reminders, HomeWidget.AiUsage };
        public static readonly List<ReminderItem> Reminders = new List<ReminderItem>();
        const int MaxItems = 40;
        static bool loaded;

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            for (int i = 0; i < 2; i++)
            {
                HomeWidget w;
                if (Parse(Settings.Get("Home", "Widget" + (i + 1), ""), out w)) Slots[i] = w;
            }
            for (int i = 1; i <= MaxItems; i++)
            {
                string v = Settings.Get("Reminders", "Item" + i, "");
                int bar = v.IndexOf('|');
                if (bar < 1) continue;
                Reminders.Add(new ReminderItem { Done = v.Substring(0, bar) == "1", Text = Decode(v.Substring(bar + 1)) });
            }
        }

        static bool Parse(string v, out HomeWidget w)
        {
            switch ((v ?? "").ToLowerInvariant())
            {
                case "reminders": w = HomeWidget.Reminders; return true;
                case "timer": w = HomeWidget.Timer; return true;
                case "aiusage": case "ai": w = HomeWidget.AiUsage; return true;
            }
            w = HomeWidget.Reminders;
            return false;
        }

        static string Name(HomeWidget w) { return w == HomeWidget.Reminders ? "reminders" : w == HomeWidget.Timer ? "timer" : "aiusage"; }

        /// <summary>Puts a widget in a slot; if the other slot already shows it, the two swap.</summary>
        public static void SetSlot(int slot, HomeWidget w)
        {
            int other = 1 - slot;
            if (Slots[other] == w) Slots[other] = Slots[slot];
            Slots[slot] = w;
            Settings.Set("Home", "Widget1", Name(Slots[0]));
            Settings.Set("Home", "Widget2", Name(Slots[1]));
            Raise();
        }

        // ---------------------------------------------------------------- reminders

        public static void AddReminder(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || Reminders.Count >= MaxItems) return;
            Reminders.Add(new ReminderItem { Text = text });
            SaveReminders();
        }

        public static void ToggleReminder(ReminderItem r) { r.Done = !r.Done; SaveReminders(); }
        public static void RemoveReminder(ReminderItem r) { Reminders.Remove(r); SaveReminders(); }

        static void SaveReminders()
        {
            for (int i = 1; i <= MaxItems; i++)
                Settings.Set("Reminders", "Item" + i, i <= Reminders.Count ? (Reminders[i - 1].Done ? "1|" : "0|") + Encode(Reminders[i - 1].Text) : null);
            Raise();
        }

        static string Encode(string s) { return (s ?? "").Replace("%", "%25").Replace(";", "%3B").Replace("|", "%7C").Replace("\r", " ").Replace("\n", " "); }
        static string Decode(string s) { return (s ?? "").Replace("%7C", "|").Replace("%3B", ";").Replace("%25", "%"); }

        static void Raise() { if (Changed != null) Changed(null, EventArgs.Empty); }
    }
}
