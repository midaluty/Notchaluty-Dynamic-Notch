using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// The tab the panel opens on, as wide as the Calendar tab.
    /// Left half: the music player, the Music tab's own layout scaled down as a whole (so positions
    /// and proportions are identical). Right half: two widget slots, one above the other. Hover a
    /// slot and its gear slides in at the bottom right, next to the widget's own +; the gear switches
    /// the slot between Quick reminders, the active Timer and AI Usage. Saved in notch.ini (HomeStore).
    /// </summary>
    public sealed class HomeTab : PanelTab
    {
        public override string Title { get { return "Home"; } }
        public override string Glyph { get { return ""; } }
        public override Geometry Icon { get { return Ui.TabHome; } }
        public override double PreferredWidth { get { return 580; } }

        const double HomeHeight = 190, Gap = 8;
        /// <summary>Room kept free on the right of each widget's content for its bottom-right buttons.</summary>
        internal const double ButtonGutter = 24;
        internal static readonly Brush Accent = Ui.Frozen(Color.FromRgb(0xFF, 0xA8, 0x0C));
        static readonly string[] WidgetNames = { "Quick reminders", "Timer", "AI Usage" };

        // The Music tab's layout with a bigger cover and more room above the progress bar.
        readonly MusicTab music = new MusicTab { CoverSize = 104, ProgressGap = 30, ControlsGap = 12 };
        readonly Border[] slotCards = new Border[2];
        readonly HomeWidgetView[] widgets = new HomeWidgetView[2];
        bool shown, menuOpen;

        public override FrameworkElement Build()
        {
            HomeStore.Load();
            Grid root = new Grid { Height = HomeHeight };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left half: the Music tab's own layout, built at its normal width and scaled to fit, in a
            // card that hugs it at the top; below it, without a frame, the pinned apps.
            Grid left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            music.Host = Host;
            music.LyricsInline = false; // its lyrics button opens the Music tab with the lyrics showing
            FrameworkElement player = music.Build();
            player.Width = 448;
            left.Children.Add(new Border
            {
                Background = Ui.Control, CornerRadius = new CornerRadius(18), Padding = new Thickness(12, 6, 12, 2),
                Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top, Child = player }
            });
            pinned = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 4, 2, 0) };
            Grid.SetRow(pinned, 1);
            left.Children.Add(pinned);
            root.Children.Add(left);
            RenderPinned();

            // Right half: the two widget slots, one above the other.
            Grid right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Gap) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(right, 2);
            for (int i = 0; i < 2; i++)
            {
                slotCards[i] = new Border { Background = Ui.Control, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6, 6, 5) };
                Grid.SetRow(slotCards[i], i * 2);
                right.Children.Add(slotCards[i]);
                int slot = i;
                slotCards[i].MouseEnter += delegate { ShowGear(slot, true); };
                slotCards[i].MouseLeave += delegate { if (!menuOpen) ShowGear(slot, false); };
                FillSlot(i);
            }
            root.Children.Add(right);

            HomeStore.Changed += delegate
            {
                // A widget was switched: rebuild whichever slot no longer shows its chosen widget.
                for (int i = 0; i < 2; i++) if (widgets[i] == null || widgets[i].Kind != HomeStore.Slots[i]) FillSlot(i);
            };
            return root;
        }

        // ---------------------------------------------------------------- pinned apps

        const int PinnedCount = 6;
        Grid pinned;
        readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The first six apps of the Apps tab, as icons in a row (no frame): click to open, hover
        /// for the name. Reordering or adding them is done in the Apps tab.
        /// </summary>
        void RenderPinned()
        {
            pinned.Children.Clear();
            List<AppsTab.AppEntry> apps = AppsTab.LoadList();
            if (apps.Count == 0)
            {
                TextBlock hint = Ui.Label("Pin apps by adding them in the Apps tab", 11.5, Ui.TextFaint);
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.Cursor = Cursors.Hand;
                hint.MouseLeftButtonUp += delegate { if (Host != null) Host.OpenTab(typeof(AppsTab)); };
                pinned.Children.Add(hint);
                return;
            }
            UniformGrid row = new UniformGrid { Columns = PinnedCount, Rows = 1 };
            for (int i = 0; i < apps.Count && i < PinnedCount; i++)
            {
                AppsTab.AppEntry a = apps[i];
                ImageSource icon;
                if (!iconCache.TryGetValue(a.Target, out icon))
                {
                    icon = Core.ShellApps.Exists(a.Target) ? Core.ShellApps.Icon(a.Target, 48) : null;
                    iconCache[a.Target] = icon;
                }
                FrameworkElement img = icon != null
                    ? (FrameworkElement)new Image { Source = icon, Width = 28, Height = 28, Stretch = Stretch.Uniform }
                    : Ui.Glyph("", 18, Ui.TextSecondary);
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Pressable p = new Pressable { Height = 34, Flat = true, Child = img, ToolTip = a.Name };
                System.Windows.Automation.AutomationProperties.SetName(p, a.Name);
                p.Click += delegate { AppsTab.OpenApp(a, Host); };
                row.Children.Add(p);
            }
            pinned.Children.Add(row);
        }

        public override void OnShown()
        {
            shown = true;
            RenderPinned(); // picks up changes made in the Apps tab
            music.OnShown();
            foreach (HomeWidgetView w in widgets) if (w != null) w.Shown();
        }

        public override void OnHidden()
        {
            shown = false;
            music.OnHidden();
            foreach (HomeWidgetView w in widgets) if (w != null) w.Hidden();
        }

        readonly Border[] gearSlots = new Border[2];

        void FillSlot(int i)
        {
            if (widgets[i] != null) widgets[i].Hidden();
            HomeWidgetView w;
            switch (HomeStore.Slots[i])
            {
                case HomeWidget.Timer: w = new TimerWidget(); break;
                case HomeWidget.AiUsage: w = new AiUsageWidget(); break;
                default: w = new RemindersWidget(); break;
            }
            widgets[i] = w;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(string.IsNullOrEmpty(w.Title) ? 0 : 18) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header: the widget's title (and icon) on the left, its own extra (e.g. the date) on the right.
            Grid head = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            StackPanel title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement icon = w.TitleIcon();
            if (icon != null) { icon.Margin = new Thickness(0, 0, 5, 0); title.Children.Add(icon); }
            title.Children.Add(Ui.Label(w.Title, 12.5, w.TitleBrush, FontWeights.SemiBold));
            head.Children.Add(title);
            FrameworkElement extra = w.HeaderRight();
            if (extra != null) { extra.HorizontalAlignment = HorizontalAlignment.Right; extra.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(extra); }
            g.Children.Add(head);

            FrameworkElement body = w.Build();
            body.Margin = new Thickness(0, 2, ButtonGutter, 0);
            Grid.SetRow(body, 1);
            g.Children.Add(body);

            // Bottom right: the widget's own buttons (e.g. +), then the gear. The gear's slot is 0 wide
            // until the pointer is over the widget, so the + rests in the corner and slides left as
            // the gear opens up beside it.
            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (FrameworkElement a in w.Actions()) actions.Children.Add(a);
            Pressable gear = SmallButton(Ui.FilledIcon(Ui.TabSettings, 12, Ui.TextSecondary), "Change widget");
            gear.Opacity = 0;
            gear.HorizontalAlignment = HorizontalAlignment.Right;
            int slot = i;
            gear.Click += delegate { ShowWidgetMenu(gear, slot); };
            gearSlots[i] = new Border { Width = 0, ClipToBounds = true, Child = gear };
            actions.Children.Add(gearSlots[i]);
            Grid.SetRowSpan(actions, 2);
            g.Children.Add(actions);

            slotCards[i].Child = g;
            if (slotCards[i].IsMouseOver) ShowGear(i, true);
            if (shown) w.Shown();
        }

        void ShowWidgetMenu(UIElement target, int slot)
        {
            List<MenuEntry> items = new List<MenuEntry>();
            for (int k = 0; k < 3; k++)
            {
                HomeWidget kind = (HomeWidget)k;
                items.Add(new MenuEntry
                {
                    Label = WidgetNames[k], Checked = HomeStore.Slots[slot] == kind,
                    Action = delegate { if (HomeStore.Slots[slot] != kind) HomeStore.SetSlot(slot, kind); }
                });
            }
            menuOpen = true;
            Popup p = Menu.Show(target, items);
            p.Closed += delegate { menuOpen = false; for (int k = 0; k < 2; k++) if (!slotCards[k].IsMouseOver) ShowGear(k, false); };
        }

        /// <summary>Opens (or closes) the gear's slot, sliding the + aside, and fades the gear in (or out).</summary>
        void ShowGear(int slot, bool show)
        {
            Border s = gearSlots[slot];
            if (s == null) return;
            Ui.Animate(s, FrameworkElement.WidthProperty, show ? 24 : 0, 200);
            Ui.Animate(s.Child, UIElement.OpacityProperty, show ? 1 : 0, show ? 220 : 120);
        }

        /// <summary>A small round icon button for widgets.</summary>
        internal static Pressable SmallButton(FrameworkElement icon, string tooltip)
        {
            Pressable b = new Pressable { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Child = icon, ToolTip = tooltip, Margin = new Thickness(2, 0, 0, 0) };
            b.SetColors(Brushes.Transparent, Ui.ControlHover);
            System.Windows.Automation.AutomationProperties.SetName(b, tooltip);
            return b;
        }

        internal static FrameworkElement Plus(double size) { return Ui.VectorIcon(null, "M12,5 V19 M5,12 H19", size, Ui.TextSecondary); }
    }

    // ==================================================================== small dark menu

    internal sealed class MenuEntry
    {
        public string Label;
        public bool Checked;
        public Action Action;
    }

    /// <summary>A small dark rounded menu at the pointer (closes when you click elsewhere).</summary>
    internal static class Menu
    {
        public static Popup Show(UIElement target, List<MenuEntry> items)
        {
            StackPanel list = new StackPanel();
            Popup popup = new Popup
            {
                Placement = PlacementMode.MousePoint, PlacementTarget = target, StaysOpen = false, AllowsTransparency = true,
                PopupAnimation = Ui.ReduceMotion ? PopupAnimation.None : PopupAnimation.Fade,
                Child = new Border
                {
                    Background = Ui.Frozen(Color.FromRgb(28, 28, 30)), BorderBrush = Ui.Divider, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(4), Child = list, MinWidth = 160
                }
            };
            foreach (MenuEntry e in items)
            {
                MenuEntry entry = e;
                Grid row = new Grid();
                Brush fg = Ui.Text;
                row.Children.Add(Ui.Label(e.Label, 12.5, fg, FontWeights.SemiBold));
                if (e.Checked)
                {
                    FrameworkElement tick = Ui.VectorIcon(null, "M5,12.5 L10,17 L19,7", 12, Ui.Text);
                    tick.HorizontalAlignment = HorizontalAlignment.Right;
                    row.Children.Add(tick);
                }
                Pressable b = new Pressable { Height = 30, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 10, 0), Child = row };
                b.SetColors(Brushes.Transparent, Ui.ControlHover);
                b.Click += delegate { popup.IsOpen = false; if (entry.Action != null) entry.Action(); };
                list.Children.Add(b);
            }
            popup.IsOpen = true;
            return popup;
        }
    }

    // ==================================================================== widgets

    internal abstract class HomeWidgetView
    {
        public abstract HomeWidget Kind { get; }
        public abstract string Title { get; }
        public virtual Brush TitleBrush { get { return Ui.TextSecondary; } }
        public virtual FrameworkElement TitleIcon() { return null; }
        /// <summary>Something for the header's right side (e.g. the date), or null.</summary>
        public virtual FrameworkElement HeaderRight() { return null; }
        /// <summary>Buttons for the bottom-right corner (e.g. +).</summary>
        public virtual IEnumerable<FrameworkElement> Actions() { return new FrameworkElement[0]; }
        public abstract FrameworkElement Build();
        public virtual void Shown() { }
        public virtual void Hidden() { }

        protected static TextBlock Faint(string text)
        {
            TextBlock t = Ui.Label(text, 12, Ui.TextFaint);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.IsHitTestVisible = false;
            return t;
        }
    }

    // -------------------------------------------------------------------- 1. quick reminders

    internal sealed class RemindersWidget : HomeWidgetView
    {
        public override HomeWidget Kind { get { return HomeWidget.Reminders; } }
        public override string Title { get { return "Reminders"; } }
        static readonly Brush Blue = Ui.Frozen(Color.FromRgb(0x02, 0x7D, 0xFA));
        public override Brush TitleBrush { get { return Ui.Text; } }

        StackPanel list;
        TextBlock empty, date;
        Grid addRow;
        TextBox addBox;

        public override FrameworkElement TitleIcon()
        {
            // A small checklist: two ticked circles beside lines.
            return Ui.VectorIcon(null, "M3.5,7 L5,8.5 L8,5.5 M11,7 H20.5 M3.5,15.5 L5,17 L8,14 M11,15.5 H20.5", 13, Ui.Text);
        }

        public override FrameworkElement HeaderRight()
        {
            date = Ui.Label("", 11.5, Blue, FontWeights.SemiBold);
            UpdateDate();
            return date;
        }

        void UpdateDate() { if (date != null) date.Text = DateTime.Today.ToString("MMM d", CultureInfo.InvariantCulture).ToUpperInvariant(); } // NOV 29

        public override IEnumerable<FrameworkElement> Actions()
        {
            Pressable add = HomeTab.SmallButton(HomeTab.Plus(11), "Add a reminder");
            add.Click += delegate { StartAdding(); };
            return new FrameworkElement[] { add };
        }

        public override void Shown() { UpdateDate(); }

        public override FrameworkElement Build()
        {
            Grid g = new Grid();
            StackPanel content = new StackPanel();

            // The add row (shown after +): an empty circle and a text box; Enter adds and keeps it open.
            addRow = new Grid { Height = 19, Visibility = Visibility.Collapsed };
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addRow.Children.Add(Circle(false));
            addBox = SettingsView.Field();
            addBox.Height = 19;
            addBox.FontSize = 12;
            addBox.Background = Brushes.Transparent;
            addBox.Padding = new Thickness(0);
            addBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { HomeStore.AddReminder(addBox.Text); addBox.Text = ""; Render(); e.Handled = true; }
                else if (e.Key == Key.Escape) { StopAdding(); e.Handled = true; }
            };
            addBox.LostKeyboardFocus += delegate
            {
                if (addBox.Text.Trim().Length > 0) { HomeStore.AddReminder(addBox.Text); addBox.Text = ""; Render(); }
                StopAdding();
            };
            Grid.SetColumn(addBox, 1);
            addRow.Children.Add(addBox);
            content.Children.Add(addRow);

            list = new StackPanel();
            content.Children.Add(list);
            g.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            empty = Faint("Nothing to remember");
            empty.HorizontalAlignment = HorizontalAlignment.Left;
            empty.VerticalAlignment = VerticalAlignment.Top;
            empty.Margin = new Thickness(0, 2, 0, 0);
            g.Children.Add(empty);
            Render();
            return g;
        }

        void StartAdding()
        {
            addRow.Visibility = Visibility.Visible;
            empty.Visibility = Visibility.Collapsed;
            addBox.Focus();
        }

        void StopAdding()
        {
            addRow.Visibility = Visibility.Collapsed;
            addBox.Text = "";
            Render();
        }

        void Render()
        {
            list.Children.Clear();
            foreach (ReminderItem r in HomeStore.Reminders) list.Children.Add(Row(r));
            empty.Visibility = HomeStore.Reminders.Count == 0 && addRow.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        }

        static Border Circle(bool done)
        {
            return new Border
            {
                Width = 13, Height = 13, CornerRadius = new CornerRadius(6.5), HorizontalAlignment = HorizontalAlignment.Left,
                BorderBrush = done ? Blue : Ui.TextSecondary, BorderThickness = new Thickness(1.3),
                Background = done ? Blue : Brushes.Transparent,
                Child = done ? Ui.VectorIcon(null, "M6,12.5 L10.2,16.5 L18,8", 9, Ui.Text) : null
            };
        }

        FrameworkElement Row(ReminderItem r)
        {
            Grid row = new Grid { Height = 19, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = r.Done ? "Done: click to un-tick" : "Click to tick off" };
            // The delete x follows the text (rather than sitting at the far right, where the + and gear are).
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Circle(r.Done));
            TextBlock t = Ui.Label(r.Text, 12, r.Done ? Ui.TextFaint : Ui.Text);
            t.MaxWidth = 165;
            if (r.Done) t.TextDecorations = TextDecorations.Strikethrough;
            Grid.SetColumn(t, 1);
            row.Children.Add(t);

            // Delete: a faint × while the row is hovered.
            Pressable del = new Pressable { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(4, 0, 0, 0), Child = Ui.Glyph(Ui.GClose, 7, Ui.TextSecondary), Opacity = 0, ToolTip = "Delete" };
            del.SetColors(Brushes.Transparent, Ui.ControlHover);
            del.Click += delegate { HomeStore.RemoveReminder(r); Render(); };
            Grid.SetColumn(del, 2);
            row.Children.Add(del);
            row.MouseEnter += delegate { del.Opacity = 1; };
            row.MouseLeave += delegate { del.Opacity = 0; };
            row.MouseLeftButtonUp += (s, e) => { if (!del.IsMouseOver) { HomeStore.ToggleReminder(r); Render(); } };
            return row;
        }
    }

    // -------------------------------------------------------------------- 2. timer (mini)

    internal sealed class TimerWidget : HomeWidgetView
    {
        public override HomeWidget Kind { get { return HomeWidget.Timer; } }
        public override string Title { get { return "Timer"; } }

        const double Ring = 36, Stroke = 3;
        Path arc;
        FrameworkElement playIcon, pauseIcon;
        TextBlock time, status;
        StackPanel presets;
        Pressable reset;
        readonly DispatcherTimer frame = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(200) };
        bool visible;
        static readonly Brush Track = Ui.Frozen(Color.FromArgb(0x40, 0xFF, 0xA8, 0x0C));

        public override FrameworkElement Build()
        {
            // [ring]  05:00         [5m][15m][25m]
            //         Ends 23:40
            Grid g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Ring) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid ring = new Grid { Width = Ring, Height = Ring };
            ring.Children.Add(new Ellipse { Stroke = Track, StrokeThickness = Stroke, Margin = new Thickness(Stroke / 2) });
            arc = new Path { Stroke = HomeTab.Accent, StrokeThickness = Stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            ring.Children.Add(arc);
            Grid icons = new Grid();
            playIcon = Ui.FilledIcon(Geometry.Parse(Ui.IPlay), 14, HomeTab.Accent); // the triangle's own shape already sits optically centred
            pauseIcon = Ui.FilledIcon(Geometry.Parse(Ui.IPause), 13, HomeTab.Accent);
            icons.Children.Add(playIcon);
            icons.Children.Add(pauseIcon);
            Pressable play = new Pressable { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Flat = true, Child = icons, ToolTip = "Start / pause", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            play.Click += delegate { ClockService.PlayPause(); };
            ring.Children.Add(play);
            g.Children.Add(ring);

            StackPanel mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(mid, 2);
            StackPanel top = new StackPanel { Orientation = Orientation.Horizontal };
            time = Ui.Label("", 20, Ui.Text, FontWeights.Light);
            top.Children.Add(time);
            reset = new Pressable { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(6, 2, 0, 0), Child = Ui.Glyph(Ui.GClose, 7, Ui.TextSecondary), ToolTip = "Reset" };
            reset.SetColors(Ui.ControlHover, Ui.ControlHover);
            reset.Click += delegate { ClockService.Reset(); };
            top.Children.Add(reset);
            mid.Children.Add(top);
            status = Ui.Label("", 10.5, Ui.TextFaint);
            mid.Children.Add(status);
            g.Children.Add(mid);

            presets = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (int m in new[] { 5, 15, 30 })
            {
                int minutes = m;
                Pressable p = new Pressable { Height = 19, CornerRadius = new CornerRadius(9.5), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(3, 0, 0, 0), ToolTip = "Start a " + m + " minute timer" };
                p.Child = new TextBlock { Text = m + "m", FontFamily = Ui.TextFont, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                p.SetColors(Ui.ControlHover, Ui.ControlHover);
                p.Click += delegate { ClockService.SetDuration(TimeSpan.FromMinutes(minutes)); ClockService.PlayPause(); };
                presets.Children.Add(p);
            }
            Grid.SetColumn(presets, 3);
            g.Children.Add(presets);

            frame.Tick += delegate { RenderTime(); if (ClockService.State != TimerState.Running) frame.Stop(); };
            ClockService.Changed += delegate { Render(); };
            Render();
            return g;
        }

        public override void Shown() { visible = true; Render(); }
        public override void Hidden() { visible = false; frame.Stop(); }

        void Render()
        {
            if (time == null) return;
            bool running = ClockService.State == TimerState.Running, idle = ClockService.State == TimerState.Idle;
            playIcon.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            pauseIcon.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            reset.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
            presets.Visibility = idle || ClockService.State == TimerState.Done ? Visibility.Visible : Visibility.Collapsed;
            status.Text = running ? "Ends " + Ui.Time(ClockService.EndsAt)
                : ClockService.State == TimerState.Paused ? "Paused" : ClockService.State == TimerState.Done ? "Done" : "";
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RenderTime();
            if (running && visible) { if (!frame.IsEnabled) frame.Start(); } else frame.Stop();
        }

        double shown = -1;

        void RenderTime()
        {
            string t = ClockService.Format(ClockService.Remaining);
            if (time.Text != t) time.Text = t;
            double f = ClockService.Fraction;
            if (Math.Abs(f - shown) < 0.001) return;
            shown = f;
            double r = (Ring - Stroke) / 2, c = Ring / 2;
            if (f >= 0.9999) { arc.Data = new EllipseGeometry(new Point(c, c), r, r); return; }
            if (f <= 0.0001) { arc.Data = Geometry.Empty; return; }
            double a = f * 2 * Math.PI;
            PathFigure fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false, IsFilled = false };
            fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
            PathGeometry pg = new PathGeometry();
            pg.Figures.Add(fig);
            pg.Freeze();
            arc.Data = pg;
        }
    }

    // -------------------------------------------------------------------- 3. AI Usage

    /// <summary>
    /// Claude above ChatGPT: each name on the left, and on the right one bar per usage limit,
    /// stacked: the limit's length ("5h", "Week", "Month") above the bar's left end and the share
    /// used to the bar's right. Synced by Services.AiUsage while this widget is on screen.
    /// </summary>
    internal sealed class AiUsageWidget : HomeWidgetView
    {
        public override HomeWidget Kind { get { return HomeWidget.AiUsage; } }
        public override string Title { get { return ""; } } // no title: the room goes to spacing Claude and ChatGPT apart

        static readonly Brush ClaudeColour = Ui.Frozen(Color.FromRgb(0xD9, 0x77, 0x57)), ChatGptColour = Ui.Frozen(Color.FromRgb(0x10, 0xA3, 0x7F));
        const double NameWidth = 78;
        readonly List<Action> updaters = new List<Action>();
        readonly DispatcherTimer sync = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        EventHandler changed;

        StackPanel rows;
        string shownRows;

        public override FrameworkElement Build()
        {
            rows = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            BuildRows();
            changed = delegate { foreach (Action a in updaters) a(); };
            AiUsage.Changed += changed;
            sync.Tick += delegate { AiUsage.Refresh(30); };
            return rows;
        }

        /// <summary>The rows for the AIs that are switched on in Settings > AI Usage.</summary>
        void BuildRows()
        {
            bool claude = Core.Settings.GetBool("AIUsage", "ShowClaude", false), gpt = Core.Settings.GetBool("AIUsage", "ShowChatGPT", false);
            string key = claude + "|" + gpt;
            if (key == shownRows) return;
            shownRows = key;
            rows.Children.Clear();
            updaters.Clear();
            if (claude) rows.Children.Add(Row(AiUsage.Claude, Ui.Logo(Ui.ClaudeSpark(), 11, Ui.Text), ClaudeColour));
            if (gpt)
            {
                FrameworkElement g = Row(AiUsage.ChatGpt, Ui.Logo(Ui.ChatGPTLogo, 10, Ui.Text, "GPT"), ChatGptColour);
                if (claude) g.Margin = new Thickness(0, 10, 0, 0);
                rows.Children.Add(g);
            }
            if (!claude && !gpt) rows.Children.Add(Faint("Off: turn on Claude or ChatGPT in Settings > AI Usage"));
        }

        public override void Shown()
        {
            BuildRows();
            sync.Interval = TimeSpan.FromMinutes(Math.Max(1, Core.Settings.GetInt("AIUsage", "RefreshMinutes", 2)));
            AiUsage.Refresh(60);
            sync.Start();
        }

        public override void Hidden() { sync.Stop(); }

        FrameworkElement Row(AiPlanUsage u, FrameworkElement logo, Brush colour)
        {
            Grid row = new Grid { Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            logo.Margin = new Thickness(0, 0, 5, 0);
            name.Children.Add(logo);
            name.Children.Add(Ui.Label(u.Name, 11.5, Ui.Text, FontWeights.SemiBold));
            row.Children.Add(name);

            StackPanel bars = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(bars, 1);
            row.Children.Add(bars);

            Action update = delegate
            {
                bars.Children.Clear();
                if (u.Problem != null)
                {
                    TextBlock t = Ui.Label(u.Problem, 10.5, Ui.TextFaint);
                    t.TextWrapping = TextWrapping.Wrap;
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    t.MaxHeight = 28;
                    bars.Children.Add(t);
                    row.ToolTip = u.Name + ": " + u.Problem;
                    return;
                }
                List<string> tip = new List<string> { u.Name };
                foreach (AiWindow w in u.Windows)
                {
                    bars.Children.Add(Bar(w, colour));
                    tip.Add(w.Label + ": " + Math.Round(w.Percent) + "% used" + (w.ResetsAt == DateTime.MinValue ? "" : ", resets " + When(w.ResetsAt)));
                }
                tip.Add("Updated " + Ui.Time(u.UpdatedAt));
                row.ToolTip = string.Join("\n", tip);
            };
            update();
            updaters.Add(update);
            return row;
        }

        /// <summary>"5h" above the bar's left end, the bar, and "21%" to its right.</summary>
        static FrameworkElement Bar(AiWindow w, Brush colour)
        {
            StackPanel p = new StackPanel();
            TextBlock label = Ui.Label(w.Label, 9, Ui.TextFaint, FontWeights.SemiBold);
            label.Height = 11;
            p.Children.Add(label);
            Grid row = new Grid { Height = 9 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            Grid track = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = Ui.ControlHover });
            double f = Math.Max(0, Math.Min(100, w.Percent)) / 100;
            Border fill = new Border { CornerRadius = new CornerRadius(2.5), Background = colour, HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(fill);
            track.SizeChanged += delegate { fill.Width = f <= 0 ? 0 : Math.Max(5, track.ActualWidth * f); };
            row.Children.Add(track);
            TextBlock pct = Ui.Label(Math.Round(w.Percent) + "%", 10.5, w.Percent >= 90 ? Ui.Warning : Ui.Text, FontWeights.SemiBold); // red when nearly used up
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(pct, 1);
            row.Children.Add(pct);
            p.Children.Add(row);
            return p;
        }

        static string When(DateTime at)
        {
            if (at.Date == DateTime.Today) return Ui.Time(at);
            if ((at - DateTime.Now).TotalDays < 7) return at.ToString("ddd ", CultureInfo.CurrentCulture) + Ui.Time(at);
            return at.ToString("d MMM", CultureInfo.CurrentCulture);
        }
    }
}
