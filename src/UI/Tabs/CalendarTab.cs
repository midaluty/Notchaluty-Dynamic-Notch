using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UniformGrid = System.Windows.Controls.Primitives.UniformGrid;
using System.Windows.Input;
using System.Windows.Media;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Left: the month (dates with saved items get a dot) and upcoming reminders.
    /// Right: the selected day's notes and reminders (edit, delete) and the add-item controls.
    /// Stored locally - see CalendarStore.
    /// </summary>
    public sealed class CalendarTab : PanelTab
    {
        public override string Title { get { return "Calendar"; } }
        public override string Glyph { get { return Ui.GCalendar; } }
        public override System.Windows.Media.Geometry Icon { get { return Ui.TabCalendar; } }
        public override double PreferredWidth { get { return 580; } }

        const double Cell = 32;
        static readonly Brush TodayRed = Ui.Frozen(Color.FromRgb(0xF9, 0x3E, 0x30));          // day cell size
        const double LeftWidth = Cell * 7;

        // Colour tags for notes and reminders (iOS-style system colours).
        static readonly string[] TagNames = { "red", "orange", "green", "blue" };
        static readonly Brush[] TagBrushes =
        {
            Ui.Frozen(Color.FromRgb(0xFF, 0x45, 0x3A)), Ui.Frozen(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            Ui.Frozen(Color.FromRgb(0x30, 0xD1, 0x58)), Ui.Frozen(Color.FromRgb(0x0A, 0x84, 0xFF))
        };
        static Brush TagBrush(string tag)
        {
            int i = Array.IndexOf(TagNames, tag ?? "");
            return i < 0 ? null : TagBrushes[i];
        }
        string colour = "";               // the colour chosen in the editor
        Border[] swatches;

        DateTime month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime selected = DateTime.Today;
        CalendarItem editing;
        bool reminder;

        TextBlock monthLabel, dayName, dayDate;
        Pressable todayButton;
        UniformGrid days;
        StackPanel dayItems, upcoming;
        TextBox text, time;
        Pressable bell, saveButton, cancelButton;
        TextBlock bellLabel, saveLabel, error;

        public override FrameworkElement Build()
        {
            Grid root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftWidth) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            root.Children.Add(BuildMonth());

            // Thin divider between the two columns.
            Border divider = new Border { Width = 1, Background = Ui.Divider, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetColumn(divider, 1);
            root.Children.Add(divider);

            FrameworkElement day = BuildDay();
            Grid.SetColumn(day, 2);
            root.Children.Add(day);

            CalendarStore.Changed += delegate { RenderMonth(); RenderDay(); RenderUpcoming(); };
            RenderMonth();
            RenderDay();
            RenderUpcoming();
            return root;
        }

        public override void OnShown()
        {
            // Refresh "today" and upcoming in case the date changed while the panel was closed.
            RenderMonth();
            RenderUpcoming();
        }

        // ---------------------------------------------------------------- month

        FrameworkElement BuildMonth()
        {
            StackPanel left = new StackPanel();

            Grid head = new Grid { Height = 28, Margin = new Thickness(0, 0, 0, 6) };
            monthLabel = Ui.Label("", 15, Ui.Text, FontWeights.SemiBold);
            monthLabel.Margin = new Thickness(4, 0, 0, 0);
            head.Children.Add(monthLabel);
            StackPanel nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Pressable prev = Round(Ui.GLeft, "Previous month", 26), nextM = Round(Ui.GRight, "Next month", 26);
            prev.Margin = new Thickness(0, 0, 2, 0);
            prev.Click += delegate { month = month.AddMonths(-1); RenderMonth(); RenderDay(); };
            nextM.Click += delegate { month = month.AddMonths(1); RenderMonth(); RenderDay(); };
            nav.Children.Add(prev);
            nav.Children.Add(nextM);
            head.Children.Add(nav);
            left.Children.Add(head);

            UniformGrid dow = new UniformGrid { Columns = 7, Height = 20 };
            DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                string n = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(((int)first + i) % 7));
                TextBlock t = Ui.Label(n.Length > 2 ? n.Substring(0, 2) : n, 10.5, Ui.TextFaint, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                dow.Children.Add(t);
            }
            left.Children.Add(dow);
            days = new UniformGrid { Columns = 7, Rows = 6, Height = Cell * 6, Margin = new Thickness(0, 2, 0, 0) };
            left.Children.Add(days);
            return left;
        }

        void RenderMonth()
        {
            monthLabel.Text = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            days.Children.Clear();
            Dictionary<string, List<string>> marked = CalendarStore.DayColours();
            DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            int offset = ((int)month.DayOfWeek - (int)first + 7) % 7;
            DateTime start = month.AddDays(-offset);
            for (int i = 0; i < 42; i++)
            {
                DateTime d = start.AddDays(i);
                List<string> tags;
                marked.TryGetValue(CalendarStore.Key(d), out tags);
                days.Children.Add(DayCell(d, d.Month == month.Month, tags));
            }
        }

        FrameworkElement DayCell(DateTime d, bool inMonth, List<string> tags)
        {
            bool hasItems = tags != null && tags.Count > 0;
            bool isSelected = d == selected, isToday = d == DateTime.Today;
            Pressable cell = new Pressable { Width = Cell - 3, Height = Cell - 3, CornerRadius = new CornerRadius((Cell - 3) / 2) };
            // Today: red circle, white number. Another selected day: white circle, black number.
            Brush fill = isToday ? TodayRed : isSelected ? Ui.On : null;
            cell.SetColors(fill ?? Brushes.Transparent, fill ?? Ui.ControlHover);
            Grid g = new Grid();
            Brush number = isToday ? Ui.Text : isSelected ? Brushes.Black : inMonth ? Ui.Text : Ui.TextFaint;
            TextBlock n = Ui.Label(d.Day.ToString(CultureInfo.CurrentCulture), 12, number,
                isToday || isSelected ? FontWeights.Bold : FontWeights.Normal);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            n.Margin = new Thickness(0, hasItems ? -3 : 0, 0, 0);
            g.Children.Add(n);
            if (hasItems)
            {
                // Dots = this date has notes or reminders: one per colour tag used (up to three).
                Brush plain = isToday ? Ui.Text : isSelected ? Brushes.Black : inMonth ? Ui.Text : Ui.TextFaint;
                StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
                foreach (string tag in tags.Take(3))
                {
                    Brush c = TagBrush(tag);
                    // On the red "today" circle a red dot would vanish, so tagged dots get a thin white edge there.
                    dots.Children.Add(new Border
                    {
                        Width = 4.5, Height = 4.5, CornerRadius = new CornerRadius(2.25), Margin = new Thickness(0.75, 0, 0.75, 0),
                        Background = c ?? plain,
                        BorderBrush = c != null && (isToday || isSelected) ? (isToday ? Ui.Text : Brushes.Black) : null,
                        BorderThickness = new Thickness(c != null && (isToday || isSelected) ? 0.6 : 0),
                        Opacity = inMonth || c == null ? 1 : 0.6
                    });
                }
                g.Children.Add(dots);
            }
            cell.Child = g;
            cell.ToolTip = d.ToString("D", CultureInfo.CurrentCulture);
            cell.Click += delegate { Select(d); };
            return cell;
        }

        void Select(DateTime d)
        {
            selected = d.Date;
            if (d.Month != month.Month || d.Year != month.Year) month = new DateTime(d.Year, d.Month, 1);
            CancelEdit();
            RenderMonth();
            RenderDay();
        }

        // ---------------------------------------------------------------- selected day

        FrameworkElement BuildDay()
        {
            StackPanel right = new StackPanel();

            Grid head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            StackPanel names = new StackPanel();
            dayName = Ui.Label("", 11.5, Ui.TextSecondary, FontWeights.SemiBold);
            dayDate = Ui.Label("", 17, Ui.Text, FontWeights.SemiBold);
            dayDate.Margin = new Thickness(0, 1, 0, 0);
            names.Children.Add(dayName);
            names.Children.Add(dayDate);
            head.Children.Add(names);
            todayButton = Pill("Today", false);
            todayButton.Height = 26;
            todayButton.HorizontalAlignment = HorizontalAlignment.Right;
            todayButton.VerticalAlignment = VerticalAlignment.Center;
            todayButton.ToolTip = "Go to today";
            todayButton.Click += delegate { Select(DateTime.Today); };
            head.Children.Add(todayButton);
            right.Children.Add(head);

            dayItems = new StackPanel();
            right.Children.Add(new ScrollViewer { Content = dayItems, MaxHeight = 172, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            right.Children.Add(BuildEditor());

            TextBlock upHead = Ui.Label("Upcoming reminders", 11.5, Ui.TextSecondary, FontWeights.SemiBold);
            upHead.Margin = new Thickness(2, 16, 0, 4);
            right.Children.Add(upHead);
            upcoming = new StackPanel();
            right.Children.Add(upcoming);
            return right;
        }

        void RenderDay()
        {
            DateTime today = DateTime.Today;
            dayName.Text = (selected == today ? "TODAY · " : selected == today.AddDays(1) ? "TOMORROW · " : "")
                + selected.ToString("dddd", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
            dayDate.Text = selected.ToString(selected.Year == today.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.CurrentCulture);
            dayItems.Children.Clear();
            List<CalendarItem> list = CalendarStore.On(selected);
            todayButton.Visibility = selected == today && month.Year == today.Year && month.Month == today.Month ? Visibility.Collapsed : Visibility.Visible;
            if (list.Count == 0)
            {
                Border none = new Border { CornerRadius = new CornerRadius(12), BorderBrush = Ui.Divider, BorderThickness = new Thickness(1), Padding = new Thickness(12, 11, 12, 11), Margin = new Thickness(0, 0, 0, 8) };
                none.Child = Ui.Label("Nothing planned. Add a note or reminder below.", 12, Ui.TextFaint);
                dayItems.Children.Add(none);
                return;
            }
            foreach (CalendarItem item in list) dayItems.Children.Add(ItemRow(item));
        }

        FrameworkElement ItemRow(CalendarItem item)
        {
            Border row = new Border { CornerRadius = new CornerRadius(12), Background = item == editing ? Ui.ControlHover : Ui.Control, Padding = new Thickness(12, 8, 6, 8), Margin = new Thickness(0, 0, 0, 6) };
            Brush tagBrush = TagBrush(item.Tag);
            if (tagBrush != null) row.Padding = new Thickness(8, 8, 6, 8);
            Grid outer = new Grid();
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (tagBrush != null)
                outer.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = tagBrush, Margin = new Thickness(0, 1, 9, 1), ToolTip = Capitalise(item.Tag) });
            Grid g = new Grid();
            Grid.SetColumn(g, 1);
            outer.Children.Add(g);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Time column: the time (or "Note"), with a bell for reminders.
            StackPanel when = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            string t = item.Time.Length > 0 ? item.Time : item.IsReminder ? "09:00" : "Note";
            when.Children.Add(Ui.Label(t, 12, item.Time.Length > 0 || item.IsReminder ? Ui.Text : Ui.TextFaint, FontWeights.SemiBold));
            if (item.IsReminder)
            {
                TextBlock b = Ui.Glyph(Ui.GBell, 10, Ui.TextSecondary);
                b.Margin = new Thickness(5, 1, 0, 0);
                when.Children.Add(b);
                when.ToolTip = item.Time.Length > 0 ? "Reminder" : "Reminder with no time set: shown at 9:00";
            }
            g.Children.Add(when);

            TextBlock body = Ui.Label(item.Text, 12.5, Ui.Text);
            body.TextWrapping = TextWrapping.Wrap;
            body.TextTrimming = TextTrimming.None;
            body.VerticalAlignment = VerticalAlignment.Top;
            body.Margin = new Thickness(0, 1, 8, 0);
            Grid.SetColumn(body, 1);
            g.Children.Add(body);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, 0, -3) };
            Pressable edit = Round(Ui.GEdit, "Edit", 24), del = Round(Ui.GDelete, "Delete", 24);
            edit.Click += delegate { BeginEdit(item); };
            del.Click += delegate
            {
                if (editing == item) CancelEdit();
                CalendarStore.Delete(item);
            };
            buttons.Children.Add(edit);
            buttons.Children.Add(del);
            Grid.SetColumn(buttons, 2);
            g.Children.Add(buttons);
            row.Child = outer;
            return row;
        }

        // ---------------------------------------------------------------- add / edit

        StackPanel BuildEditor()
        {
            StackPanel p = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            text = SettingsView.Field();
            text.Height = 34;
            Grid textHost = WithPlaceholder(text, "Add a note or reminder…");
            text.Padding = new Thickness(8, 0, 96, 0); // room for the colour swatches
            textHost.Children.Add(BuildSwatches());
            text.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Save(); e.Handled = true; } else if (e.Key == Key.Escape && editing != null) { CancelEdit(); e.Handled = true; } };
            p.Children.Add(Rounded(textHost));

            Grid row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            time = SettingsView.Field();
            time.ToolTip = "Optional time, 24-hour (e.g. 14:30)";
            time.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Save(); e.Handled = true; } };
            row.Children.Add(Rounded(WithPlaceholder(time, "Time")));

            // Reminder toggle: bell + label, white when on.
            StackPanel bellContent = new StackPanel { Orientation = Orientation.Horizontal };
            bellContent.Children.Add(Ui.Glyph(Ui.GBell, 12, Ui.Text));
            bellLabel = Ui.Label("Remind", 12, Ui.Text, FontWeights.SemiBold);
            bellLabel.Margin = new Thickness(6, 0, 0, 0);
            bellContent.Children.Add(bellLabel);
            bell = new Pressable { Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(11, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), Child = bellContent, ToolTip = "Reminder: the notch shows it when it's due (9:00 if no time is set)" };
            bell.Click += delegate { reminder = !reminder; UpdateBell(); };
            Grid.SetColumn(bell, 1);
            row.Children.Add(bell);

            cancelButton = Pill("Cancel", false);
            cancelButton.Margin = new Thickness(0, 0, 6, 0);
            cancelButton.Visibility = Visibility.Collapsed;
            cancelButton.Click += delegate { CancelEdit(); };
            Grid.SetColumn(cancelButton, 3);
            row.Children.Add(cancelButton);

            saveButton = Pill("Add", true);
            saveLabel = (TextBlock)saveButton.Child;
            saveButton.ToolTip = "Add (Enter)";
            saveButton.Click += delegate { Save(); };
            Grid.SetColumn(saveButton, 4);
            row.Children.Add(saveButton);
            p.Children.Add(row);

            error = Ui.Label("", 11.5, Ui.Warning);
            error.TextWrapping = TextWrapping.Wrap;
            error.TextTrimming = TextTrimming.None;
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(2, 6, 0, 0);
            p.Children.Add(error);
            return p;
        }

        /// <summary>Four colour dots (red, orange, green, blue); click one to tag the item, click it again to clear.</summary>
        FrameworkElement BuildSwatches()
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            swatches = new Border[TagNames.Length];
            for (int i = 0; i < TagNames.Length; i++)
            {
                string tag = TagNames[i];
                Border ring = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.6), Margin = new Thickness(1, 0, 1, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Capitalise(tag) };
                ring.Child = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = TagBrushes[i] };
                ring.MouseLeftButtonUp += (s, e) => { colour = colour == tag ? "" : tag; UpdateSwatches(); e.Handled = true; };
                swatches[i] = ring;
                p.Children.Add(ring);
            }
            UpdateSwatches();
            return p;
        }

        void UpdateSwatches()
        {
            if (swatches == null) return;
            for (int i = 0; i < swatches.Length; i++)
                swatches[i].BorderBrush = TagNames[i] == colour ? Ui.Text : Brushes.Transparent; // white ring = chosen
        }

        static string Capitalise(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1); }

        void UpdateBell()
        {
            bell.SetColors(reminder ? Ui.On : Ui.Control, reminder ? Ui.On : Ui.ControlHover);
            StackPanel c = (StackPanel)bell.Child;
            foreach (UIElement e in c.Children) ((TextBlock)e).Foreground = reminder ? Ui.OnText : Ui.Text;
        }

        void BeginEdit(CalendarItem item)
        {
            editing = item;
            text.Text = item.Text;
            time.Text = item.Time;
            reminder = item.IsReminder;
            UpdateBell();
            colour = item.Tag;
            UpdateSwatches();
            saveLabel.Text = "Save";
            saveButton.ToolTip = "Save changes (Enter)";
            cancelButton.Visibility = Visibility.Visible;
            RenderDay();
            text.Focus();
            text.CaretIndex = text.Text.Length;
        }

        void CancelEdit()
        {
            editing = null;
            if (text == null) return;
            text.Text = "";
            time.Text = "";
            reminder = false;
            UpdateBell();
            colour = "";
            UpdateSwatches();
            saveLabel.Text = "Add";
            saveButton.ToolTip = "Add (Enter)";
            cancelButton.Visibility = Visibility.Collapsed;
            error.Visibility = Visibility.Collapsed;
            RenderDay();
        }

        void Save()
        {
            string body = text.Text.Trim();
            if (body.Length == 0) { ShowError("Type a note first."); return; }
            string t = NormalizeTime(time.Text);
            if (t == null) { ShowError("Use a 24-hour time like 09:30, or leave it empty."); return; }
            error.Visibility = Visibility.Collapsed;

            CalendarItem item = editing ?? new CalendarItem { Date = CalendarStore.Key(selected) };
            bool timeChanged = item.Time != t || item.IsReminder != reminder;
            item.Text = body;
            item.Time = t;
            item.IsReminder = reminder;
            item.Color = colour;
            if (timeChanged) item.Notified = item.IsReminder && item.When <= DateTime.Now; // don't alert for a time already past
            CalendarStore.Save(item);
            CancelEdit();
        }

        void ShowError(string message)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
        }

        /// <summary>"9", "930", "9:30", "09.30" -> "09:30"; "" -> ""; invalid -> null.</summary>
        static string NormalizeTime(string s)
        {
            s = (s ?? "").Trim().Replace('.', ':');
            if (s.Length == 0) return "";
            int h, m = 0;
            if (s.Contains(":"))
            {
                string[] parts = s.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out h) || !int.TryParse(parts[1], out m)) return null;
            }
            else if (s.Length <= 2) { if (!int.TryParse(s, out h)) return null; }
            else if (s.Length <= 4) { if (!int.TryParse(s.Substring(0, s.Length - 2), out h) || !int.TryParse(s.Substring(s.Length - 2), out m)) return null; }
            else return null;
            if (h < 0 || h > 23 || m < 0 || m > 59) return null;
            return h.ToString("00") + ":" + m.ToString("00");
        }

        // ---------------------------------------------------------------- upcoming

        void RenderUpcoming()
        {
            upcoming.Children.Clear();
            List<CalendarItem> list = CalendarStore.Upcoming(3);
            if (list.Count == 0)
            {
                TextBlock none = Ui.Label("Nothing coming up.", 11.5, Ui.TextFaint);
                none.Margin = new Thickness(2, 0, 0, 0);
                upcoming.Children.Add(none);
                return;
            }
            foreach (CalendarItem r in list)
            {
                Pressable row = new Pressable { CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 4, 6, 4), Margin = new Thickness(0, 0, 0, 2) };
                row.SetColors(Brushes.Transparent, Ui.ControlHover);
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                Brush upTag = TagBrush(r.Tag);
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                StackPanel whenCell = new StackPanel { Orientation = Orientation.Horizontal };
                whenCell.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = upTag ?? Ui.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                whenCell.Children.Add(Ui.Label(FormatWhen(r.When), 11, Ui.TextSecondary));
                g.Children.Add(whenCell);
                TextBlock what = Ui.Label(r.Text, 11.5, Ui.Text);
                Grid.SetColumn(what, 1);
                g.Children.Add(what);
                row.Child = g;
                row.ToolTip = r.Text;
                CalendarItem target = r;
                row.Click += delegate { Select(target.Day); };
                upcoming.Children.Add(row);
            }
        }

        static string FormatWhen(DateTime w)
        {
            if (w.Date == DateTime.Today) return "Today " + Ui.Time(w);
            if (w.Date == DateTime.Today.AddDays(1)) return "Tmrw " + Ui.Time(w);
            return w.ToString("MMM d ", CultureInfo.CurrentCulture) + Ui.Time(w);
        }

        // ---------------------------------------------------------------- helpers

        static Pressable Round(string glyph, string tooltip, double size)
        {
            Pressable b = new Pressable { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), ToolTip = tooltip, Child = Ui.Glyph(glyph, 10, Ui.TextSecondary) };
            b.SetColors(Brushes.Transparent, Ui.ControlHover);
            return b;
        }

        static Pressable Pill(string label, bool primary)
        {
            Pressable b = new Pressable { Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(14, 0, 14, 0), Child = Ui.Label(label, 12, primary ? Ui.OnText : Ui.Text, FontWeights.SemiBold) };
            if (primary) b.SetColors(Ui.On, Ui.On);
            return b;
        }

        /// <summary>Gives a text box rounded corners.</summary>
        static Border Rounded(FrameworkElement field)
        {
            return new Border { CornerRadius = new CornerRadius(10), Background = Ui.Control, Child = field, ClipToBounds = true };
        }

        /// <summary>Grey hint text shown inside an empty text box.</summary>
        static Grid WithPlaceholder(TextBox box, string hint)
        {
            box.Background = Brushes.Transparent;
            box.Height = 30;
            Grid g = new Grid();
            g.Children.Add(box);
            TextBlock h = Ui.Label(hint, 12.5, Ui.TextFaint);
            h.Margin = new Thickness(10, 0, 0, 0);
            h.IsHitTestVisible = false;
            g.Children.Add(h);
            box.TextChanged += delegate { h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            return g;
        }
    }
}
