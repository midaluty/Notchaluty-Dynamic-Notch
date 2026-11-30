using System;
using System.Windows;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Now playing, laid out like iOS's expanded Dynamic Island music player, directly on the
    /// notch's black panel.
    ///
    ///   [cover]  Title                         |||||   (live audio bars)
    ///            Artist
    ///   1:04  ━━━━━━━━━━──────────────────  −2:17
    ///   shuffle     ⏪      ⏸      ⏩      lyrics
    ///
    /// The controls sit in five equal columns, as in the reference: shuffle takes the star's place,
    /// and the lyrics button takes the AirPlay/cast column on the right. The lyrics button only
    /// shows when the song has lyrics (see Services\Lyrics); it widens the panel and shows them to
    /// the right of the player, following the song. With nothing playing, the same
    /// layout stays put with placeholder text and disabled controls, so the panel doesn't jump.
    /// Data comes from Windows' media sessions (see Services\Media).
    /// </summary>
    public sealed class MusicTab : PanelTab
    {
        public override string Title { get { return "Music"; } }
        public override string Glyph { get { return Ui.GMusic; } }
        public override System.Windows.Media.Geometry Icon { get { return Ui.TabMusic; } }

        // ---- lyrics, to the right of the player
        const double LyricsWidth = 300, LyricsGap = 22;
        const string LyricsIconStroke = "M6,4 H18 A3,3 0 0 1 21,7 V14 A3,3 0 0 1 18,17 H11 L7,20.5 V17 H6 A3,3 0 0 1 3,14 V7 A3,3 0 0 1 6,4 Z";
        const string LyricsIconFill = "M8,8.3 H10.6 V10.9 L9.4,13.4 H8.3 L9.1,10.9 H8 Z M13.2,8.3 H15.8 V10.9 L14.6,13.4 H13.5 L14.3,10.9 H13.2 Z";
        static readonly Brush LyricDim = Ui.Frozen(Color.FromArgb(95, 255, 255, 255));

        /// <summary>
        /// True: the lyrics open beside the player in this view (the Music tab). False: the button
        /// opens the Music tab with its lyrics showing (Home's small copy of the player).
        /// </summary>
        public bool LyricsInline = true;
        bool lyricsOpen, visible;
        Grid layout;
        Border card, lyricsPane, lyricsDot;
        Pressable lyricsButton;
        StackPanel lyricLines;
        readonly TranslateTransform lyricShift = new TranslateTransform();
        TextBlock lyricsStatus;
        readonly List<TextBlock> lineBlocks = new List<TextBlock>();
        List<Lyrics.Line> shownLines;
        int currentLine = -2;
        double manualOffset;               // mouse-wheel scrolling of the lyrics
        DateTime manualUntil;              // synced lyrics follow the song again after this
        // Wakes when the next line starts (not on a fixed beat), and not at all while paused.
        readonly DispatcherTimer lyricsTick = new DispatcherTimer();

        public override double PreferredWidth
        {
            get { return lyricsOpen && LyricsInline && Host != null ? Host.StandardPanelWidth + LyricsGap + LyricsWidth : 0; }
        }

        public override double MaxPreferredWidth
        {
            get { return LyricsInline && Host != null ? Host.WidestStandardPanelWidth + LyricsGap + LyricsWidth : 0; }
        }

        static readonly Brush TrackBrush = Ui.Frozen(Color.FromArgb(64, 255, 255, 255));
        static readonly Brush FillBrush = Ui.Frozen(Color.FromArgb(150, 255, 255, 255));
        const string Minus = "−"; // a real minus sign, as iOS uses

        Border cover;
        TextBlock coverGlyph, title, artist, elapsed, remaining;
        SlimSlider progress;
        AudioBars bars;

        Pressable shuffle, previous, playPause, next;
        Border shuffleDot;
        bool shownPlaying;
        // Wakes when the shown second changes (about once a second), and not at all while paused.
        readonly DispatcherTimer tick = new DispatcherTimer();

        // Layout options, set before Build (the Home tab's copy uses a bigger cover and controls, and
        // more room above the progress bar; the Music tab keeps these defaults).
        public double CoverSize = 78, ControlScale = 1, ProgressGap = 18, ControlsGap = 6;

        public override FrameworkElement Build()
        {
            // No card or outline: the content sits directly on the notch's black panel.
            card = new Border { Padding = new Thickness(0, 4, 0, 0) };
            StackPanel np = new StackPanel();
            card.Child = np;

            // ---- cover | title / artist | bars
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            coverGlyph = Ui.Glyph(Ui.GMusic, 24 * CoverSize / 78, Ui.TextFaint);
            cover = new Border { Width = CoverSize, Height = CoverSize, CornerRadius = new CornerRadius(13 * CoverSize / 78), Background = Ui.Control, Child = coverGlyph, ClipToBounds = true };
            top.Children.Add(cover);

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(19, 0, 14, 0) };
            title = Ui.Label("", 18, Ui.Text, FontWeights.SemiBold);
            artist = Ui.Label("", 16, Ui.TextSecondary);
            artist.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(title);
            text.Children.Add(artist);
            Grid.SetColumn(text, 1);
            top.Children.Add(text);

            bars = new AudioBars(6, 26, 26) { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85, ToolTip = "Live audio level" };
            Grid.SetColumn(bars, 2);
            top.Children.Add(bars);
            np.Children.Add(top);

            // ---- 1:04 ━━━━━━──────── −2:17
            Grid line = new Grid { Margin = new Thickness(0, ProgressGap, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            elapsed = Ui.Label("--:--", 13, Ui.TextSecondary);
            line.Children.Add(elapsed);
            progress = new SlimSlider();
            progress.UseMinimalStyle(7, TrackBrush, FillBrush);
            progress.ValueChanged += delegate
            {
                if (!progress.UserChanging && Media.CanSeek && Media.Duration > TimeSpan.Zero)
                {
                    Media.Seek(TimeSpan.FromTicks((long)(Media.Duration.Ticks * progress.Value / 100)));
                    UpdateProgress(); // re-time the next update from the new position
                }
                else if (progress.UserChanging && Media.Duration > TimeSpan.Zero)
                {
                    TimeSpan at = TimeSpan.FromTicks((long)(Media.Duration.Ticks * progress.Value / 100));
                    elapsed.Text = Format(at);
                    remaining.Text = Minus + Format(Media.Duration - at);
                }
            };
            Grid.SetColumn(progress, 1);
            line.Children.Add(progress);
            remaining = Ui.Label("--:--", 13, Ui.TextSecondary);
            remaining.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(remaining, 2);
            line.Children.Add(remaining);
            np.Children.Add(line);

            // ---- shuffle | ⏪ | ⏸ | ⏩ | (empty)
            Grid controls = new Grid { Margin = new Thickness(0, ControlsGap, 0, 0) };
            double k = ControlScale;
            for (int i = 0; i < 5; i++) controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            shuffleDot = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 24 * ControlScale + 8, 0, 0), Visibility = Visibility.Hidden }; // just under the icon (a centred element moves down by half its top margin)
            Grid shuffleContent = new Grid();
            shuffleContent.Children.Add(Ui.VectorIcon(null, Ui.IShuffleLines, 24 * k, Ui.Text));
            shuffleContent.Children.Add(shuffleDot);
            shuffle = Control(shuffleContent, 52 * k, "Shuffle");
            previous = Control(Ui.VectorIcon(Ui.IRewind, null, 34 * k, Ui.Text), 60 * k, "Previous");
            playPause = Control(Ui.VectorIcon(Ui.IPlay, null, 38 * k, Ui.Text), 60 * k, "Play / pause");
            next = Control(Ui.VectorIcon(Ui.IForward, null, 34 * k, Ui.Text), 60 * k, "Next");
            foreach (Pressable b in new[] { shuffle, previous, playPause, next }) b.Height = 52 * k;
            Grid.SetColumn(previous, 1);
            Grid.SetColumn(playPause, 2);
            Grid.SetColumn(next, 3);
            shuffle.Click += delegate { Media.ToggleShuffle(); };
            previous.Click += delegate { Media.Previous(); };
            playPause.Click += delegate { Media.PlayPause(); };
            next.Click += delegate { Media.Next(); };
            foreach (Pressable b in new[] { shuffle, previous, playPause, next }) controls.Children.Add(b);

            // Lyrics: only shown when the song has them (a dot under it while they're open).
            lyricsDot = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 24 * ControlScale + 8, 0, 0), Visibility = Visibility.Hidden };
            Grid lyricsContent = new Grid();
            lyricsContent.Children.Add(Ui.VectorIcon(LyricsIconFill, LyricsIconStroke, 23 * k, Ui.Text));
            lyricsContent.Children.Add(lyricsDot);
            lyricsButton = Control(lyricsContent, 52 * k, "Lyrics");
            lyricsButton.Height = 52 * k;
            lyricsButton.Visibility = Visibility.Hidden;
            lyricsButton.Click += delegate
            {
                if (!LyricsInline) { if (Host != null) Host.OpenMusicLyrics(); return; }
                SetLyricsOpen(!lyricsOpen);
            };
            Grid.SetColumn(lyricsButton, 4);
            controls.Children.Add(lyricsButton);
            np.Children.Add(controls);

            // Player on the left; the lyrics column (collapsed until opened) on the right.
            layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            layout.Children.Add(card);
            if (LyricsInline)
            {
                BuildLyricsPane();
                Grid.SetColumn(lyricsPane, 2);
                layout.Children.Add(lyricsPane);
                card.SizeChanged += delegate { lyricsPane.Height = card.ActualHeight; Follow(false); };
            }

            Media.Changed += delegate { Update(); };
            Lyrics.Changed += delegate { UpdateLyrics(); };
            tick.Tick += delegate { UpdateProgress(); };
            lyricsTick.Tick += delegate { Follow(true); UpdateLyricsTick(); };
            Update();
            ApplyLyricsLayout();
            UpdateLyrics();
            return layout;
        }

        public override void OnShown() { visible = true; Update(); bars.Live = true; UpdateLyricsTick(); }
        public override void OnHidden() { visible = false; tick.Stop(); lyricsTick.Stop(); bars.Live = false; }

        // ---------------------------------------------------------------- lyrics

        /// <summary>Opens or closes the lyrics beside the player; the panel widens or narrows to fit.</summary>
        public void SetLyricsOpen(bool open)
        {
            if (lyricsOpen == open) return;
            lyricsOpen = open;
            if (layout == null) return; // not built yet: Build applies it
            ApplyLyricsLayout();
            if (Host != null) Host.TabWidthChanged(this);
            if (open)
            {
                lyricsPane.Opacity = 0;
                Ui.Animate(lyricsPane, UIElement.OpacityProperty, 1, 260);
                manualOffset = 0;
                currentLine = -2;
                cover.Dispatcher.BeginInvoke(new Action(() => Follow(false)), DispatcherPriority.Loaded);
            }
        }

        void ApplyLyricsLayout()
        {
            bool open = lyricsOpen && LyricsInline;
            layout.ColumnDefinitions[1].Width = new GridLength(open ? LyricsGap : 0);
            layout.ColumnDefinitions[2].Width = new GridLength(open ? LyricsWidth : 0);
            if (lyricsPane != null) lyricsPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            lyricsDot.Visibility = open ? Visibility.Visible : Visibility.Hidden;
            lyricsButton.ToolTip = open ? "Hide lyrics" : "Lyrics";
            UpdateLyricsButton();
            UpdateLyricsTick();
        }

        void BuildLyricsPane()
        {
            // In a Canvas, so the list keeps its full height: in the Grid it was measured (and cut
            // off) at the pane's height, so scrolling stopped after the first few lines.
            lyricLines = new StackPanel { RenderTransform = lyricShift, Width = LyricsWidth };
            lyricsStatus = Ui.Label("", 13, Ui.TextFaint);
            lyricsStatus.HorizontalAlignment = HorizontalAlignment.Left;
            lyricsStatus.VerticalAlignment = VerticalAlignment.Center;
            Grid inner = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
            Canvas lineHost = new Canvas();
            lineHost.Children.Add(lyricLines);
            inner.Children.Add(lineHost);
            inner.Children.Add(lyricsStatus);
            // Lines fade out towards the top and bottom edges. Absolute units: a relative mask would
            // stretch over the whole (mostly hidden) list of lines rather than the visible area.
            LinearGradientBrush mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 200) };
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.16));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.82));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            inner.OpacityMask = mask;
            inner.SizeChanged += delegate { mask.EndPoint = new Point(0, Math.Max(1, inner.ActualHeight)); };
            inner.MouseWheel += (s, e) =>
            {
                manualOffset -= e.Delta / 120.0 * 36;
                manualUntil = DateTime.Now.AddSeconds(4);
                Follow(true);
                e.Handled = true;
            };
            lyricsPane = new Border { Child = inner, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        }

        void UpdateLyricsButton()
        {
            if (lyricsButton == null) return;
            bool show = Media.HasSession && Lyrics.Enabled && (Lyrics.Available || (lyricsOpen && LyricsInline));
            lyricsButton.Visibility = show ? Visibility.Visible : Visibility.Hidden;
            // The setting was switched off (or the player closed) while they were open: close them.
            if (lyricsOpen && LyricsInline && (!Lyrics.Enabled || !Media.HasSession)) SetLyricsOpen(false);
        }

        /// <summary>Schedules the next lyrics step: when the next line starts (or the wheel's pause ends).</summary>
        void UpdateLyricsTick()
        {
            lyricsTick.Stop();
            if (!(visible && lyricsOpen && LyricsInline && Lyrics.Available && Lyrics.Synced && Media.Playing)) return;
            TimeSpan pos = Media.CurrentPosition;
            int next = Lyrics.LineAt(pos) + 1;
            double ms = next < Lyrics.Lines.Count ? (Lyrics.Lines[next].At - pos).TotalMilliseconds - Lyrics.LeadMs + 15 : 5000;
            if (DateTime.Now < manualUntil) ms = Math.Min(ms, (manualUntil - DateTime.Now).TotalMilliseconds + 15);
            lyricsTick.Interval = TimeSpan.FromMilliseconds(Math.Max(30, Math.Min(5000, ms)));
            lyricsTick.Start();
        }

        /// <summary>The song or its lyrics changed: rebuild the lines (or show why there are none).</summary>
        void UpdateLyrics()
        {
            if (layout == null) return;
            UpdateLyricsButton();
            UpdateLyricsTick();
            if (!LyricsInline) return;
            List<Lyrics.Line> lines = Lyrics.Available ? Lyrics.Lines : null;
            if (lines != shownLines)
            {
                shownLines = lines;
                lyricLines.Children.Clear();
                lineBlocks.Clear();
                if (lines != null)
                {
                    foreach (Lyrics.Line l in lines)
                    {
                        Lyrics.Line line = l;
                        // An empty synced line is an instrumental break (♪); in plain lyrics it's just a gap between verses.
                        bool gap = l.Text.Length == 0 && !Lyrics.Synced;
                        TextBlock t = Ui.Label(l.Text.Length > 0 ? l.Text : Lyrics.Synced ? "♪" : "", 15.5, Lyrics.Synced ? LyricDim : Ui.TextSecondary, FontWeights.SemiBold);
                        t.TextWrapping = TextWrapping.Wrap;
                        t.TextTrimming = TextTrimming.None;
                        t.Margin = new Thickness(0, 0, 4, gap ? 0 : 10);
                        if (gap) t.Height = 8;
                        if (Lyrics.Synced)
                        {
                            t.Cursor = Cursors.Hand;
                            t.MouseLeftButtonUp += (s, e) =>
                            {
                                if (!Media.CanSeek) return;
                                Media.Seek(line.At);
                                manualOffset = 0;
                                manualUntil = DateTime.MinValue;
                                e.Handled = true;
                            };
                        }
                        lineBlocks.Add(t);
                        lyricLines.Children.Add(t);
                    }
                }
                currentLine = -2;
                manualOffset = 0;
                lyricShift.BeginAnimation(TranslateTransform.YProperty, null);
                lyricShift.Y = 0;
            }
            switch (Lyrics.State)
            {
                case Lyrics.Status.Loading: lyricsStatus.Text = "Looking for lyrics…"; break;
                case Lyrics.Status.NotFound: lyricsStatus.Text = "No lyrics for this song"; break;
                case Lyrics.Status.Offline: lyricsStatus.Text = "Lyrics are offline"; break;
                default: lyricsStatus.Text = Media.HasSession ? "No lyrics" : "Nothing playing"; break;
            }
            lyricsStatus.Visibility = lines == null ? Visibility.Visible : Visibility.Collapsed;
            if (lyricsOpen) cover.Dispatcher.BeginInvoke(new Action(() => Follow(false)), DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Highlights the line being sung and scrolls so it sits a little above the middle. Plain
        /// lyrics (no times) start at the top and scroll with the mouse wheel; synced ones can be
        /// scrolled too, and follow the song again a few seconds later.
        /// </summary>
        void Follow(bool animate)
        {
            if (lyricsPane == null || !lyricsOpen || lineBlocks.Count == 0) return;
            double paneH = lyricsPane.ActualHeight, total = lyricLines.ActualHeight;
            if (paneH <= 0) return;
            bool synced = Lyrics.Synced && shownLines == Lyrics.Lines;
            double target, min, max;
            if (synced)
            {
                int i = Lyrics.LineAt(Media.CurrentPosition);
                if (i != currentLine)
                {
                    if (currentLine >= 0 && currentLine < lineBlocks.Count) lineBlocks[currentLine].Foreground = LyricDim;
                    if (i >= 0 && i < lineBlocks.Count) lineBlocks[i].Foreground = Ui.Text;
                    currentLine = i;
                }
                if (DateTime.Now > manualUntil) manualOffset = 0;
                TextBlock at = lineBlocks[Math.Max(0, Math.Min(lineBlocks.Count - 1, i))];
                double y = at.TranslatePoint(new Point(0, 0), lyricLines).Y;
                target = (i < 0 ? paneH * 0.3 : paneH * 0.4 - y - at.ActualHeight / 2) - manualOffset;
                max = paneH * 0.3;
                min = Math.Min(max, paneH * 0.55 - total);
            }
            else
            {
                target = 22 - manualOffset;
                max = 22;
                min = Math.Min(max, paneH - 22 - total);
            }
            double clamped = Math.Max(min, Math.Min(max, target));
            manualOffset += target - clamped; // the wheel stops at the first and last lines
            if (Math.Abs(lyricShift.Y - clamped) < 0.5) return;
            Ui.Animate(lyricShift, TranslateTransform.YProperty, clamped, animate ? 420 : 0);
        }

        void Update()
        {
            if (cover == null) return;
            bool has = Media.HasSession;

            if (!has)
            {
                // Same layout, placeholder content: nothing jumps when music starts or stops.
                title.Text = "Not playing";
                title.ToolTip = null;
                artist.Text = "—";
                artist.ToolTip = null;
                cover.Background = Ui.Control;
                coverGlyph.Visibility = Visibility.Visible;
                SetPlayIcon(false);
                foreach (Pressable b in new[] { shuffle, previous, playPause, next }) b.IsEnabled = false;
                shuffleDot.Visibility = Visibility.Hidden;
                shuffle.ToolTip = "Shuffle";
                progress.IsEnabled = false;
                progress.SetPercent(0, false);
                elapsed.Text = "--:--";
                remaining.Text = "--:--";
                AudioBars.Evaluate();
                if (visible) Lyrics.Request(cover.Dispatcher);
                UpdateLyricsButton();
                return;
            }

            // Missing details are labelled rather than left blank.
            title.Text = Media.Title.Length > 0 ? Media.Title : "Unknown title";
            artist.Text = Media.Artist.Length > 0 ? Media.Artist : "Unknown artist";
            title.ToolTip = title.Text + (Media.PlayerName.Length > 0 ? "\nPlaying in " + Media.PlayerName : "");
            artist.ToolTip = artist.Text;
            if (Media.Cover != null)
            {
                cover.Background = new ImageBrush(Media.Cover) { Stretch = Stretch.UniformToFill };
                coverGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                cover.Background = Ui.Control;
                coverGlyph.Visibility = Visibility.Visible;
            }

            SetPlayIcon(Media.Playing);
            playPause.IsEnabled = Media.CanPlayPause;
            previous.IsEnabled = Media.CanPrevious;
            next.IsEnabled = Media.CanNext;
            shuffle.IsEnabled = Media.CanShuffle;
            // A small dot under the icon while shuffle is on.
            shuffleDot.Visibility = Media.CanShuffle && Media.ShuffleOn ? Visibility.Visible : Visibility.Hidden;
            shuffle.ToolTip = !Media.CanShuffle ? "Shuffle isn't available in this player" : Media.ShuffleOn ? "Shuffle: on" : "Shuffle: off";
            progress.IsEnabled = Media.CanSeek && Media.Duration > TimeSpan.Zero;
            AudioBars.Evaluate();
            UpdateProgress();
            if (visible) Lyrics.Request(cover.Dispatcher);
            UpdateLyricsButton();
            UpdateLyricsTick(); // played, paused or seeked: re-time the next line
        }

        void SetPlayIcon(bool playing)
        {
            if (shownPlaying == playing && playPause.Tag != null) return;
            shownPlaying = playing;
            playPause.Tag = true;
            playPause.Child = Ui.VectorIcon(playing ? Ui.IPause : Ui.IPlay, null, 38 * ControlScale, Ui.Text);
        }

        void UpdateProgress()
        {
            tick.Stop();
            if (!Media.HasSession || progress.UserChanging) return;
            TimeSpan d = Media.Duration, p = Media.CurrentPosition;
            // Next update just after the shown second changes; none while paused (play/seek calls this again).
            if (visible && Media.Playing)
            {
                tick.Interval = TimeSpan.FromMilliseconds(1000 - p.Milliseconds + 15);
                tick.Start();
            }
            if (d > TimeSpan.Zero)
            {
                if (p > d) p = d;
                progress.SetPercent(100.0 * p.Ticks / d.Ticks, false);
                elapsed.Text = Format(p);
                remaining.Text = Minus + Format(d - p);
                remaining.ToolTip = "Length " + Format(d);
            }
            else
            {
                // The player doesn't report a timeline (common for some web players).
                progress.SetPercent(0, false);
                elapsed.Text = p > TimeSpan.Zero ? Format(p) : "--:--";
                remaining.Text = "--:--";
                remaining.ToolTip = "This player doesn't report the track length";
            }
        }

        static string Format(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                     : string.Format("{0}:{1:00}", (int)t.TotalMinutes, t.Seconds);
        }

        /// <summary>A borderless icon button, centred in its column: just the icon, no circle.</summary>
        static Pressable Control(FrameworkElement icon, double width, string tooltip)
        {
            return new Pressable
            {
                Width = width,
                Height = 52,
                ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = icon,
                Flat = true
            };
        }
    }
}
