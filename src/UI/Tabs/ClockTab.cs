using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Three views, switched with a small bar centred at the bottom: Timer, Alarm and Stopwatch.
    ///   Timer: a ring around the merged play/pause button that starts full and empties
    ///          counter-clockwise, the time left, presets (5, 15, 30 min) and custom minutes/seconds.
    ///   Alarm: a list of alarms (time + switch), + to add one, and the chime bell.
    ///   Stopwatch: mm:ss (hover: mm:ss.cc), play/pause, lap/reset, and the laps below.
    /// Everything lives in Services.ClockService, so it keeps going while the panel is closed.
    /// </summary>
    public sealed class ClockTab : PanelTab
    {
        public override string Title { get { return "Clock"; } }
        public override string Glyph { get { return ""; } }
        public override Geometry Icon { get { return Ui.TabClock; } }
        public override bool KeepWhenClosed { get { return false; } } // all state is in ClockService

        static readonly Brush Accent = Ui.Frozen(Color.FromRgb(0xFF, 0xA8, 0x0C));
        static readonly Brush AccentTrack = Ui.Frozen(Color.FromArgb(0x40, 0xFF, 0xA8, 0x0C));
        static readonly Brush GreyRing = Ui.Frozen(Ui.Pick(Color.FromRgb(0x3B, 0x3D, 0x3F), Color.FromRgb(0xD1, 0xD1, 0xD6)));
        static readonly Brush ResetRed = Ui.Frozen(Color.FromRgb(0xB7, 0x40, 0x46));
        static readonly Brush MutedRed = Ui.Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));
        static readonly Brush SegmentOn = Ui.Frozen(Ui.Pick(Color.FromRgb(58, 58, 62), Color.FromRgb(214, 214, 219))); // the main tabs' highlight

        const double RingSize = 120, RingStroke = 6;
        const double ContentHeight = 176; // the same for every view, so the bar below never moves

        static readonly string[] ViewNames = { "Timer", "Alarm", "Stopwatch" };
        FrameworkElement[] views;
        Pressable[] segments;

        DispatcherTimer frame;
        EventHandler changed;
        Action<bool> finished;

        public override FrameworkElement Build()
        {
            StackPanel root = new StackPanel();
            Grid content = new Grid { Height = ContentHeight };
            views = new FrameworkElement[] { BuildTimer(), BuildAlarms(), BuildStopwatch() };
            foreach (FrameworkElement v in views) content.Children.Add(v);
            root.Children.Add(content);
            root.Children.Add(BuildSegments());

            frame = new DispatcherTimer(DispatcherPriority.Render);
            frame.Tick += delegate { Frame(); };
            changed = delegate { Render(); };
            finished = delegate (bool alarm) { if (ClockService.TabVisible) Pulse(alarm); };
            ClockService.Changed += changed;
            ClockService.Finished += finished;
            ShowView(ClockService.View);
            return root;
        }

        public override void OnShown()
        {
            ClockService.TabVisible = true;
            ShowView(ClockService.View);
        }

        public override void OnHidden()
        {
            ClockService.TabVisible = false;
            if (frame != null) frame.Stop();
        }

        public override void Release()
        {
            ClockService.Changed -= changed;
            ClockService.Finished -= finished;
            if (frame != null) frame.Stop();
        }

        // ---------------------------------------------------------------- sub-tab bar

        // Same look as the panel's main tabs: grey filled icons, white when selected, with a grey
        // rounded square that slides behind the selected one.
        const double SegmentWidth = 40, SegmentGap = 4;
        static readonly Color IconGrey = Color.FromRgb(130, 130, 136), IconHover = Ui.Pick(Color.FromRgb(200, 200, 205), Color.FromRgb(80, 80, 86));
        Border segmentIndicator;
        readonly TranslateTransform segmentShift = new TranslateTransform();
        SolidColorBrush[] segmentBrushes;
        bool segmentPlaced;

        FrameworkElement BuildSegments()
        {
            Geometry[] icons = { Ui.ClockTimerIcon, Ui.ClockAlarmIcon, Ui.ClockStopwatchIcon };
            Grid bar = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            segmentIndicator = new Border
            {
                Width = SegmentWidth, Height = 32, CornerRadius = new CornerRadius(11), Background = SegmentOn,
                HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, RenderTransform = segmentShift
            };
            bar.Children.Add(segmentIndicator); // first, so it sits behind the icons
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
            segments = new Pressable[ViewNames.Length];
            segmentBrushes = new SolidColorBrush[ViewNames.Length];
            for (int i = 0; i < ViewNames.Length; i++)
            {
                int index = i;
                SolidColorBrush brush = new SolidColorBrush(IconGrey);
                Pressable p = new Pressable
                {
                    Width = SegmentWidth, Height = 32, Plain = true, ToolTip = ViewNames[i],
                    Margin = new Thickness(i == 0 ? 0 : SegmentGap, 0, 0, 0),
                    Child = Ui.FilledIcon(icons[i], 18, brush)
                };
                p.SetColors(Brushes.Transparent, Brushes.Transparent);
                p.MouseEnter += delegate { TintSegment(index); };
                p.MouseLeave += delegate { TintSegment(index); };
                p.Click += delegate { ShowView(index); };
                System.Windows.Automation.AutomationProperties.SetName(p, ViewNames[i]);
                segments[i] = p;
                segmentBrushes[i] = brush;
                row.Children.Add(p);
            }
            bar.Children.Add(row);
            return bar;
        }

        void TintSegment(int i)
        {
            Color to = i == ClockService.View ? Ui.Ink(255) : segments[i].IsMouseOver ? IconHover : IconGrey;
            if (Ui.ReduceMotion) { segmentBrushes[i].BeginAnimation(SolidColorBrush.ColorProperty, null); segmentBrushes[i].Color = to; }
            else segmentBrushes[i].BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(180)));
        }

        void ShowView(int index)
        {
            if (index < 0 || index >= views.Length) index = 0;
            ClockService.View = index;
            for (int i = 0; i < views.Length; i++)
            {
                views[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                TintSegment(i);
            }
            // Slide the highlight (placed without animation the first time).
            Ui.Animate(segmentShift, TranslateTransform.XProperty, index * (SegmentWidth + SegmentGap), segmentPlaced ? 300 : 0);
            segmentPlaced = true;
            Render();
        }

        void Render()
        {
            if (views == null) return;
            RenderTimerState();
            RenderAlarms();
            RenderStopwatchState();
            UpdateFrame();
        }

        /// <summary>
        /// The redraw timer runs only while the tab is on screen and the shown view is counting:
        /// 10 a second for the timer ring, 30 for the stopwatch's hundredths (on hover), else 5.
        /// </summary>
        void UpdateFrame()
        {
            int ms = 0;
            if (ClockService.TabVisible)
            {
                if (ClockService.View == 0 && ClockService.State == TimerState.Running) ms = 100;
                else if (ClockService.View == 2 && ClockService.WatchRunning) ms = watchHover ? 33 : 200;
            }
            if (ms == 0) { frame.Stop(); return; }
            frame.Interval = TimeSpan.FromMilliseconds(ms);
            if (!frame.IsEnabled) frame.Start();
        }

        void Frame()
        {
            if (ClockService.View == 0) RenderTimer();
            else if (ClockService.View == 2) RenderWatchTime();
            UpdateFrame();
        }

        // ================================================================ timer

        Path arc;
        Grid ringHost;
        FrameworkElement playIcon, pauseIcon;
        TextBlock left, ends;
        Pressable[] presets;
        Pressable reset;
        TextBox minBox, secBox;
        static readonly int[] PresetMinutes = { 5, 15, 30 };

        FrameworkElement BuildTimer()
        {
            Grid g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RingSize) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Ring: a faint full circle, with the time left drawn over it in the accent colour.
            ringHost = new Grid { Width = RingSize, Height = RingSize, VerticalAlignment = VerticalAlignment.Center };
            ringHost.Children.Add(new Ellipse { Stroke = AccentTrack, StrokeThickness = RingStroke, Margin = new Thickness(RingStroke / 2) });
            arc = new Path { Stroke = Accent, StrokeThickness = RingStroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            ringHost.Children.Add(arc);

            // Merged play/pause: no border or background, just the icon.
            Pressable play = new Pressable { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Flat = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Start / pause" };
            Grid icons = new Grid();
            playIcon = Ui.FilledIcon(Geometry.Parse(Ui.IPlay), 38, Accent);
            playIcon.Margin = new Thickness(5, 0, 0, 0); // optical centre of the triangle
            pauseIcon = Ui.FilledIcon(Geometry.Parse(Ui.IPause), 36, Accent);
            icons.Children.Add(playIcon);
            icons.Children.Add(pauseIcon);
            play.Child = icons;
            play.Click += delegate { CommitCustom(false); ClockService.PlayPause(); };
            System.Windows.Automation.AutomationProperties.SetName(play, "Play or pause timer");
            ringHost.Children.Add(play);
            g.Children.Add(ringHost);

            StackPanel right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(right, 2);

            Grid top = new Grid();
            left = Ui.Label("", 40, Ui.Text, FontWeights.Light);
            left.Margin = new Thickness(-2, -6, 0, 0);
            top.Children.Add(left);
            reset = new Pressable { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Reset", Child = Ui.Glyph(Ui.GClose, 10, Ui.TextSecondary) };
            reset.SetColors(Ui.Control, Ui.ControlHover);
            reset.Click += delegate { ClockService.Reset(); };
            top.Children.Add(reset);
            right.Children.Add(top);

            ends = Ui.Label("", 12, Ui.TextFaint);
            ends.Height = 16;
            ends.Margin = new Thickness(1, 0, 0, 10);
            right.Children.Add(ends);

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
            presets = new Pressable[PresetMinutes.Length];
            for (int i = 0; i < PresetMinutes.Length; i++)
            {
                int minutes = PresetMinutes[i];
                Pressable p = Pill(minutes + "m");
                p.Margin = new Thickness(0, 0, 6, 0);
                p.ToolTip = "Start a " + minutes + " minute timer";
                p.Click += delegate { ClockService.SetDuration(TimeSpan.FromMinutes(minutes)); ClockService.PlayPause(); };
                presets[i] = p;
                row.Children.Add(p);
            }

            // Custom length: minutes and seconds; Enter starts it.
            minBox = SmallBox(3);
            secBox = SmallBox(2);
            row.Children.Add(Rounded(WithPlaceholder(minBox, "min"), new Thickness(4, 0, 0, 0)));
            TextBlock colon = Ui.Label(":", 14, Ui.TextFaint, FontWeights.SemiBold);
            colon.Margin = new Thickness(4, -2, 4, 0);
            row.Children.Add(colon);
            row.Children.Add(Rounded(WithPlaceholder(secBox, "sec"), new Thickness(0)));
            right.Children.Add(row);

            g.Children.Add(right);
            return g;
        }

        TextBox SmallBox(int maxLength)
        {
            TextBox b = SettingsView.Field();
            b.Width = 44;
            b.MaxLength = maxLength;
            b.TextAlignment = TextAlignment.Center;
            b.Padding = new Thickness(2, 0, 2, 0);
            b.ToolTip = "Custom timer: minutes and seconds, then Enter";
            b.PreviewTextInput += (s, e) => { foreach (char c in e.Text) if (!char.IsDigit(c)) { e.Handled = true; break; } };
            b.KeyDown += (s, e) => { if (e.Key == Key.Enter) { if (CommitCustom(true)) ClockService.PlayPause(); e.Handled = true; } };
            return b;
        }

        /// <summary>Uses the custom minutes/seconds, if any were typed. True if a new length was set.</summary>
        bool CommitCustom(bool any)
        {
            int m = 0, s = 0;
            bool hasM = int.TryParse(minBox.Text, out m), hasS = int.TryParse(secBox.Text, out s);
            if (!hasM && !hasS) return false;
            if (!any && ClockService.State == TimerState.Running) return false;
            minBox.Text = secBox.Text = "";
            int total = Math.Max(0, m) * 60 + Math.Max(0, s);
            if (total <= 0) return false;
            ClockService.SetDuration(TimeSpan.FromSeconds(total));
            Keyboard.ClearFocus();
            return true;
        }

        void RenderTimerState()
        {
            RenderTimer();
            bool running = ClockService.State == TimerState.Running;
            playIcon.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            pauseIcon.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            reset.Visibility = ClockService.State == TimerState.Idle ? Visibility.Hidden : Visibility.Visible;
            ends.Text = running ? "Ends " + Ui.Time(ClockService.EndsAt)
                : ClockService.State == TimerState.Paused ? "Paused" : ClockService.State == TimerState.Done ? "Done" : "";
            for (int i = 0; i < presets.Length; i++)
            {
                bool sel = Math.Abs(ClockService.Duration.TotalSeconds - PresetMinutes[i] * 60) < 0.5;
                presets[i].SetColors(sel ? Ui.On : Ui.Control, sel ? Ui.On : Ui.ControlHover);
                ((TextBlock)presets[i].Child).Foreground = sel ? Ui.OnText : Ui.Text;
            }
        }

        string shownText;
        double shownFraction = -1;

        void RenderTimer()
        {
            string t = ClockService.Format(ClockService.Remaining);
            if (t != shownText) { shownText = t; left.Text = t; }
            double f = ClockService.Fraction;
            if (Math.Abs(f - shownFraction) < 0.0005) return;
            shownFraction = f;
            arc.Data = RingGeometry(f);
        }

        /// <summary>
        /// The part of the ring still left: from 12 o'clock clockwise round to f of a full turn,
        /// so as time runs out its end retreats counter-clockwise back to the top.
        /// </summary>
        static Geometry RingGeometry(double f)
        {
            double r = (RingSize - RingStroke) / 2, c = RingSize / 2;
            if (f >= 0.9999) { Geometry full = new EllipseGeometry(new Point(c, c), r, r); full.Freeze(); return full; }
            if (f <= 0.0001) return Geometry.Empty;
            double a = f * 2 * Math.PI;
            Point start = new Point(c, c - r), end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
            PathFigure fig = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
            PathGeometry g = new PathGeometry();
            g.Figures.Add(fig);
            g.Freeze();
            return g;
        }

        /// <summary>A subtle pulse when the timer or an alarm goes off while the tab is open.</summary>
        void Pulse(bool alarm)
        {
            if (Ui.ReduceMotion) return;
            ShowView(alarm ? 1 : 0);
            DoubleAnimation a = new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(450)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            if (alarm) alarmList.BeginAnimation(UIElement.OpacityProperty, a);
            else { ringHost.BeginAnimation(UIElement.OpacityProperty, a); left.BeginAnimation(UIElement.OpacityProperty, a); }
        }

        // ================================================================ alarms

        StackPanel alarmList;
        TextBlock noAlarms;
        Pressable chime;
        TextBlock chimeBell;
        Line chimeSlash;
        readonly List<AlarmEntry> shownAlarms = new List<AlarmEntry>();
        readonly Dictionary<AlarmEntry, AlarmRow> rows = new Dictionary<AlarmEntry, AlarmRow>();

        sealed class AlarmRow
        {
            public TextBox Box;
            public TextBlock Hint;
            public Border Track;
            public TranslateTransform Knob;
        }

        FrameworkElement BuildAlarms()
        {
            DockPanel p = new DockPanel { LastChildFill = true };

            Grid head = new Grid { Height = 32 };
            DockPanel.SetDock(head, Dock.Top);
            head.Children.Add(Ui.Label("Alarms", 15, Ui.Text, FontWeights.SemiBold));
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

            // Chime: a white outline bell; when off, a red bell with a line through it.
            Grid bell = new Grid { Width = 30, Height = 30 };
            chimeBell = Ui.Glyph(Ui.GBell, 16, Ui.Text);
            bell.Children.Add(chimeBell);
            chimeSlash = new Line { X1 = 8, Y1 = 8, X2 = 22, Y2 = 22, Stroke = MutedRed, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            bell.Children.Add(chimeSlash);
            chime = new Pressable { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Flat = true, Margin = new Thickness(0, 0, 8, 0), Child = bell };
            chime.Click += delegate { ClockService.SetChime(!ClockService.Chime); };
            System.Windows.Automation.AutomationProperties.SetName(chime, "Chime on or off");
            buttons.Children.Add(chime);

            // +: an amber circle with a white plus. Adds an alarm at 00:00, ready to type over.
            Pressable add = CircleButton(Accent, Ui.VectorIcon(null, "M12,5 V19 M5,12 H19", 14, Ui.Text), 30);
            add.ToolTip = "Add an alarm";
            add.Click += delegate { AddAlarm(); };
            System.Windows.Automation.AutomationProperties.SetName(add, "Add alarm");
            buttons.Children.Add(add);
            head.Children.Add(buttons);
            p.Children.Add(head);

            Grid body = new Grid();
            alarmList = new StackPanel();
            body.Children.Add(new ScrollViewer { Content = alarmList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(0, 4, 0, 0) });
            noAlarms = Ui.Label("No alarms. Press + to add one.", 12.5, Ui.TextFaint);
            noAlarms.HorizontalAlignment = HorizontalAlignment.Center;
            noAlarms.IsHitTestVisible = false;
            body.Children.Add(noAlarms);
            p.Children.Add(body);
            return p;
        }

        void AddAlarm()
        {
            AlarmEntry a = ClockService.AddAlarm(); // raises Changed: the row is built
            AlarmRow r;
            if (!rows.TryGetValue(a, out r)) return;
            r.Box.BringIntoView();
            r.Box.Focus();
            r.Box.SelectAll();
        }

        void RenderAlarms()
        {
            // Rebuild the rows only when alarms were added or removed (keeps typing focus otherwise).
            bool same = shownAlarms.Count == ClockService.Alarms.Count;
            for (int i = 0; same && i < shownAlarms.Count; i++) same = shownAlarms[i] == ClockService.Alarms[i];
            if (!same)
            {
                alarmList.Children.Clear();
                rows.Clear();
                shownAlarms.Clear();
                foreach (AlarmEntry a in ClockService.Alarms)
                {
                    if (shownAlarms.Count > 0) alarmList.Children.Add(new Border { Height = 1, Background = Ui.Divider });
                    alarmList.Children.Add(BuildAlarmRow(a));
                    shownAlarms.Add(a);
                }
            }
            noAlarms.Visibility = shownAlarms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (AlarmEntry a in shownAlarms)
            {
                AlarmRow r = rows[a];
                if (!r.Box.IsKeyboardFocused) r.Box.Text = a.Text;
                r.Box.Foreground = a.On ? Ui.Text : Ui.TextSecondary;
                r.Track.Background = a.On ? Accent : Ui.ControlHover;
                Ui.Animate(r.Knob, TranslateTransform.XProperty, a.On ? 18 : 0, 180);
                r.Hint.Text = a.On ? InText(a.Next - DateTime.Now) : "";
            }
            chimeBell.Foreground = ClockService.Chime ? Ui.Text : MutedRed;
            chimeSlash.Visibility = ClockService.Chime ? Visibility.Collapsed : Visibility.Visible;
            chime.ToolTip = ClockService.Chime ? "Chime is on: a sound plays when a timer ends or an alarm goes off" : "Chime is off";
        }

        FrameworkElement BuildAlarmRow(AlarmEntry a)
        {
            AlarmRow r = new AlarmRow();
            Grid g = new Grid { Height = 48, Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // The time is the text box: click and type (24-hour), then Enter. That switches it on.
            TextBox box = SettingsView.Field();
            box.Background = Brushes.Transparent;
            box.FontSize = 28;
            box.FontWeight = FontWeights.Light;
            box.Height = 40;
            box.Width = 92;
            box.Padding = new Thickness(-2, 0, 0, 0);
            box.MaxLength = 5;
            box.ToolTip = "Alarm time, 24-hour: click, type (e.g. 7:30) and press Enter";
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { CommitAlarm(a, box); Keyboard.ClearFocus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { box.Text = a.Text; Keyboard.ClearFocus(); e.Handled = true; }
            };
            box.LostKeyboardFocus += delegate { if (box.Text != a.Text) CommitAlarm(a, box); };
            r.Box = box;
            g.Children.Add(box);

            r.Hint = Ui.Label("", 12, Ui.TextFaint);
            r.Hint.Margin = new Thickness(8, 4, 8, 0);
            Grid.SetColumn(r.Hint, 1);
            g.Children.Add(r.Hint);

            // Delete: a faint ×, shown while the row is hovered.
            Pressable del = new Pressable { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Delete alarm", Child = Ui.Glyph(Ui.GClose, 9, Ui.TextSecondary), Opacity = 0 };
            del.SetColors(Brushes.Transparent, Ui.ControlHover);
            del.Click += delegate { ClockService.RemoveAlarm(a); };
            g.MouseEnter += delegate { del.Opacity = 1; };
            g.MouseLeave += delegate { del.Opacity = 0; };
            Grid.SetColumn(del, 2);
            g.Children.Add(del);

            // iOS-style switch.
            r.Knob = new TranslateTransform();
            r.Track = new Border { Width = 46, Height = 28, CornerRadius = new CornerRadius(14), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Alarm on / off" };
            r.Track.Child = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Ui.Text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 0), RenderTransform = r.Knob };
            r.Track.MouseLeftButtonUp += (s, e) => { ClockService.SetAlarm(a, a.Minutes, !a.On); e.Handled = true; };
            System.Windows.Automation.AutomationProperties.SetName(r.Track, "Alarm on or off");
            Grid.SetColumn(r.Track, 3);
            g.Children.Add(r.Track);

            rows[a] = r;
            return g;
        }

        static void CommitAlarm(AlarmEntry a, TextBox box)
        {
            int m;
            if (ClockService.TryParseTime(box.Text, out m)) ClockService.SetAlarm(a, m, true); // a new time switches it on
            else box.Text = a.Text;
        }

        static string InText(TimeSpan t)
        {
            int mins = (int)Math.Ceiling(t.TotalMinutes);
            if (mins < 60) return "in " + Math.Max(1, mins) + " min";
            return "in " + mins / 60 + " h " + mins % 60 + " min";
        }

        // ================================================================ stopwatch

        TextBlock watchTime;
        bool watchHover;
        FrameworkElement watchPlay, watchPause, lapIcon, resetIcon;
        Pressable lapReset;
        StackPanel lapList;
        int shownLaps = -1;

        // A line arrow going right round a circle (lap), and an X (reset), 24x24.
        const string LapIconData = "M14.4,5.4 A7,7 0 1 1 9.6,5.4 M6.3,4.2 L9.6,5.4 L7.9,8.4";
        const string ResetIconData = "M6,6 L18,18 M18,6 L6,18";

        FrameworkElement BuildStopwatch()
        {
            DockPanel p = new DockPanel { LastChildFill = true };

            Grid top = new Grid { Height = 70 };
            DockPanel.SetDock(top, Dock.Top);
            // mm:ss; hover it to see hundredths too.
            watchTime = Ui.Label("00:00", 54, Ui.Text, FontWeights.Light);
            watchTime.Margin = new Thickness(-3, -10, 0, 0);
            watchTime.HorizontalAlignment = HorizontalAlignment.Left;
            watchTime.Background = Brushes.Transparent;
            watchTime.TextTrimming = TextTrimming.None;
            watchTime.MouseEnter += delegate { watchHover = true; RenderWatchTime(); UpdateFrame(); };
            watchTime.MouseLeave += delegate { watchHover = false; RenderWatchTime(); UpdateFrame(); };
            top.Children.Add(watchTime);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

            // Play/pause (amber) on the left, then lap while running / reset (red X) while paused.
            Grid pp = new Grid();
            watchPlay = Ui.FilledIcon(Geometry.Parse(Ui.IPlay), 22, Ui.Text);
            watchPlay.Margin = new Thickness(3, 0, 0, 0);
            watchPause = Ui.FilledIcon(Geometry.Parse(Ui.IPause), 20, Ui.Text);
            pp.Children.Add(watchPlay);
            pp.Children.Add(watchPause);
            Pressable play = CircleButton(Accent, pp, 52);
            play.ToolTip = "Start / pause";
            play.Margin = new Thickness(0, 0, 12, 0);
            play.Click += delegate { ClockService.StartStopWatch(); };
            System.Windows.Automation.AutomationProperties.SetName(play, "Start or pause stopwatch");
            buttons.Children.Add(play);

            Grid lr = new Grid();
            lapIcon = Ui.VectorIcon(null, LapIconData, 22, Ui.Text);
            resetIcon = Ui.VectorIcon(null, ResetIconData, 22, ResetRed);
            lr.Children.Add(lapIcon);
            lr.Children.Add(resetIcon);
            lapReset = CircleButton(GreyRing, lr, 52);
            lapReset.Click += delegate { if (ClockService.WatchRunning) ClockService.Lap(); else ClockService.ResetStopwatch(); };
            buttons.Children.Add(lapReset);
            top.Children.Add(buttons);
            p.Children.Add(top);

            lapList = new StackPanel();
            p.Children.Add(new ScrollViewer { Content = lapList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(0, 6, 0, 0) });
            return p;
        }

        /// <summary>A round button filled with a colour (no border) around an icon; dims slightly on hover/press.</summary>
        static Pressable CircleButton(Brush fill, FrameworkElement icon, double size)
        {
            Pressable b = new Pressable { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Flat = true, Child = icon };
            b.SetColors(fill, fill); // after Flat, which clears the background
            return b;
        }

        void RenderStopwatchState()
        {
            bool running = ClockService.WatchRunning, started = ClockService.Elapsed > TimeSpan.Zero;
            watchPlay.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            watchPause.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            lapIcon.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            resetIcon.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            lapReset.IsEnabled = running || started;
            lapReset.ToolTip = running ? "Lap" : "Reset";
            System.Windows.Automation.AutomationProperties.SetName(lapReset, running ? "Lap" : "Reset");
            RenderWatchTime();

            if (shownLaps != ClockService.Laps.Count)
            {
                shownLaps = ClockService.Laps.Count;
                lapList.Children.Clear();
                // Newest first, like iOS.
                for (int i = ClockService.Laps.Count - 1; i >= 0; i--)
                {
                    Grid row = new Grid { Height = 30 };
                    row.Children.Add(Ui.Label("Lap " + (i + 1), 13, Ui.Text));
                    TextBlock t = Ui.Label(ClockService.FormatWatch(ClockService.Laps[i], false), 13, Ui.Text);
                    t.HorizontalAlignment = HorizontalAlignment.Right;
                    t.ToolTip = ClockService.FormatWatch(ClockService.Laps[i], true);
                    row.Children.Add(t);
                    lapList.Children.Add(new Border { Height = 1, Background = Ui.Divider });
                    lapList.Children.Add(row);
                }
            }
        }

        void RenderWatchTime()
        {
            string t = ClockService.FormatWatch(ClockService.Elapsed, watchHover);
            if (watchTime.Text != t) watchTime.Text = t;
        }

        // ================================================================ helpers

        static Pressable Pill(string label)
        {
            return new Pressable { Height = 30, MinWidth = 44, CornerRadius = new CornerRadius(15), Padding = new Thickness(10, 0, 10, 0), Child = new TextBlock { Text = label, FontFamily = Ui.TextFont, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };
        }

        static Border Rounded(FrameworkElement field, Thickness margin)
        {
            return new Border { CornerRadius = new CornerRadius(10), Background = Ui.Control, Child = field, ClipToBounds = true, Margin = margin };
        }

        static Grid WithPlaceholder(TextBox box, string hint)
        {
            box.Background = Brushes.Transparent;
            Grid g = new Grid();
            g.Children.Add(box);
            TextBlock h = Ui.Label(hint, 12, Ui.TextFaint);
            h.HorizontalAlignment = HorizontalAlignment.Center;
            h.IsHitTestVisible = false;
            g.Children.Add(h);
            box.TextChanged += delegate { h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            return g;
        }
    }
}
