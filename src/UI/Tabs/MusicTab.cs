using System;
using System.Windows;
using System.Windows.Controls;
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
    ///   shuffle     ⏪      ⏸      ⏩      (empty)
    ///
    /// The controls sit in five equal columns, as in the reference: shuffle takes the star's place,
    /// and the AirPlay/cast column on the right is left empty. With nothing playing, the same
    /// layout stays put with placeholder text and disabled controls, so the panel doesn't jump.
    /// Data comes from Windows' media sessions (see Services\Media).
    /// </summary>
    public sealed class MusicTab : PanelTab
    {
        public override string Title { get { return "Music"; } }
        public override string Glyph { get { return Ui.GMusic; } }
        public override System.Windows.Media.Geometry Icon { get { return Ui.TabMusic; } }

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
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        // Layout options, set before Build (the Home tab's copy uses a bigger cover and controls, and
        // more room above the progress bar; the Music tab keeps these defaults).
        public double CoverSize = 78, ControlScale = 1, ProgressGap = 18, ControlsGap = 6;

        public override FrameworkElement Build()
        {
            // No card or outline: the content sits directly on the notch's black panel.
            Border card = new Border { Padding = new Thickness(0, 4, 0, 0) };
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
                    Media.Seek(TimeSpan.FromTicks((long)(Media.Duration.Ticks * progress.Value / 100)));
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
            np.Children.Add(controls);

            Media.Changed += delegate { Update(); };
            tick.Tick += delegate { UpdateProgress(); };
            Update();
            return card;
        }

        public override void OnShown() { Update(); tick.Start(); bars.Live = true; }
        public override void OnHidden() { tick.Stop(); bars.Live = false; }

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
            if (!Media.HasSession || progress.UserChanging) return;
            TimeSpan d = Media.Duration, p = Media.CurrentPosition;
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
