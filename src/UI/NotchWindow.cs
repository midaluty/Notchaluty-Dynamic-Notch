using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Notch.Core;
using Notch.Services;

namespace Notch.UI
{
    /// <summary>
    /// The notch: one flat black surface attached to the top edge of the chosen screen, like a
    /// cutout. It morphs between three shapes:
    ///
    ///   Idle      compact (1/8 of the screen width), the time in the centre
    ///   Hover     wider: CPU  RAM   [time]   battery  weather, evenly spaced
    ///   Expanded  click: the same surface grows downward into the panel (tabs, quick actions,
    ///             settings) and resizes to fit the selected tab
    ///
    /// The time is drawn on its own layer, centred on the window, so no state change or
    /// animation can move it. The window is transparent outside the surface and Windows passes
    /// clicks through transparent pixels. Nothing animates or refreshes while idle except the
    /// clock, once a minute.
    /// </summary>
    public sealed class NotchWindow : Window
    {
        enum State { Idle, Hover, Expanded }
        State state = State.Idle;

        // Layout (device-independent pixels), recomputed for the screen in Reposition()
        double idleWidth = 200, hoverWidth = 460, panelWidth = 480, notchHeight = 34, offsetY = 0, maxPanelHeight = 560;
        double screenWidth = 1536;
        const double EdgeMargin = 12, Ear = 10, PanelPadding = 16;
        double roundness = 1; // notch.ini [Notch] Roundness, 0-100 %
        // Settings > Appearance: surface style (Black, Graphite, Glass), the thin edge highlight,
        // and whether the time shows while the notch is idle.
        string style = "Black";
        bool glassOn, edgeOn, idleClock = true;
        double PanelRadius { get { return Math.Round(26 * roundness); } }
        const int MorphMs = 380, FadeMs = 180;
        const double EdgeInset = 20, StatGap = 18; // hover row: distance from the notch's ends, and between items

        // The surface
        readonly Grid shape = new Grid();          // width animates; holds the ears and the body
        readonly Border body = new Border();       // the black surface; height animates
        readonly Path leftEar = new Path(), rightEar = new Path();
        // With the edge highlight on: the rim follows each ear's curve (the surface's own rim starts
        // below the ears), so the notch and its ears read as one shape.
        readonly Path leftEarRim = new Path(), rightEarRim = new Path();
        readonly Grid topRow = new Grid();
        readonly TextBlock timeText;               // on its own layer, always centred
        readonly Grid timeLayer = new Grid();

        // Auto-hide: on the desktop the notch stays visible; while an app is in front it slides up
        // out of view, and hovering the top edge where it sits drops it back down.
        readonly Grid island = new Grid();                       // the surface + the time; slides up when hidden
        readonly TranslateTransform islandShift = new TranslateTransform();
        readonly Border revealStrip = new Border();              // near-invisible strip at the top edge that catches the hover
        bool autoHide = true, hideInFullscreen = true, onDesktop = true, retracted, keepOnTop = true;
        readonly Grid hoverRow = new Grid();
        readonly Grid alertRow = new Grid();
        StackPanel statsLeft, statsRight;

        // Now playing in the notch: the cover on the left of the time and live audio bars on its
        // right. Idle, they sit near the ends of the notch; on hover they move into the gaps
        // between the stats and the time. Clicking either opens the Music tab.
        readonly Grid musicLayer = new Grid();
        readonly Border musicCover = new Border();
        readonly TextBlock musicCoverGlyph = Ui.Glyph(Ui.GMusic, 11, Ui.TextFaint);
        readonly TranslateTransform coverShift = new TranslateTransform(), barsShift = new TranslateTransform();
        readonly DispatcherTimer musicHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        AudioBars musicBars;
        bool showMusic;

        // Live activities (Settings > Live activities): a peek when the song changes, a running
        // timer or stopwatch where the audio bars sit, and the current lyric line in place of the
        // time while idle. The timer and lyrics keep the notch showing while auto-hide is on.
        bool songPeekOn = true, idleLyricsOn, timerInNotchOn = true;
        bool timerShowing, lyricsShowing, peekShowing;
        string lastSongKey = "";
        readonly DateTime startedAt = DateTime.UtcNow;
        static readonly Brush Amber = Ui.Frozen(Color.FromRgb(0xFF, 0xA8, 0x0C)); // as the Clock tab's timer
        readonly TextBlock activityText = Ui.Label("", 13, Amber, FontWeights.SemiBold);
        readonly TranslateTransform activityShift = new TranslateTransform();
        // The idle notch's lyric line: two lines that take turns, so the current one can fade up and
        // out while the next fades up and in. lyricHost shows or hides both (idle vs hover, alerts).
        readonly Grid lyricHost = new Grid();
        readonly TextBlock[] lyricLines = { Ui.Label("", 13, Ui.Text, FontWeights.SemiBold), Ui.Label("", 13, Ui.Text, FontWeights.SemiBold) };
        readonly TranslateTransform[] lyricShifts = { new TranslateTransform(), new TranslateTransform() };
        int lyricFront;
        string lyricShown = "";
        readonly DispatcherTimer activityTick = new DispatcherTimer();
        readonly DispatcherTimer lyricLineTick = new DispatcherTimer();
        StackPanel alertBell, alertPeek, alertLevel;
        // The volume / brightness indicator (Settings > Live activities): icon, slim bar, percent.
        bool levelShowing, levelReady;
        TextBlock levelGlyph, levelText;
        Border levelFill;
        const double LevelBarWidth = 96;
        static readonly TimeSpan LevelLength = TimeSpan.FromSeconds(1.6);
        bool levelOn = true;
        int lastVolume = -2;
        bool lastMuted;
        // Gestures: a single click on the cover or bars waits a moment in case it's a double-click.
        readonly DispatcherTimer musicClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        DateTime lastSkip;

        // Quick note (Settings > Notes > Quick note shortcut): the shortcut opens a one-line box in
        // the notch; Enter adds the line to "Quick notes.md" in the notes folder, Esc closes it.
        readonly Grid quickNoteRow = new Grid();
        TextBox quickNoteBox;
        bool quickNoteOpen;
        const int QuickNoteHotkey = 0x4E51;
        public const string DefaultQuickNoteShortcut = "Ctrl+Alt+N";

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint vk);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        Border peekCover;
        TextBlock peekGlyph, peekTitle, peekArtist;
        static readonly TimeSpan AlertLength = TimeSpan.FromSeconds(8), PeekLength = TimeSpan.FromSeconds(3.5);

        /// <summary>Something shows beside the time: the music, or a timer.</summary>
        bool SideSlots { get { return showMusic || timerShowing; } }

        // While the Music tab is open, the top row's cover and bars fade out (the tab shows them).
        Grid root;
        bool handedOff;

        /// <summary>True while a dialog of ours (e.g. the folder picker) is open, so losing focus doesn't close the panel.</summary>
        public bool KeepOpen;

        // Drag and drop: dragging files over the notch opens the Files tab; dropping saves them.
        // Only .exe files or shortcuts: the Apps tab opens instead, and dropping adds them there.
        readonly DispatcherTimer dragLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        bool openedByDrag;
        const double MusicSize = 22, MusicIdleExtra = 60, MusicHoverExtra = 80;
        TextBlock alertText;
        TextBlock cpuText, ramText, batteryText, weatherSymbol, weatherText;
        BatteryIcon batteryIcon;

        // Panel (inside the same surface, below the top row)
        readonly StackPanel panelBody = new StackPanel();
        readonly Grid contentHost = new Grid();
        readonly Canvas outgoing = new Canvas();   // the previous view fades out here without affecting size
        readonly Border message = new Border();
        readonly StackPanel tabButtons = new StackPanel { Orientation = Orientation.Horizontal };
        // One white circle behind the selected tab icon (or the gear); it slides between them.
        // A soft grey rounded square (not a circle) behind the selected tab; it slides between tabs.
        readonly Border tabIndicator = new Border { Width = TabButtonSize, Height = 34, CornerRadius = new CornerRadius(12), Background = Ui.Frozen(Ui.Pick(Color.FromRgb(58, 58, 62), Color.FromRgb(214, 214, 219))), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 0 };
        const double TabButtonSize = 34; // nine tabs plus three buttons fit the standard panel width
        static readonly Color IconGrey = Color.FromArgb(255, 130, 130, 136), IconHover = Ui.Pick(Color.FromRgb(200, 200, 205), Color.FromRgb(80, 80, 86)), IconSelected = Ui.Ink(255);
        readonly TranslateTransform tabIndicatorShift = new TranslateTransform();
        Grid header;
        Pressable selectedButton;
        PanelTab[] tabs;
        Pressable[] tabButtonList;
        FrameworkElement[] tabViews;
        int currentTab = 0;
        PanelTab shownTab;
        FrameworkElement currentView;
        SettingsView settingsView;
        Pressable settingsButton;

        // Timers
        readonly DispatcherTimer clockTimer = new DispatcherTimer();
        readonly DispatcherTimer statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        readonly DispatcherTimer alertTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        readonly DispatcherTimer collapseBodyTimer = new DispatcherTimer();
        readonly DispatcherTimer trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };

        IntPtr hwnd;
        IntPtr winEventHook;
        Native.WinEventProc winEventProc; // kept alive while hooked
        bool hiddenForFullscreen, repositioning;
        string timeFormat = "HH:mm";

        /// <summary>Bottom corner radius of the surface; animated between the notch and panel shapes.</summary>
        public static readonly DependencyProperty SurfaceRadiusProperty = DependencyProperty.Register(
            "SurfaceRadius", typeof(double), typeof(NotchWindow), new PropertyMetadata(14.0, (d, e) => ((NotchWindow)d).ApplyRadius()));

        public NotchWindow()
        {
            Title = "Notch";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            root = new Grid();
            Content = root;

            // ---- the surface ----
            shape.HorizontalAlignment = HorizontalAlignment.Center;
            shape.VerticalAlignment = VerticalAlignment.Top;
            shape.Cursor = Cursors.Arrow;
            // Ears: small concave fillets where the surface meets the screen edge, so it reads as
            // part of the edge rather than a floating pill.
            leftEar.Data = Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M0,0 L{0},0 L{0},{0} A{0},{0} 0 0 0 0,0 Z", Ear));
            leftEar.HorizontalAlignment = HorizontalAlignment.Left;
            leftEar.VerticalAlignment = VerticalAlignment.Top;
            leftEar.Margin = new Thickness(-Ear, 0, 0, 0);
            rightEar.Data = Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M0,0 L{0},0 A{0},{0} 0 0 0 0,{0} Z", Ear));
            rightEar.HorizontalAlignment = HorizontalAlignment.Right;
            rightEar.VerticalAlignment = VerticalAlignment.Top;
            rightEar.Margin = new Thickness(0, 0, -Ear, 0);
            shape.Children.Add(leftEar);
            shape.Children.Add(rightEar);

            body.VerticalAlignment = VerticalAlignment.Top;
            body.ClipToBounds = true;
            StackPanel column = new StackPanel();
            // Behind the content: the Music tab's fade into the album art's colour (see UpdateArtFade).
            artFade.IsHitTestVisible = false;
            artFade.Opacity = 0;
            Grid layers = new Grid();
            layers.Children.Add(artFade);
            layers.Children.Add(column);
            body.Child = layers;
            shape.Children.Add(body);
            // The rims: the same arcs as the ears' curved edges.
            leftEarRim.Data = Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M{0},{0} A{0},{0} 0 0 0 0,0", Ear));
            leftEarRim.HorizontalAlignment = HorizontalAlignment.Left;
            leftEarRim.Margin = new Thickness(-Ear + 0.5, 0, 0, 0);
            rightEarRim.Data = Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M{0},0 A{0},{0} 0 0 0 0,{0}", Ear));
            rightEarRim.HorizontalAlignment = HorizontalAlignment.Right;
            rightEarRim.Margin = new Thickness(0, 0, -Ear + 0.5, 0);
            foreach (Path rim in new[] { leftEarRim, rightEarRim })
            {
                rim.VerticalAlignment = VerticalAlignment.Top;
                rim.StrokeThickness = 1;
                rim.IsHitTestVisible = false;
                shape.Children.Add(rim);
            }

            topRow.Background = Brushes.Transparent; // clickable
            topRow.Cursor = Cursors.Hand;
            BuildHoverRow();
            topRow.Children.Add(hoverRow);
            BuildAlertRow();
            topRow.Children.Add(alertRow);
            BuildQuickNoteRow();
            topRow.Children.Add(quickNoteRow);
            column.Children.Add(topRow);

            BuildPanel();
            column.Children.Add(panelBody);
            island.Children.Add(shape);

            // The time sits above the surface, centred on the window: it never shifts.
            timeText = Ui.Label("", 15, Ui.Text, FontWeights.SemiBold);
            timeText.HorizontalAlignment = HorizontalAlignment.Center;
            timeText.TextTrimming = TextTrimming.None;
            timeLayer.VerticalAlignment = VerticalAlignment.Top;
            timeLayer.IsHitTestVisible = false;
            timeLayer.Children.Add(timeText);
            // The idle notch's lyric line sits where the time is (only one of them shows).
            lyricHost.Opacity = 0;
            lyricHost.ClipToBounds = true; // lines rise in from below and out at the top, within the notch
            for (int i = 0; i < 2; i++)
            {
                lyricLines[i].HorizontalAlignment = HorizontalAlignment.Center;
                lyricLines[i].RenderTransform = lyricShifts[i];
                lyricLines[i].Opacity = 0;
                lyricHost.Children.Add(lyricLines[i]);
            }
            timeLayer.Children.Add(lyricHost);
            island.Children.Add(timeLayer);
            BuildMusicLayer();
            island.Children.Add(musicLayer);

            // Alpha 1/255: invisible, but Windows still delivers the mouse to it (fully transparent
            // pixels would pass the hover through to the app underneath).
            revealStrip.Background = Ui.Frozen(Color.FromArgb(1, 0, 0, 0));
            revealStrip.Height = 3;
            revealStrip.HorizontalAlignment = HorizontalAlignment.Center;
            revealStrip.VerticalAlignment = VerticalAlignment.Top;
            revealStrip.MouseEnter += delegate { collapseTimer.Stop(); if (state == State.Idle) SetState(State.Hover); };
            revealStrip.MouseLeave += delegate { if (state == State.Hover) collapseTimer.Start(); };
            root.Children.Add(revealStrip);
            island.RenderTransform = islandShift;
            root.Children.Add(island);

            shape.MouseEnter += delegate { collapseTimer.Stop(); if (state == State.Idle) SetState(State.Hover); };
            shape.MouseLeave += delegate { if (state == State.Hover) collapseTimer.Start(); };
            topRow.MouseLeftButtonUp += delegate { if (quickNoteOpen) return; if (state == State.Expanded) ClosePanel(); else SetState(State.Expanded); };
            collapseTimer.Tick += delegate
            {
                collapseTimer.Stop();
                if (state == State.Hover && !shape.IsMouseOver && !revealStrip.IsMouseOver && !musicLayer.IsMouseOver) SetState(State.Idle);
            };
            collapseBodyTimer.Tick += delegate
            {
                collapseBodyTimer.Stop();
                if (state != State.Expanded) { panelBody.Visibility = Visibility.Collapsed; SetWindowCompact(true); trimTimer.Start(); }
            };
            // A few seconds after the panel closes, give its memory back to Windows (unless it reopened).
            trimTimer.Tick += delegate
            {
                trimTimer.Stop();
                if (state != State.Expanded) { ReleaseTabs(); Program.TrimMemory(); }
            };
            // The panel follows its content: switching tabs, adding a calendar item or showing a
            // message resizes the surface smoothly.
            panelBody.SizeChanged += (s, e) => { if (e.HeightChanged) FitHeight(MorphMs); };

            // ---- behaviour ----
            KeyDown += (s, e) => { if (e.Key == Key.Escape && state == State.Expanded) ClosePanel(); };
            Deactivated += delegate { if (quickNoteOpen) CloseQuickNote(); if (state == State.Expanded && !KeepOpen) ClosePanel(); };

            // ---- drag and drop (files onto the notch) ----
            AllowDrop = true;
            PreviewDragEnter += OnDragOver;
            PreviewDragOver += OnDragOver;
            PreviewDragLeave += delegate { dragLeaveTimer.Stop(); dragLeaveTimer.Start(); };
            PreviewDrop += OnDrop;
            dragLeaveTimer.Tick += delegate
            {
                // Left without dropping: settle the drop zone, and close the panel if the drag opened it.
                dragLeaveTimer.Stop();
                Tabs.FilesTab ft = FilesTabInstance();
                if (ft != null) ft.SetDragActive(false, null);
                Tabs.AppsTab at = AppsTabInstance();
                if (at != null) at.SetDragActive(false);
                if (openedByDrag) { openedByDrag = false; ClosePanel(); }
            };
            clockTimer.Tick += delegate { UpdateClock(); };
            statsTimer.Tick += delegate { RefreshStats(); };
            alertTimer.Tick += delegate { EndAlert(); };
            Weather.Updated += delegate { UpdateWeatherText(); };
            Media.Changed += delegate { UpdateMusic(false); if (playingText != null && state != State.Idle && Shows("playing")) UpdatePlayingText(); CheckSongPeek(); if (idleLyricsOn) Lyrics.Request(Dispatcher); UpdateActivities(); };
            Lyrics.Changed += delegate { UpdateActivities(); };
            ClockService.Changed += delegate { UpdateActivities(); };
            Audio.VolumeChanged += delegate { OnVolumeChanged(); };
            Brightness.Changed += v => ShowLevel(false, v, false);
            // Gestures on the notch: scroll for volume; sideways (or Shift) to skip.
            MouseWheelEventHandler wheel = (s, e) => { if (OnNotchWheel(e.Delta, (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) e.Handled = true; };
            shape.PreviewMouseWheel += wheel;
            musicLayer.PreviewMouseWheel += wheel;
            musicClickTimer.Tick += delegate { musicClickTimer.Stop(); OpenMusicTab(); };
            activityTick.Tick += delegate { UpdateActivityText(); ScheduleActivityTick(); };
            lyricLineTick.Tick += delegate { UpdateActivities(); }; // a new line: may also start or end the lyrics (widen or shrink the notch)
            musicHideTimer.Tick += delegate { musicHideTimer.Stop(); UpdateMusic(true); };
            SourceInitialized += OnSourceInitialized;
            DpiChanged += delegate { if (!repositioning) Dispatcher.BeginInvoke(new Action(Reposition)); };
            SystemEvents.DisplaySettingsChanged += delegate { Dispatcher.BeginInvoke(new Action(Reposition)); };
            SystemParameters.StaticPropertyChanged += (s, e) => { if (e.PropertyName == "ClientAreaAnimation") ApplyMotionSetting(); };

            ApplySettings();
            UpdateClock();
            SetState(State.Idle, true);
        }

        // ================================================================ settings & placement

        /// <summary>Reads notch.ini and applies it (also used by the settings view's Reload).</summary>
        public void ApplySettings()
        {
            notchHeight = Math.Max(24, Settings.GetInt("Notch", "Height", 34));
            offsetY = Math.Max(0, Settings.GetInt("Notch", "OffsetY", 0));
            maxPanelHeight = Math.Max(260, Settings.GetInt("Notch", "PanelHeight", 560));
            timeFormat = Settings.Get("Notch", "TimeFormat", "HH:mm");
            if (timeFormat.Length == 0) timeFormat = "HH:mm";
            Ui.Use12Hour = timeFormat.StartsWith("h", StringComparison.Ordinal);
            roundness = Math.Max(0, Math.Min(100, Settings.GetInt("Notch", "Roundness", 100))) / 100.0;
            musicCoverOn = Settings.GetBool("Notch", "MusicCover", true);
            musicBarsOn = Settings.GetBool("Notch", "MusicBars", true);
            musicTint = Settings.GetBool("Notch", "MusicBarsTint", false);
            songPeekOn = Settings.GetBool("Notch", "SongPeek", true);
            levelOn = Settings.GetBool("Notch", "LevelInNotch", true);
            idleLyricsOn = Settings.GetBool("Notch", "IdleLyrics", false);
            timerInNotchOn = Settings.GetBool("Notch", "TimerInNotch", true);
            Lyrics.ReloadSetting();
            autoHide = Settings.GetBool("Notch", "AutoHide", true);
            // Auto-hide needs the notch above other windows: otherwise a maximised app (which
            // reaches the top edge when the taskbar auto-hides) covers the hover strip.
            keepOnTop = Settings.GetBool("Notch", "AlwaysOnTop", true) || autoHide;
            Topmost = keepOnTop;
            hideInFullscreen = Settings.GetBool("Notch", "HideInFullscreen", true);
            style = Settings.Get("Notch", "Style", "Black");
            glassOn = style.Equals("Glass", StringComparison.OrdinalIgnoreCase);
            edgeOn = Settings.GetBool("Notch", "EdgeHighlight", glassOn);
            idleClock = Settings.GetBool("Notch", "IdleClock", true);
            ApplySurface(Settings.GetInt("Notch", "Opacity", 100));
            // Ears only make sense when the surface touches the screen edge.
            leftEar.Visibility = rightEar.Visibility = offsetY > 0 ? Visibility.Collapsed : Visibility.Visible;
            leftEarRim.Visibility = rightEarRim.Visibility = offsetY > 0 || !edgeOn ? Visibility.Collapsed : Visibility.Visible;
            shape.Margin = new Thickness(0, offsetY, 0, 0);
            topRow.Height = notchHeight;
            timeLayer.Height = notchHeight;
            timeLayer.Margin = new Thickness(0, offsetY, 0, 0);
            musicLayer.Height = notchHeight;
            musicLayer.Margin = new Thickness(0, offsetY, 0, 0);
            if (state != State.Expanded)
            {
                Ui.Morph(body, HeightProperty, notchHeight, 0);
                Ui.Morph(this, SurfaceRadiusProperty, NotchRadius, 0);
            }
            else Ui.Morph(this, SurfaceRadiusProperty, PanelRadius, 0);
            ApplyRadius();
            if (hoverRow.Children.Count > 0) LayoutHoverRow();
            if (musicBars != null) UpdateMusic(false);
            ApplyMotionSetting();
            UpdateClock();
            Ui.Animate(timeText, OpacityProperty, alertTimer.IsEnabled || (state == State.Idle && (!idleClock || lyricsShowing)) ? 0 : 1, 0);
            if (musicBars != null) { if (idleLyricsOn) Lyrics.Request(Dispatcher); UpdateActivities(); }
            if (hwnd != IntPtr.Zero) { EnsureZOrder(); Reposition(); SetupFullscreenHook(); RegisterQuickNoteShortcut(); }
        }

        /// <summary>The surface fill and edge highlight for the current style at an opacity (0-100).</summary>
        void ApplySurface(int opacity)
        {
            Brush fill = Ui.SurfaceFor(style, opacity);
            body.Background = fill;
            // The ears sit beside the top of the surface: give them the colour it has there (Glass is
            // a top-to-bottom gradient, which would otherwise be squeezed into each 10 px ear).
            LinearGradientBrush gradient = fill as LinearGradientBrush;
            leftEar.Fill = rightEar.Fill = gradient != null && gradient.GradientStops.Count > 0 ? Ui.Frozen(gradient.GradientStops[0].Color) : fill;
            leftEarRim.Stroke = rightEarRim.Stroke = Ui.Frozen(Ui.EdgeTop);
            // Attached to the screen edge, the side rims start below the ears (whose curved rims carry on from them).
            body.BorderBrush = !edgeOn ? null : offsetY > 0 ? Ui.EdgeHighlight : Ui.AttachedEdge(Ear, ((SolidColorBrush)leftEar.Fill).Color);
            // No line along the top where the notch meets the screen edge.
            body.BorderThickness = edgeOn ? new Thickness(1, offsetY > 0 ? 1 : 0, 1, 1) : new Thickness(0);
        }


        /// <summary>A quick preview while a Settings slider is dragged: opacity (0-100) and roundness (0-100).</summary>
        public void PreviewLook(int opacity, int roundnessPercent)
        {
            ApplySurface(opacity);
            roundness = Math.Max(0, Math.Min(100, roundnessPercent)) / 100.0;
            Ui.Morph(this, SurfaceRadiusProperty, state == State.Expanded ? PanelRadius : NotchRadius, 0);
            ApplyRadius();
        }

        void ApplyRadius()
        {
            double r = (double)GetValue(SurfaceRadiusProperty);
            double top = offsetY > 0 ? Math.Min(r, notchHeight / 2) : 0; // flat top where it meets the screen edge
            body.CornerRadius = new CornerRadius(top, top, r, r);
            artFade.CornerRadius = body.CornerRadius; // a child isn't clipped to its parent's rounded corners
        }

        double NotchRadius { get { return Math.Round(notchHeight * 0.42 * roundness); } }

        void ApplyMotionSetting()
        {
            string a = Settings.Get("Notch", "Animations", "Auto").ToLowerInvariant();
            Ui.ReduceMotion = a == "off" || (a != "on" && !SystemParameters.ClientAreaAnimation);
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            // Tool window: not in Alt+Tab or the taskbar.
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
            EnsureZOrder();
            Reposition();
            SetupFullscreenHook();
            ClipboardHistory.Start(hwnd, Dispatcher); // recent copies for the Notes tab (memory only)
            // Sideways scrolling (tilt wheels, touchpads) isn't a WPF event: catch it here.
            HwndSource.FromHwnd(hwnd).AddHook(SidewaysScroll);
            RegisterQuickNoteShortcut();
            Audio.Watch(Dispatcher);
            Brightness.Watch(Dispatcher);
            // Don't show the volume indicator for the reading taken at start-up.
            DispatcherTimer ready = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            ready.Tick += delegate { ready.Stop(); levelReady = true; };
            ready.Start();
        }

        /// <summary>The screen from settings: Monitor=Primary or a 1-based number. Falls back to the primary screen.</summary>
        static IntPtr TargetMonitor()
        {
            string m = Settings.Get("Notch", "Monitor", "Primary");
            int index;
            if (int.TryParse(m, out index))
            {
                var all = Native.Monitors();
                if (index >= 1 && index <= all.Count) return all[index - 1];
            }
            return Native.PrimaryMonitor();
        }

        /// <summary>Size everything for the target screen and centre the window at its top edge.</summary>
        void Reposition()
        {
            if (hwnd == IntPtr.Zero || repositioning) return;
            repositioning = true;
            try
            {
                IntPtr mon = TargetMonitor();
                Native.RECT r = Native.MonitorRect(mon, false);
                double scale = Native.MonitorScale(mon);
                screenWidth = (r.Right - r.Left) / scale; // in device-independent pixels
                double max = screenWidth - 2 * (EdgeMargin + Ear);

                idleWidth = Math.Min(max, Math.Max(140, screenWidth * Settings.GetDouble("Notch", "IdleWidth", 0.125)));
                hoverWidth = Math.Max(idleWidth + 60, Math.Max(400, screenWidth * Settings.GetDouble("Notch", "HoverWidth", 0.3)));
                hoverWidth = Math.Min(hoverWidth, max);
                panelWidth = Math.Min(Math.Max(hoverWidth, 480), max);
                revealStrip.Width = idleWidth;
                alertRow.Width = hoverWidth;

                double widest = Math.Max(panelWidth, Math.Min(max, hoverWidth + MusicHoverExtra));
                foreach (PanelTab t in tabs) widest = Math.Max(widest, WidthFor(t.MaxPreferredWidth));
                if (currentView != null) currentView.Width = ViewWidth(currentView);
                MorphWidth(TargetWidth(), 0);

                Width = widest + 2 * (Ear + EdgeMargin);
                SetWindowCompact(state != State.Expanded && panelBody.Visibility != Visibility.Visible, true);

                // Move first (so WPF picks up that screen's DPI), then centre using the final pixel size.
                int pxWidth = (int)Math.Round(Width * scale);
                int x = r.Left + (r.Right - r.Left - pxWidth) / 2;
                Native.SetWindowPos(hwnd, IntPtr.Zero, x, r.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
            finally { repositioning = false; }
        }

        /// <summary>
        /// The window is see-through around the notch, but Windows still keeps a drawing surface for
        /// all of it. While the panel is closed it only needs to be as tall as the notch, so it shrinks
        /// then (saving that memory) and grows back to panel size just before the panel opens.
        /// </summary>
        void SetWindowCompact(bool compact) { SetWindowCompact(compact, false); }

        void SetWindowCompact(bool compact, bool force)
        {
            double h = compact ? offsetY + notchHeight + Ear + 6 : offsetY + notchHeight + maxPanelHeight + EdgeMargin;
            if (force || Math.Abs(Height - h) > 0.5) Height = h;
        }

        /// <summary>After the panel closes: drop tabs that rebuild cheaply (and the settings view) to save memory.</summary>
        void ReleaseTabs()
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i].KeepWhenClosed || tabViews[i] == null || tabViews[i] == currentView) continue;
                tabs[i].Release();
                contentHost.Children.Remove(tabViews[i]);
                outgoing.Children.Remove(tabViews[i]);
                tabViews[i] = null;
            }
            if (settingsView != null && currentView != settingsView) settingsView = null;
        }

        double WidthFor(double preferred)
        {
            double max = screenWidth - 2 * (EdgeMargin + Ear);
            return Math.Min(max, Math.Max(Math.Max(panelWidth, HoverTargetWidth), preferred));
        }

        /// <summary>The panel width for a view: its tab's preferred width, or the standard panel width.</summary>
        double PanelWidthFor(FrameworkElement view)
        {
            if (tabViews != null)
                for (int i = 0; i < tabViews.Length; i++)
                    if (tabViews[i] == view) return WidthFor(tabs[i].PreferredWidth);
            return WidthFor(0);
        }

        double ViewWidth(FrameworkElement view) { return PanelWidthFor(view) - 2 * PanelPadding; }

        /// <summary>The standard panel width right now (tabs that widen themselves add to this).</summary>
        public double StandardPanelWidth { get { return WidthFor(0); } }

        /// <summary>The widest the standard panel width gets (while music shows), for sizing the window.</summary>
        public double WidestStandardPanelWidth
        {
            get { return Math.Min(screenWidth - 2 * (EdgeMargin + Ear), Math.Max(panelWidth, hoverWidth + MusicHoverExtra)); }
        }

        /// <summary>A tab changed the width it wants (e.g. Music opened its lyrics): morph the panel to fit.</summary>
        public void TabWidthChanged(PanelTab tab)
        {
            int i = Array.IndexOf(tabs, tab);
            if (i < 0 || tabViews[i] == null || tabViews[i] != currentView) return;
            currentView.Width = ViewWidth(currentView);
            if (state == State.Expanded) MorphWidth(TargetWidth(), MorphMs);
        }

        /// <summary>Opens the Music tab with its lyrics showing (Home's lyrics button).</summary>
        public void OpenMusicLyrics()
        {
            Tabs.MusicTab m = Array.Find(tabs, t => t is Tabs.MusicTab) as Tabs.MusicTab;
            if (m == null) return;
            m.SetLyricsOpen(true);
            OpenTab(typeof(Tabs.MusicTab));
        }

        /// <summary>
        /// Morphs the surface to a width. The stats row follows it when the panel is wider than the
        /// hover bar (e.g. Calendar), so CPU / RAM and battery / weather stay near the ends; it never
        /// gets narrower than the hover width, so the stats don't slide while the notch idles.
        /// </summary>
        void MorphWidth(double width, int ms)
        {
            Ui.Morph(shape, WidthProperty, width, ms);
            Ui.Morph(hoverRow, WidthProperty, Math.Max(HoverTargetWidth, width), ms);
            PlaceMusic(width, ms);
        }

        /// <summary>The hover width, a little wider while music shows so the cover and bars fit beside the time.</summary>
        double HoverTargetWidth
        {
            get { return Math.Min(screenWidth - 2 * (EdgeMargin + Ear), hoverWidth + (SideSlots ? MusicHoverExtra : 0)); }
        }

        double TargetWidth()
        {
            if (state == State.Expanded) return PanelWidthFor(currentView);
            // Reminders widen the notch; the song-change peek keeps its normal size.
            if (state == State.Hover || quickNoteOpen || (alertTimer.IsEnabled && !peekShowing && !levelShowing)) return HoverTargetWidth;
            double w = IdleBaseWidth;
            // A lyric line needs room: as wide as the hover bar (the same each line, so it doesn't jump).
            // Not during the song-change peek: that keeps the normal size, and the notch widens for
            // the lyrics once it ends.
            return lyricsShowing && !peekShowing && !levelShowing ? Math.Max(w, Math.Min(screenWidth - 2 * (EdgeMargin + Ear), hoverWidth)) : w;
        }

        /// <summary>The idle notch's normal width (a little wider while music or a timer shows beside the time).</summary>
        double IdleBaseWidth { get { return idleWidth + (SideSlots ? MusicIdleExtra : 0); } }

        // ================================================================ full-screen apps

        void SetupFullscreenHook()
        {
            // One event hook serves both full-screen hiding and auto-hide: it fires only when the
            // foreground window changes, so nothing polls.
            bool want = hideInFullscreen || autoHide;
            if (want && winEventHook == IntPtr.Zero)
            {
                winEventProc = (h, evt, w, o, c, t, time) => Dispatcher.BeginInvoke(new Action(OnForegroundChanged));
                winEventHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero, winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            }
            else if (!want && winEventHook != IntPtr.Zero)
            {
                Native.UnhookWinEvent(winEventHook);
                winEventHook = IntPtr.Zero;
            }
            CheckFullscreen();
            UpdateDesktop(true);
        }

        /// <summary>
        /// Puts the window in the topmost band (or takes it out) directly with SetWindowPos.
        /// Re-applied whenever the active window changes, since a newly activated or maximised
        /// window can otherwise end up above it.
        /// </summary>
        void EnsureZOrder()
        {
            if (hwnd == IntPtr.Zero) return;
            Native.SetWindowPos(hwnd, keepOnTop ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        void OnForegroundChanged()
        {
            if (keepOnTop) EnsureZOrder();
            CheckFullscreen();
            UpdateDesktop(false);
        }

        /// <summary>Is the desktop in front (no app window active)? Shows or hides the notch to match.</summary>
        void UpdateDesktop(bool instant)
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg == hwnd) return; // our own panel: keep the current state
            System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
            if (fg != IntPtr.Zero) Native.GetClassName(fg, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return; // the taskbar: keep the current state
            onDesktop = fg == IntPtr.Zero || c == "Progman" || c == "WorkerW";
            UpdateRetract(instant);
        }

        /// <summary>Slides the notch up out of view, or back down, depending on what's in front.</summary>
        void UpdateRetract(bool instant)
        {
            bool want = autoHide && !onDesktop && state == State.Idle && !alertTimer.IsEnabled
                        && !timerShowing && !lyricsShowing && !quickNoteOpen
                        && !shape.IsMouseOver && !revealStrip.IsMouseOver && !musicLayer.IsMouseOver;
            if (want == retracted) return;
            retracted = want;
            island.IsHitTestVisible = !want;
            revealStrip.IsHitTestVisible = true;
            Ui.Animate(islandShift, TranslateTransform.YProperty, want ? -(offsetY + notchHeight + 4) : 0, instant ? 0 : MorphMs - 80);
            UpdateMusicLive();
        }

        /// <summary>Hide while a full-screen app, game, video or presentation is in front (only checked when the foreground window changes).</summary>
        void CheckFullscreen()
        {
            int quns;
            bool fullscreen = hideInFullscreen
                && Native.SHQueryUserNotificationState(out quns) == 0 && (quns == 2 || quns == 3 || quns == 4)
                && Native.GetForegroundWindow() != hwnd;
            if (fullscreen && !hiddenForFullscreen)
            {
                hiddenForFullscreen = true;
                if (state == State.Expanded) ClosePanel();
                Visibility = Visibility.Hidden;
            }
            else if (!fullscreen && hiddenForFullscreen)
            {
                hiddenForFullscreen = false;
                Visibility = Visibility.Visible;
            }
            UpdateMusicLive();
        }

        // ================================================================ states

        void SetState(State s) { SetState(s, false); }

        void SetState(State s, bool instant)
        {
            State old = state;
            state = s;
            int morph = instant ? 0 : MorphMs, fade = instant ? 0 : FadeMs;

            bool wide = s != State.Idle;
            bool alerting = alertTimer.IsEnabled || quickNoteOpen; // the quick note box covers the notch's content too
            Ui.Animate(timeText, OpacityProperty, alerting || (s == State.Idle && (!idleClock || lyricsShowing)) ? 0 : 1, fade);
            Ui.Animate(lyricHost, OpacityProperty, !alerting && s == State.Idle && lyricsShowing ? 1 : 0, fade);
            Ui.Animate(hoverRow, OpacityProperty, wide && !alerting ? 1 : 0, instant ? 0 : wide ? fade + 60 : fade - 60);
            hoverRow.IsHitTestVisible = wide;
            Ui.Animate(musicLayer, OpacityProperty, SideSlots && !alerting ? 1 : 0, fade);

            if (wide && old == State.Idle) { RefreshStats(); statsTimer.Start(); }
            if (!wide) statsTimer.Stop();

            if (s == State.Expanded && old != State.Expanded) OpenPanel(instant);
            else if (s != State.Expanded && old == State.Expanded) HidePanel(instant);
            else
            {
                MorphWidth(TargetWidth(), morph);
                if (s != State.Expanded) Ui.Morph(body, HeightProperty, notchHeight, morph);
            }
            UpdateRetract(instant);
            SyncMusicHandoff(!instant);
            UpdateArtFade();
        }

        void OpenPanel(bool instant)
        {
            Activate(); // so Esc, text boxes and "click outside to close" work
            collapseBodyTimer.Stop();
            trimTimer.Stop();
            SetWindowCompact(false);
            panelBody.Visibility = Visibility.Visible;
            panelBody.IsHitTestVisible = true;
            Ui.Animate(panelBody, OpacityProperty, 1, instant ? 0 : 260);
            ShowTab(currentTab, true);
            int morph = instant ? 0 : MorphMs;
            Ui.Morph(this, SurfaceRadiusProperty, PanelRadius, morph);
            MorphWidth(TargetWidth(), morph);
            panelBody.UpdateLayout();
            FitHeight(morph);
        }

        void HidePanel(bool instant)
        {
            currentTab = 0; // the next opening starts on Home (unless something opens a specific tab)
            if (shownTab != null) { shownTab.OnHidden(); shownTab = null; }
            int morph = instant ? 0 : MorphMs;
            HideMessage();
            panelBody.IsHitTestVisible = false;
            Ui.Animate(panelBody, OpacityProperty, 0, instant ? 0 : 140);
            Ui.Morph(this, SurfaceRadiusProperty, NotchRadius, morph);
            MorphWidth(TargetWidth(), morph);
            Ui.Morph(body, HeightProperty, notchHeight, morph);
            if (instant || Ui.ReduceMotion) { panelBody.Visibility = Visibility.Collapsed; SetWindowCompact(true); trimTimer.Start(); }
            else
            {
                collapseBodyTimer.Interval = TimeSpan.FromMilliseconds(morph + 20);
                collapseBodyTimer.Start();
            }
        }

        /// <summary>Grows or shrinks the surface to fit the panel's current content.</summary>
        void FitHeight(int ms)
        {
            if (state != State.Expanded || panelBody.Visibility != Visibility.Visible) return;
            double h = notchHeight + panelBody.DesiredSize.Height;
            Ui.Morph(body, HeightProperty, Math.Min(h, notchHeight + maxPanelHeight), ms);
        }

        /// <summary>Closes the panel (Esc, click outside, click the notch, or after a quick action).</summary>
        public void ClosePanel()
        {
            if (state != State.Expanded) return;
            SetState(shape.IsMouseOver ? State.Hover : State.Idle);
        }

        // ================================================================ notch content

        void BuildHoverRow()
        {
            // Fixed to the hover width and centred, so the items don't slide while the surface
            // grows or shrinks. Left half: CPU, RAM. Right half: battery, weather. The middle
            // column is kept free for the time.
            hoverRow.HorizontalAlignment = HorizontalAlignment.Center;
            hoverRow.Opacity = 0;
            hoverRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hoverRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            hoverRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Two spots hug the left edge, two the right edge (Settings > Hover row picks what's in each).
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(EdgeInset, 0, 0, 0) };
            statsLeft = left;
            hoverRow.Children.Add(left);
            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, EdgeInset, 0) };
            statsRight = right;
            Grid.SetColumn(right, 2);
            hoverRow.Children.Add(right);

            cpuText = Ui.Label("–", 12.5, Ui.Text);
            ramText = Ui.Label("–", 12.5, Ui.Text);
            stats["cpu"] = Stat(Ui.Icon(Ui.CpuIcon, 14, Ui.TextSecondary), cpuText, "CPU usage");
            stats["ram"] = Stat(Ui.Icon(Ui.RamIcon, 14, Ui.TextSecondary), ramText, "Memory (RAM) in use");
            batteryIcon = new BatteryIcon();
            batteryText = Ui.Label("–", 12.5, Ui.Text);
            stats["battery"] = Stat(batteryIcon, batteryText, "Battery");
            weatherSymbol = new TextBlock { FontFamily = Ui.SymbolFont, FontSize = 13, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center };
            weatherText = Ui.Label("", 12.5, Ui.Text);
            stats["weather"] = Stat(weatherSymbol, weatherText, "Weather");
            dateText = Ui.Label("", 12.5, Ui.Text);
            stats["date"] = Stat(Ui.Glyph(Ui.GCalendar, 12, Ui.TextSecondary), dateText, "Today's date");
            gpuText = Ui.Label("\u2013", 12.5, Ui.Text);
            stats["gpu"] = Stat(Ui.Glyph("\uE950", 12, Ui.TextSecondary), gpuText, "GPU usage (the busiest GPU)");
            diskText = Ui.Label("\u2013", 12.5, Ui.Text);
            stats["disk"] = Stat(Ui.Glyph("\uEDA2", 12, Ui.TextSecondary), diskText, "Disk activity");
            eventText = Ui.Label("", 12.5, Ui.Text);
            eventText.MaxWidth = 150;
            stats["event"] = Stat(Ui.Glyph(Ui.GBell, 12, Ui.TextSecondary), eventText, "Next calendar item today");
            playingText = Ui.Label("", 12.5, Ui.Text);
            playingText.MaxWidth = 150;
            stats["playing"] = Stat(Ui.Glyph(Ui.GMusic, 12, Ui.TextSecondary), playingText, "Now playing");
            LayoutHoverRow();
            UpdateWeatherText();
        }

        readonly System.Collections.Generic.Dictionary<string, FrameworkElement> stats = new System.Collections.Generic.Dictionary<string, FrameworkElement>();
        TextBlock dateText, gpuText, diskText, eventText, playingText;
        bool slowStatsBusy;

        /// <summary>True if one of the hover row's spots shows this item.</summary>
        static bool Shows(string key) { return Array.IndexOf(HoverItems(), key) >= 0; }

        /// <summary>The hover row's four spots, left to right: notch.ini [Notch] HoverItems, e.g. cpu,ram,battery,weather.</summary>
        public static string[] HoverItems()
        {
            string[] items = Settings.Get("Notch", "HoverItems", "cpu,ram,battery,weather").ToLowerInvariant().Split(',');
            string[] slots = { "none", "none", "none", "none" };
            for (int i = 0; i < 4 && i < items.Length; i++) slots[i] = items[i].Trim();
            return slots;
        }

        void LayoutHoverRow()
        {
            foreach (FrameworkElement e in stats.Values) { Panel parent = e.Parent as Panel; if (parent != null) parent.Children.Remove(e); }
            string[] slots = HoverItems();
            for (int i = 0; i < 4; i++)
            {
                FrameworkElement e;
                if (!stats.TryGetValue(slots[i], out e)) continue;
                StackPanel side = i < 2 ? statsLeft : statsRight;
                e.Margin = new Thickness(side.Children.Count > 0 ? StatGap : 0, 0, 0, 0);
                side.Children.Add(e);
            }
            if (dateText != null) dateText.Text = DateTime.Now.ToString("ddd d", System.Globalization.CultureInfo.CurrentCulture);
        }

        static FrameworkElement Stat(FrameworkElement icon, TextBlock value, string tooltip)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = tooltip, Background = Brushes.Transparent };
            icon.Margin = new Thickness(0, 0, 6, 0);
            p.Children.Add(icon);
            p.Children.Add(value);
            return p;
        }

        void BuildMusicLayer()
        {
            musicLayer.VerticalAlignment = VerticalAlignment.Top;
            musicLayer.Opacity = 0;
            musicLayer.IsHitTestVisible = false;

            musicCover.Width = musicCover.Height = MusicSize;
            musicCover.CornerRadius = new CornerRadius(6);
            musicCover.Background = Ui.Control;
            musicCover.Child = musicCoverGlyph;
            musicCover.HorizontalAlignment = HorizontalAlignment.Center;
            musicCover.VerticalAlignment = VerticalAlignment.Center;
            musicCover.RenderTransform = coverShift;
            musicCover.Cursor = Cursors.Hand;
            musicCover.ToolTip = "Now playing: open Music";
            musicLayer.Children.Add(musicCover);

            musicBars = new AudioBars(5, 20, 16)
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = barsShift,
                Cursor = Cursors.Hand,
                ToolTip = "Now playing: open Music"
            };
            musicLayer.Children.Add(musicBars);

            // A running timer or stopwatch takes the bars' place (amber, like the Clock tab).
            activityText.HorizontalAlignment = HorizontalAlignment.Center;
            activityText.VerticalAlignment = VerticalAlignment.Center;
            activityText.RenderTransform = activityShift;
            activityText.Cursor = Cursors.Hand;
            activityText.Visibility = Visibility.Hidden;
            activityText.Background = Brushes.Transparent;
            activityText.MouseLeftButtonUp += (s, e) => { e.Handled = true; OpenTab(typeof(Tabs.ClockTab)); };
            activityText.SizeChanged += delegate { PlaceMusic(shape.Width, 0); };
            musicLayer.Children.Add(activityText);

            // One click opens Music; a double-click plays or pauses (so a single click waits a moment).
            MouseButtonEventHandler open = (s, e) =>
            {
                e.Handled = true;
                if (musicClickTimer.IsEnabled) { musicClickTimer.Stop(); Media.PlayPause(); return; }
                musicClickTimer.Start();
            };
            musicCover.MouseLeftButtonUp += open;
            musicBars.MouseLeftButtonUp += open;
            musicLayer.MouseEnter += delegate { collapseTimer.Stop(); if (state == State.Idle) SetState(State.Hover); };
            musicLayer.MouseLeave += delegate { if (state == State.Hover) collapseTimer.Start(); };
            // Stats change width as their numbers change: keep the music centred in the gaps.
            SizeChangedEventHandler replace = (s, e) => { if (state != State.Idle) PlaceMusic(shape.Width, 150); };
            statsLeft.SizeChanged += replace;
            statsRight.SizeChanged += replace;
        }

        /// <summary>Shows the music in the notch while a player has something loaded, playing or paused.</summary>
        bool musicCoverOn = true, musicBarsOn = true, musicTint;
        readonly Border artFade = new Border();
        object fadeFor;

        /// <summary>
        /// With "Tint from album art" on, the Music tab's panel fades from black at the top to the
        /// cover's colour at the bottom. Fades in and out as the tab is shown and hidden.
        /// </summary>
        void UpdateArtFade()
        {
            FrameworkElement musicView = MusicTabView();
            bool want = musicTint && state == State.Expanded && musicView != null && currentView == musicView && Media.Cover != null;
            Color? c = want ? Ui.ArtColor(Media.Cover) : null;
            if (c.HasValue && fadeFor != (object)Media.Cover)
            {
                fadeFor = Media.Cover;
                // Deep enough for the white controls on top (light theme: pale enough for the dark ones).
                Color bottom = Ui.Mix(c.Value, Ui.Light ? Colors.White : Colors.Black, 0.45);
                LinearGradientBrush g = new LinearGradientBrush();
                g.StartPoint = new Point(0, 0);
                g.EndPoint = new Point(0, 1);
                // Black for the top part, then an S-curve (smoothstep) into the colour, so there's no
                // visible line where it starts; it eases in at both ends.
                const double from = 0.48; // visibly starts about halfway between a half and two thirds down
                for (int i = 0; i <= 12; i++)
                {
                    double x = i / 12.0, eased = x * x * (3 - 2 * x);
                    g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * eased), bottom.R, bottom.G, bottom.B), from + (1 - from) * x));
                }
                g.Freeze();
                artFade.Background = g;
            }
            Ui.Animate(artFade, OpacityProperty, c.HasValue ? 1 : 0, 350);
        }
        object tintedFor;

        void UpdateMusic(bool pauseTimeUp)
        {
            if (Media.Cover != null)
            {
                musicCover.Background = new ImageBrush(Media.Cover) { Stretch = Stretch.UniformToFill };
                musicCoverGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                musicCover.Background = Ui.Control;
                musicCoverGlyph.Visibility = Visibility.Visible;
            }

            object tintKey = musicTint ? (object)Media.Cover : null;
            if (tintKey != tintedFor || (!musicTint && tintedFor != null))
            {
                tintedFor = tintKey;
                musicBars.SetColour(musicTint ? Ui.ArtBarBrush(Media.Cover) : Ui.Text);
            }
            musicCover.ToolTip = Media.Title.Length > 0 ? Media.Title + (Media.Artist.Length > 0 ? " - " + Media.Artist : "") : "Now playing: open Music";

            // Shown (and the notch kept at its wider size) while a player has something loaded,
            // playing or paused, so pausing doesn't make the notch or the Music tab change size;
            // the bars just rest while paused. It only goes away when the player's session ends
            // (after a moment, so switching tracks or players doesn't make it blink).
            bool want;
            if (!musicCoverOn && !musicBarsOn) { musicHideTimer.Stop(); want = false; } // both turned off: no music in the notch
            else if (Media.HasSession) { musicHideTimer.Stop(); want = true; }
            else if (!showMusic || pauseTimeUp) { musicHideTimer.Stop(); want = false; }
            else { if (!musicHideTimer.IsEnabled) musicHideTimer.Start(); want = true; }

            if (want != showMusic)
            {
                bool before = SideSlots;
                showMusic = want;
                musicLayer.IsHitTestVisible = SideSlots;
                if (currentView != null) currentView.Width = ViewWidth(currentView);
                SyncMusicHandoff(false);
                if (before != SideSlots) Ui.Animate(musicLayer, OpacityProperty, SideSlots && !alertTimer.IsEnabled ? 1 : 0, FadeMs);
                MorphWidth(TargetWidth(), MorphMs);
            }
            ApplySlotVisibility();
            UpdateMusicLive();
            UpdateArtFade();
        }

        /// <summary>The bars only animate while they can actually be seen.</summary>
        void UpdateMusicLive()
        {
            if (musicBars == null) return;
            musicBars.Live = showMusic && !timerShowing && musicBarsOn && !retracted && !hiddenForFullscreen;
            AudioBars.Evaluate();
        }

        /// <summary>
        /// Positions the cover and bars for a surface width. Idle: near the notch's ends. Hover and
        /// open: centred in the gaps between the stats and the time.
        /// </summary>
        void PlaceMusic(double width, int ms)
        {
            double half = MusicSize / 2;
            double timeHalf = Math.Max(20, timeText.ActualWidth / 2) + 8;
            double cl, cr;
            if (state == State.Idle && !alertTimer.IsEnabled)
            {
                cl = cr = width / 2 - 12 - half;
            }
            else
            {
                double rowHalf = Math.Max(HoverTargetWidth, width) / 2;
                double leftInner = rowHalf - EdgeInset - (statsLeft != null ? statsLeft.ActualWidth : 120);
                double rightInner = rowHalf - EdgeInset - (statsRight != null ? statsRight.ActualWidth : 120);
                cl = Math.Max(timeHalf + half + 6, (leftInner + timeHalf) / 2);
                cr = Math.Max(timeHalf + half + 6, (rightInner + timeHalf) / 2);
            }
            Ui.Animate(coverShift, TranslateTransform.XProperty, -cl, ms);
            Ui.Animate(barsShift, TranslateTransform.XProperty, cr, ms);
            // The timer text is wider than the bars: idle, keep its right edge where the bars' is.
            double extra = Math.Max(0, (activityText.ActualWidth - MusicSize) / 2);
            Ui.Animate(activityShift, TranslateTransform.XProperty, state == State.Idle && !alertTimer.IsEnabled ? cr - extra : cr, ms);
        }

        /// <summary>Which of the cover, the bars and the timer show (Settings > Music in the notch, Live activities).</summary>
        void ApplySlotVisibility()
        {
            musicCover.Visibility = showMusic && musicCoverOn ? Visibility.Visible : Visibility.Hidden;
            musicBars.Visibility = showMusic && musicBarsOn && !timerShowing ? Visibility.Visible : Visibility.Hidden;
            activityText.Visibility = timerShowing ? Visibility.Visible : Visibility.Hidden;
        }

        // ================================================================ live activities

        /// <summary>Re-checks which live activities show, and re-lays the notch if that changed.</summary>
        void UpdateActivities()
        {
            if (musicBars == null) return;
            bool countdown = ClockService.State == TimerState.Running || ClockService.State == TimerState.Paused;
            bool timer = timerInNotchOn && (countdown || ClockService.WatchRunning || ClockService.Elapsed > TimeSpan.Zero);
            bool lyrics = CurrentLyric() != null; // only while a line is being sung (not intros or long breaks)
            bool changed = timer != timerShowing || lyrics != lyricsShowing;
            timerShowing = timer;
            lyricsShowing = lyrics;
            UpdateActivityText();
            ScheduleActivityTick();
            UpdateLyricLine();
            if (!changed) return;
            ApplySlotVisibility();
            musicLayer.IsHitTestVisible = SideSlots;
            if (state != State.Expanded) SetState(state); // re-lays the notch: width, time or lyric line, auto-hide
            else Ui.Animate(musicLayer, OpacityProperty, SideSlots && !alertTimer.IsEnabled ? 1 : 0, FadeMs);
            UpdateRetract(false);
            UpdateMusicLive();
        }

        /// <summary>The timer's time left (or the stopwatch's time), dimmed while paused.</summary>
        void UpdateActivityText()
        {
            if (!timerShowing) return;
            bool countdown = ClockService.State == TimerState.Running || ClockService.State == TimerState.Paused;
            activityText.Text = countdown ? ClockService.Format(ClockService.Remaining) : ClockService.FormatWatch(ClockService.Elapsed, false);
            bool paused = countdown ? ClockService.State == TimerState.Paused : !ClockService.WatchRunning;
            activityText.Opacity = paused ? 0.5 : 1;
            activityText.ToolTip = (countdown ? "Timer" : "Stopwatch") + (paused ? " (paused)" : "") + ": open Clock";
        }

        /// <summary>Wakes just as the shown second changes, only while a timer or stopwatch is running.</summary>
        void ScheduleActivityTick()
        {
            activityTick.Stop();
            if (!timerShowing) return;
            double ms;
            if (ClockService.State == TimerState.Running) ms = ClockService.Remaining.TotalMilliseconds % 1000;
            else if (ClockService.State != TimerState.Paused && ClockService.WatchRunning) ms = 1000 - ClockService.Elapsed.TotalMilliseconds % 1000;
            else return; // paused: nothing changes
            activityTick.Interval = TimeSpan.FromMilliseconds(Math.Max(20, ms + 15));
            activityTick.Start();
        }

        /// <summary>Lyrics in the notch are on and the song has synced lyrics (whether or not a line is being sung).</summary>
        bool LyricsCandidate
        {
            get { return idleLyricsOn && Lyrics.Enabled && Lyrics.Available && Lyrics.Synced && Lyrics.Lines != null && Media.Playing && showMusic; }
        }

        /// <summary>
        /// The line being sung, or null when there isn't one: before the first line (an intro) or in
        /// an instrumental break of 4 s or more. Then the notch keeps its normal size and shows the
        /// time; it widens again when the singing starts. A short break shows a note instead.
        /// </summary>
        string CurrentLyric()
        {
            if (!LyricsCandidate) return null;
            int i = Lyrics.LineAt(Media.CurrentPosition);
            if (i < 0) return null;
            if (Lyrics.Lines[i].Text.Length > 0) return Lyrics.Lines[i].Text;
            bool longBreak = i + 1 >= Lyrics.Lines.Count || (Lyrics.Lines[i + 1].At - Lyrics.Lines[i].At).TotalSeconds >= 4;
            return longBreak ? null : "\u266A";
        }

        /// <summary>Shows the line being sung in the idle notch, and wakes when the next one starts.</summary>
        void UpdateLyricLine()
        {
            lyricLineTick.Stop();
            if (!LyricsCandidate) return;
            TimeSpan pos = Media.CurrentPosition;
            int i = Lyrics.LineAt(pos);
            string text = CurrentLyric();
            if (lyricsShowing && text != null && text != lyricShown) ShowLyricLine(text);
            int next = i + 1;
            if (next >= Lyrics.Lines.Count) return;
            double ms = (Lyrics.Lines[next].At - pos).TotalMilliseconds - Lyrics.AheadMs + 15;
            lyricLineTick.Interval = TimeSpan.FromMilliseconds(Math.Max(30, Math.Min(10000, ms)));
            lyricLineTick.Start();
        }

        /// <summary>
        /// The next lyric line: the current one rises and fades out while the new one rises into place
        /// and fades in (like the Music tab's lyrics scrolling, one line at a time).
        /// </summary>
        void ShowLyricLine(string text)
        {
            lyricShown = text;
            TextBlock outgoing = lyricLines[lyricFront];
            lyricFront = 1 - lyricFront;
            TextBlock incoming = lyricLines[lyricFront];
            TranslateTransform outShift = lyricShifts[1 - lyricFront], inShift = lyricShifts[lyricFront];
            incoming.MaxWidth = Math.Max(120, TargetWidth() - 2 * (MusicSize + 30));
            incoming.Text = text;
            lyricHost.ToolTip = text;
            const double Rise = 12;
            if (Ui.ReduceMotion || lyricHost.Opacity < 0.01)
            {
                // Not on screen (or no animations): just swap.
                outgoing.BeginAnimation(OpacityProperty, null); outgoing.Opacity = 0;
                incoming.BeginAnimation(OpacityProperty, null); incoming.Opacity = 1;
                outShift.BeginAnimation(TranslateTransform.YProperty, null);
                inShift.BeginAnimation(TranslateTransform.YProperty, null); inShift.Y = 0;
                return;
            }
            Fade(outgoing, outShift, 1, 0, 0, -Rise, 0, 300);
            Fade(incoming, inShift, 0, 1, Rise, 0, 90, 380);
        }

        /// <summary>Animates a lyric line's opacity and rise together (a soft ease out).</summary>
        static void Fade(TextBlock line, TranslateTransform shift, double fromOpacity, double toOpacity, double fromY, double toY, int delayMs, int ms)
        {
            IEasingFunction ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan begin = TimeSpan.FromMilliseconds(delayMs), length = TimeSpan.FromMilliseconds(ms);
            line.BeginAnimation(OpacityProperty, new DoubleAnimation(fromOpacity, toOpacity, length) { BeginTime = begin, EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, toY, length) { BeginTime = begin, EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        }

        // ================================================================ quick note

        /// <summary>Registers the quick note shortcut (notch.ini [Notes] QuickNoteShortcut; empty = off).</summary>
        void RegisterQuickNoteShortcut()
        {
            if (hwnd == IntPtr.Zero) return;
            UnregisterHotKey(hwnd, QuickNoteHotkey);
            Shortcut sc;
            if (!Shortcut.TryParse(Settings.Get("Notes", "QuickNoteShortcut", DefaultQuickNoteShortcut), out sc)) return;
            uint mods = 0x4000; // MOD_NOREPEAT
            if (sc.Alt) mods |= 1;
            if (sc.Ctrl) mods |= 2;
            if (sc.Shift) mods |= 4;
            if (sc.Win) mods |= 8;
            QuickNoteShortcutWorks = RegisterHotKey(hwnd, QuickNoteHotkey, mods, (uint)KeyInterop.VirtualKeyFromKey(sc.Key));
        }

        /// <summary>False if Windows refused the shortcut (another app already uses it).</summary>
        public bool QuickNoteShortcutWorks { get; private set; }

        void BuildQuickNoteRow()
        {
            quickNoteRow.HorizontalAlignment = HorizontalAlignment.Stretch;
            quickNoteRow.Margin = new Thickness(18, 0, 18, 0);
            quickNoteRow.Visibility = Visibility.Collapsed;
            quickNoteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            quickNoteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock icon = Ui.Glyph("\uE70B", 13, Ui.TextSecondary);
            icon.Margin = new Thickness(0, 0, 8, 0);
            quickNoteRow.Children.Add(icon);
            quickNoteBox = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.Text, CaretBrush = Ui.Text,
                SelectionBrush = Ui.TextSecondary, FontFamily = Ui.TextFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0)
            };
            TextBlock hint = Ui.Label("Quick note \u2014 Enter adds it to Quick notes, Esc closes", 13, Ui.TextFaint);
            hint.IsHitTestVisible = false;
            Grid.SetColumn(quickNoteBox, 1);
            Grid.SetColumn(hint, 1);
            quickNoteRow.Children.Add(quickNoteBox);
            quickNoteRow.Children.Add(hint);
            quickNoteBox.TextChanged += delegate { hint.Visibility = quickNoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            quickNoteBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveQuickNote(); }
                else if (e.Key == Key.Escape) { e.Handled = true; CloseQuickNote(); }
            };
        }

        /// <summary>The shortcut was pressed: the notch shows a one-line box, ready to type in.</summary>
        void OpenQuickNote()
        {
            if (hiddenForFullscreen) return;
            if (state == State.Expanded) ClosePanel();
            if (alertTimer.IsEnabled) EndAlert();
            quickNoteOpen = true;
            quickNoteRow.Visibility = Visibility.Visible;
            Ui.Animate(quickNoteRow, OpacityProperty, 1, FadeMs);
            SetState(State.Idle); // hides the time, stats and music (see "alerting"), widens, stays down
            Activate();
            quickNoteBox.Focus();
            Keyboard.Focus(quickNoteBox);
            quickNoteBox.SelectAll();
        }

        void CloseQuickNote()
        {
            if (!quickNoteOpen) return;
            quickNoteOpen = false; // anything typed stays for next time
            quickNoteRow.Visibility = Visibility.Collapsed;
            quickNoteRow.Opacity = 0;
            SetState(shape.IsMouseOver ? State.Hover : State.Idle);
        }

        /// <summary>Adds the line to "Quick notes.md" in the notes folder (created if needed), newest at the bottom.</summary>
        void SaveQuickNote()
        {
            string text = quickNoteBox.Text.Trim();
            if (text.Length == 0) { CloseQuickNote(); return; }
            string error = null;
            try
            {
                NotesVault.Ensure();
                string file = System.IO.Path.Combine(NotesVault.Folder, "Quick notes.md");
                string line = "- " + DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture) + ", " + Ui.Time(DateTime.Now) + " \u2014 " + text.Replace("\r", " ").Replace("\n", " ") + "\r\n";
                if (!System.IO.File.Exists(file)) line = "# Quick notes\r\n\r\n" + line;
                System.IO.File.AppendAllText(file, line, new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex) { error = ex.Message; }
            if (error == null) quickNoteBox.Text = "";
            CloseQuickNote();
            ShowAlert(error == null ? "Added to Quick notes" : "Couldn't save the note: " + error);
        }

        // ================================================================ volume, brightness and gestures

        void OnVolumeChanged()
        {
            bool muted;
            int v = Audio.GetVolume(out muted);
            if (v < 0 || (v == lastVolume && muted == lastMuted)) return; // e.g. another app's session, not the master
            lastVolume = v;
            lastMuted = muted;
            ShowLevel(true, v, muted);
        }

        /// <summary>
        /// The volume or brightness indicator, at the notch's normal size: icon, slim bar, percent.
        /// Stays up while the level keeps changing. Not while the panel is open (it has its own sliders).
        /// </summary>
        void ShowLevel(bool volume, int percent, bool muted)
        {
            if (!levelOn || !levelReady || state == State.Expanded || hiddenForFullscreen) return;
            if (alertTimer.IsEnabled && !peekShowing && !levelShowing) return; // a reminder is showing: it wins
            levelGlyph.Text = !volume ? "\uE706" : muted || percent == 0 ? "\uE74F" : percent < 34 ? "\uE993" : percent < 67 ? "\uE994" : "\uE995";
            levelText.Text = muted ? "Off" : percent + "%";
            levelText.Foreground = muted ? Ui.TextSecondary : Ui.Text;
            levelFill.Opacity = muted ? 0.35 : 1;
            double w = LevelBarWidth * Math.Max(0, Math.Min(100, percent)) / 100.0;
            if (levelShowing) Ui.Animate(levelFill, WidthProperty, w, 120); else levelFill.Width = w;
            alertRow.ToolTip = (volume ? "Volume " : "Brightness ") + levelText.Text;
            bool already = levelShowing && alertTimer.IsEnabled;
            alertBell.Visibility = Visibility.Collapsed;
            alertPeek.Visibility = Visibility.Collapsed;
            alertLevel.Visibility = Visibility.Visible;
            levelShowing = true;
            peekShowing = false;
            alertTimer.Interval = LevelLength;
            if (already) { alertTimer.Stop(); alertTimer.Start(); return; } // just keep it up a little longer
            ShowAlertCore(false);
        }

        /// <summary>Scroll on the notch: volume up or down; sideways or with Shift: next / previous song.</summary>
        bool OnNotchWheel(int delta, bool sideways)
        {
            // With the panel open, only the notch's top row (the panel's own content scrolls).
            if (state == State.Expanded && !topRow.IsMouseOver && !musicLayer.IsMouseOver) return false;
            if (sideways) { Skip(delta < 0); return true; }
            bool muted;
            int v = Audio.GetVolume(out muted);
            if (v < 0) return false;
            int step = Math.Max(1, (int)Math.Round(Math.Abs(delta) / 120.0 * 2));
            Audio.SetVolume(Math.Max(0, Math.Min(100, v + (delta > 0 ? step : -step))));
            return true;
        }

        /// <summary>Next (or previous) song, at most every 0.7 s so one swipe doesn't skip several.</summary>
        void Skip(bool next)
        {
            if (!Media.HasSession || (DateTime.UtcNow - lastSkip).TotalMilliseconds < 700) return;
            lastSkip = DateTime.UtcNow;
            if (next) Media.Next(); else Media.Previous();
        }

        IntPtr SidewaysScroll(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            if (msg == WM_HOTKEY && wParam.ToInt32() == QuickNoteHotkey) { OpenQuickNote(); handled = true; return IntPtr.Zero; }
            const int WM_MOUSEHWHEEL = 0x020E;
            if (msg != WM_MOUSEHWHEEL || !(shape.IsMouseOver || musicLayer.IsMouseOver)) return IntPtr.Zero;
            if (state == State.Expanded && !topRow.IsMouseOver && !musicLayer.IsMouseOver) return IntPtr.Zero;
            int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            Skip(delta > 0); // tilt right / swipe left: next
            handled = true;
            return IntPtr.Zero;
        }

        /// <summary>A new song started: briefly show its cover, title and artist (Settings > Live activities).</summary>
        void CheckSongPeek()
        {
            string key = Media.HasSession && Media.Title.Length > 0 ? Media.Title + "|" + Media.Artist : "";
            if (key == lastSongKey) { if (peekShowing) FillPeek(); return; } // e.g. the cover arrived
            lastSongKey = key;
            // Not for what's already playing when Notch starts.
            if (key.Length == 0 || !songPeekOn || (DateTime.UtcNow - startedAt).TotalSeconds < 6) return;
            if (state != State.Idle || hiddenForFullscreen) return;
            if (alertTimer.IsEnabled && !peekShowing && !levelShowing) return; // a reminder is showing: it wins
            FillPeek();
            alertBell.Visibility = Visibility.Collapsed;
            alertPeek.Visibility = Visibility.Visible;
            alertLevel.Visibility = Visibility.Collapsed;
            peekShowing = true;
            levelShowing = false;
            alertTimer.Interval = PeekLength;
            ShowAlertCore(false);
        }

        void FillPeek()
        {
            if (Media.Cover != null)
            {
                peekCover.Background = new ImageBrush(Media.Cover) { Stretch = Stretch.UniformToFill };
                peekGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                peekCover.Background = Ui.Control;
                peekGlyph.Visibility = Visibility.Visible;
            }
            peekTitle.Text = Media.Title;
            // Apple Music sends "Artist \u2014 Album": the peek shows just the artist.
            string artist = Media.Artist;
            int dash = artist.IndexOf(" \u2014 ", StringComparison.Ordinal);
            if (dash > 0) artist = artist.Substring(0, dash);
            peekArtist.Text = artist.Length > 0 ? "  \u00B7  " + artist : "";
            // Fit the notch's normal width: the title gets most of the room, the artist the rest.
            double room = Math.Max(80, IdleBaseWidth - 2 * 16 - MusicSize - 10);
            peekTitle.MaxWidth = room * (peekArtist.Text.Length > 0 ? 0.6 : 1);
            peekArtist.MaxWidth = room * 0.4;
        }

        /// <summary>
        /// While the Music tab is open (and music is showing), the top row's small cover and bars
        /// fade out, since the tab shows them; they fade back in on another tab or when the panel
        /// closes.
        /// </summary>
        void SyncMusicHandoff(bool animate)
        {
            // The Music tab and Home both show the player: hide the notch's own little cover and bars meanwhile.
            FrameworkElement tabView = MusicTabView(), homeView = HomeTabView();
            bool inTab = state == State.Expanded && showMusic && currentView != null && (currentView == tabView || currentView == homeView);
            if (inTab == handedOff) return;
            handedOff = inTab;
            int ms = animate ? FadeMs : 0;
            Ui.Animate(musicCover, OpacityProperty, inTab ? 0 : 1, ms);
            Ui.Animate(musicBars, OpacityProperty, inTab ? 0 : 1, ms);
        }

        FrameworkElement HomeTabView()
        {
            int i = Array.FindIndex(tabs, t => t is Tabs.HomeTab);
            return i < 0 ? null : tabViews[i];
        }

        FrameworkElement MusicTabView()
        {
            int i = Array.FindIndex(tabs, t => t is Tabs.MusicTab);
            return i < 0 ? null : tabViews[i];
        }

        // ================================================================ drag and drop

        void OnDragOver(object sender, DragEventArgs e)
        {
            dragLeaveTimer.Stop();
            string[] files = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            if (files == null || files.Length == 0) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            // Only .exe files or shortcuts: add them to Apps. Anything else: save it with Files.
            bool toApps = Tabs.AppsTab.AreApps(files);
            int index = Array.FindIndex(tabs, t => toApps ? t is Tabs.AppsTab : t is Tabs.FilesTab);
            if (index < 0) return;
            if (state != State.Expanded) { openedByDrag = true; currentTab = index; SetState(State.Expanded); }
            if (currentView != tabViews[index]) ShowTab(index, false);
            if (toApps) { Tabs.AppsTab at = AppsTabInstance(); if (at != null) at.SetDragActive(true); return; }
            Tabs.FilesTab ft = FilesTabInstance();
            if (ft != null) ft.SetDragActive(true, files);
        }

        async void OnDrop(object sender, DragEventArgs e)
        {
            dragLeaveTimer.Stop();
            openedByDrag = false;
            e.Handled = true;
            string[] files = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            if (Tabs.AppsTab.AreApps(files))
            {
                Tabs.AppsTab at = AppsTabInstance();
                if (at != null) at.AddDropped(files);
                return;
            }
            Tabs.FilesTab ft = FilesTabInstance();
            if (ft != null) ft.SetDragActive(false, null);
            if (files == null || files.Length == 0)
            {
                if (ft != null) ft.ShowStatus("Only files and folders can be saved (this was something else, like text or a web image that isn't a file).", true);
                return;
            }
            e.Effects = DragDropEffects.Copy;
            if (ft != null) ft.ShowStatus("Saving " + (files.Length == 1 ? System.IO.Path.GetFileName(files[0]) : files.Length + " items") + "…", false);
            FileShelf.Result r = await FileShelf.SaveAsync(files);
            string where = System.IO.Path.GetFileName(r.Folder.TrimEnd('\\'));
            string msg = r.Saved > 0 ? "Saved " + (r.Saved == 1 ? "1 item" : r.Saved + " items") + " to " + where : "Nothing was saved";
            if (r.Failed.Count > 0) msg += ". Couldn't save: " + string.Join(", ", r.Failed);
            if (ft != null) ft.ShowStatus(msg, r.Failed.Count > 0);
            if (state != State.Expanded) ShowAlert(msg);
        }

        Tabs.AppsTab AppsTabInstance()
        {
            foreach (PanelTab t in tabs) { Tabs.AppsTab a = t as Tabs.AppsTab; if (a != null) return a; }
            return null;
        }

        Tabs.FilesTab FilesTabInstance()
        {
            foreach (PanelTab t in tabs) { Tabs.FilesTab f = t as Tabs.FilesTab; if (f != null) return f; }
            return null;
        }

        /// <summary>Opens the panel on the Music tab (clicking the cover or the bars).</summary>
        void OpenMusicTab() { OpenTab(typeof(Tabs.MusicTab)); }

        /// <summary>True while the panel is open.</summary>
        public bool PanelOpen { get { return state == State.Expanded; } }

        /// <summary>Opens the panel on the tab of the given type.</summary>
        public void OpenTab(Type tabType)
        {
            int index = Array.FindIndex(tabs, t => t.GetType() == tabType);
            if (index < 0) return;
            if (state != State.Expanded)
            {
                currentTab = index;
                SetState(State.Expanded);
            }
            if (currentView != tabViews[index]) ShowTab(index, false);
        }

        void BuildAlertRow()
        {
            alertRow.HorizontalAlignment = HorizontalAlignment.Center;
            alertRow.Opacity = 0;
            alertRow.IsHitTestVisible = false;
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
            p.Children.Add(Ui.Glyph(Ui.GBell, 13, Ui.Text));
            alertText = Ui.Label("", 13, Ui.Text, FontWeights.SemiBold);
            alertText.Margin = new Thickness(8, 0, 0, 0);
            p.Children.Add(alertText);
            alertRow.Children.Add(p);
            alertBell = p;

            // The song-change peek: cover, title · artist.
            alertPeek = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 0, 16, 0), Visibility = Visibility.Collapsed };
            peekGlyph = Ui.Glyph(Ui.GMusic, 11, Ui.TextFaint);
            peekCover = new Border { Width = MusicSize, Height = MusicSize, CornerRadius = new CornerRadius(6), Background = Ui.Control, Child = peekGlyph, VerticalAlignment = VerticalAlignment.Center };
            alertPeek.Children.Add(peekCover);
            peekTitle = Ui.Label("", 13, Ui.Text, FontWeights.SemiBold);
            peekTitle.Margin = new Thickness(10, 0, 0, 0);
            alertPeek.Children.Add(peekTitle);
            peekArtist = Ui.Label("", 13, Ui.TextSecondary);
            alertPeek.Children.Add(peekArtist);
            alertRow.Children.Add(alertPeek);

            // The volume / brightness indicator.
            alertLevel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
            levelGlyph = Ui.Glyph("\uE767", 13, Ui.Text);
            levelGlyph.Width = 18;
            alertLevel.Children.Add(levelGlyph);
            Grid bar = new Grid { Width = LevelBarWidth, Height = 5, Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = Ui.ControlHover });
            levelFill = new Border { CornerRadius = new CornerRadius(2.5), Background = Ui.Text, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Children.Add(levelFill);
            alertLevel.Children.Add(bar);
            levelText = Ui.Label("", 12.5, Ui.Text, FontWeights.SemiBold);
            levelText.Width = 30;
            levelText.TextAlignment = TextAlignment.Right;
            alertLevel.Children.Add(levelText);
            alertRow.Children.Add(alertLevel);
        }

        void UpdateClock()
        {
            string t;
            try { t = DateTime.Now.ToString(timeFormat, CultureInfo.CurrentCulture); }
            catch (FormatException) { t = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture); }
            timeText.Text = t;
            // Next tick just after the next minute boundary (or second, if the format shows seconds).
            DateTime now = DateTime.Now;
            int ms = timeFormat.IndexOf('s') >= 0 ? 1000 - now.Millisecond + 20 : 60000 - (now.Second * 1000 + now.Millisecond) + 20;
            clockTimer.Interval = TimeSpan.FromMilliseconds(ms);
            clockTimer.Start();
        }

        void RefreshStats()
        {
            SystemStats.SampleIfStale();
            RefreshExtraStats();
            if (dateText != null) dateText.Text = DateTime.Now.ToString("ddd d", CultureInfo.CurrentCulture);
            cpuText.Text = double.IsNaN(SystemStats.Cpu) ? "–" : Math.Round(SystemStats.Cpu) + "%";
            ramText.Text = double.IsNaN(SystemStats.Ram) ? "–" : Math.Round(SystemStats.Ram) + "%";
            if (!SystemStats.HasBattery)
            {
                batteryIcon.Set(-1, false);
                batteryText.Text = "No battery";
                batteryText.Foreground = Ui.TextFaint;
            }
            else
            {
                batteryIcon.Set(SystemStats.Battery, SystemStats.Charging);
                batteryText.Text = SystemStats.Battery >= 0 ? SystemStats.Battery + "%" : "Unknown";
                batteryText.Foreground = Ui.Text;
            }
            if (double.IsNaN(SystemStats.Cpu))
            {
                // CPU needs two samples: take the second one shortly, then every 2 s.
                DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; // past SampleIfStale's 0.8 s
                t.Tick += delegate { t.Stop(); if (state != State.Idle) RefreshStats(); };
                t.Start();
            }
        }

        /// <summary>The hover row's optional items; GPU and disk are only read if a spot shows them.</summary>
        void RefreshExtraStats()
        {
            if (Shows("event")) UpdateEventText();
            if (Shows("playing")) UpdatePlayingText();
            bool gpu = Shows("gpu"), disk = Shows("disk");
            if ((gpu || disk) && !slowStatsBusy) RefreshSlowStats(gpu, disk);
        }

        /// <summary>GPU and disk come from performance counters: read them off the UI thread.</summary>
        async void RefreshSlowStats(bool gpu, bool disk)
        {
            slowStatsBusy = true;
            System.Collections.Generic.List<GpuInfo> gpus = null;
            double diskActive = double.NaN;
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    if (gpu) { try { gpus = GpuStats.Sample(); } catch (Exception) { gpus = null; } }
                    if (disk) diskActive = DiskStats.Sample();
                });
            }
            finally { slowStatsBusy = false; }
            if (gpu)
            {
                double top = double.NaN, temp = double.NaN;
                if (gpus != null)
                    foreach (GpuInfo g in gpus)
                    {
                        if (!double.IsNaN(g.Usage) && (double.IsNaN(top) || g.Usage > top)) top = g.Usage;
                        if (!double.IsNaN(g.TempC) && (double.IsNaN(temp) || g.TempC > temp)) temp = g.TempC;
                    }
                gpuText.Text = double.IsNaN(top) ? "\u2013" : Math.Round(top) + "%";
                ((FrameworkElement)gpuText.Parent).ToolTip = gpus == null || gpus.Count == 0 ? "GPU: not available"
                    : "GPU usage (the busiest GPU)" + (double.IsNaN(temp) ? "" : ", " + Math.Round(Weather.Unit == "F" ? temp * 9 / 5 + 32 : temp) + " \u00B0" + Weather.Unit);
            }
            if (disk) diskText.Text = double.IsNaN(diskActive) ? "\u2013" : Math.Round(diskActive) + "%";
        }

        /// <summary>The next timed calendar item today (e.g. "14:30 Dentist"), or a faint "Nothing today".</summary>
        void UpdateEventText()
        {
            DateTime now = DateTime.Now;
            Notch.Services.CalendarItem next = null;
            foreach (Notch.Services.CalendarItem i in CalendarStore.On(now.Date))
            {
                if (i.Time.Length == 0 || i.When < now) continue;
                if (next == null || i.When < next.When) next = i;
            }
            eventText.Text = next == null ? "Nothing today" : Ui.Time(next.When) + "  " + next.Text;
            eventText.Foreground = next == null ? Ui.TextFaint : Ui.Text;
            ((FrameworkElement)eventText.Parent).ToolTip = next == null ? "No more timed items in the calendar today" : next.Text + " at " + Ui.Time(next.When);
        }

        void UpdatePlayingText()
        {
            bool has = Media.HasSession && Media.Title.Length > 0;
            playingText.Text = has ? Media.Title : "Nothing playing";
            playingText.Foreground = has ? Ui.Text : Ui.TextFaint;
            ((FrameworkElement)playingText.Parent).ToolTip = has ? Media.Title + (Media.Artist.Length > 0 ? " - " + Media.Artist : "") : "Nothing playing";
        }

        void UpdateWeatherText()
        {
            if (weatherText == null) return;
            FrameworkElement holder = (FrameworkElement)weatherText.Parent;
            if (Weather.Problem != null)
            {
                weatherSymbol.Text = "";
                weatherSymbol.Visibility = Visibility.Collapsed;
                weatherText.Text = Weather.Problem;
                weatherText.Foreground = Ui.TextFaint;
                holder.ToolTip = "Weather: " + Weather.Problem;
            }
            else
            {
                weatherSymbol.Text = Weather.Symbol(Weather.Code);
                weatherSymbol.Visibility = Visibility.Visible;
                weatherText.Text = Math.Round(Weather.TemperatureC) + "°" + Weather.Unit;
                weatherText.Foreground = Ui.Text;
                holder.ToolTip = (Weather.Place.Length > 0 ? Weather.Place + ": " : "")
                    + Weather.Describe(Weather.Code) + ", " + Weather.TemperatureC.ToString("0.0", CultureInfo.CurrentCulture) + " °" + Weather.Unit;
            }
        }

        // ================================================================ alerts (reminders)

        /// <summary>Briefly widens the notch to show a message (e.g. a reminder that's due).</summary>
        public void ShowAlert(string text) { ShowAlert(text, false); }

        /// <summary>As ShowAlert; with pulse, the message gently pulses a few times (timer and alarm).</summary>
        public void ShowAlert(string text, bool pulse)
        {
            alertText.Text = text;
            alertBell.Visibility = Visibility.Visible;
            alertPeek.Visibility = Visibility.Collapsed;
            alertLevel.Visibility = Visibility.Collapsed;
            peekShowing = levelShowing = false;
            alertTimer.Interval = AlertLength;
            ShowAlertCore(pulse);
        }

        void ShowAlertCore(bool pulse)
        {
            alertTimer.Stop();
            alertTimer.Start();
            UpdateRetract(false); // reminders drop the notch down even while it's hidden
            if (state == State.Idle) MorphWidth(TargetWidth(), MorphMs);
            Ui.Animate(timeText, OpacityProperty, 0, FadeMs);
            Ui.Animate(hoverRow, OpacityProperty, 0, FadeMs);
            Ui.Animate(musicLayer, OpacityProperty, 0, FadeMs);
            Ui.Animate(lyricHost, OpacityProperty, 0, FadeMs);
            Ui.Animate(alertRow, OpacityProperty, 1, FadeMs);
            if (pulse && !Ui.ReduceMotion)
            {
                DoubleAnimation a = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(500))
                {
                    BeginTime = TimeSpan.FromMilliseconds(FadeMs + 150), AutoReverse = true, RepeatBehavior = new RepeatBehavior(3),
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                alertRow.BeginAnimation(OpacityProperty, a, HandoffBehavior.Compose);
            }
        }

        void EndAlert()
        {
            alertTimer.Stop();
            peekShowing = levelShowing = false;
            Ui.Animate(alertRow, OpacityProperty, 0, FadeMs);
            SetState(state); // restore the normal content for the current state
        }

        // ================================================================ panel

        void BuildPanel()
        {
            panelBody.Margin = new Thickness(PanelPadding, 6, PanelPadding, PanelPadding);
            panelBody.Opacity = 0;
            panelBody.Visibility = Visibility.Collapsed;

            // Header: tab icons on the left; ChatGPT / Claude quick actions and settings on the right.
            header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            panelBody.Children.Add(header);
            tabIndicator.RenderTransform = tabIndicatorShift;
            Grid.SetColumnSpan(tabIndicator, 2);
            header.Children.Add(tabIndicator); // first, so it sits behind the icons
            // The gear is right-aligned, so it moves when the panel changes width: keep the highlight on it.
            header.SizeChanged += delegate { if (selectedButton == settingsButton) MoveTabIndicator(false); };

            tabs = TabList.Create();
            tabButtonList = new Pressable[tabs.Length];
            tabViews = new FrameworkElement[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                tabs[i].Host = this;
                Pressable b = RoundButton(tabs[i].Icon, tabs[i].Glyph, tabs[i].Title);
                b.Margin = new Thickness(0, 0, 2, 0);
                b.Click += delegate { ShowTab(index, false); };
                tabButtonList[i] = b;
                tabButtons.Children.Add(b);
            }
            header.Children.Add(tabButtons);

            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetColumn(actions, 1);
            SolidColorBrush gptBrush = new SolidColorBrush(IconGrey), claudeBrush = new SolidColorBrush(IconGrey);
            actions.Children.Add(LogoButton("ChatGPT", Ui.Logo(Ui.ChatGPTLogo, 17, gptBrush, "GPT"), gptBrush));
            actions.Children.Add(LogoButton("Claude", Ui.Logo(Ui.ClaudeSpark(), 18, claudeBrush), claudeBrush));
            settingsButton = RoundButton(Ui.TabSettings, Ui.GSettings, "Notch settings");
            settingsButton.Margin = new Thickness(2, 0, 0, 0);
            settingsButton.Click += delegate { ShowSettings(); };
            actions.Children.Add(settingsButton);
            header.Children.Add(actions);

            // The current view; the previous one fades out in the canvas behind it.
            contentHost.HorizontalAlignment = HorizontalAlignment.Left;
            contentHost.Children.Add(outgoing);
            panelBody.Children.Add(contentHost);

            // Message card (setup hints etc.) below the content; the panel grows to fit it.
            message.Visibility = Visibility.Collapsed;
            message.CornerRadius = new CornerRadius(16);
            message.Background = Ui.Control;
            message.Padding = new Thickness(14, 12, 14, 12);
            message.Margin = new Thickness(0, 12, 0, 0);
            panelBody.Children.Add(message);
        }

        /// <summary>
        /// A tab icon: a filled grey icon (lighter on hover, white when selected) with no background;
        /// the sliding grey square marks the selected one.
        /// </summary>
        Pressable RoundButton(Geometry shape, string glyph, string tooltip)
        {
            SolidColorBrush brush = new SolidColorBrush(IconGrey);
            FrameworkElement icon = shape != null ? Ui.FilledIcon(shape, 19, brush) : (FrameworkElement)Ui.Glyph(glyph, 15, brush);
            Pressable b = new Pressable
            {
                Width = TabButtonSize,
                Height = 34,
                ToolTip = tooltip,
                Child = icon,
                Tag = brush,
                Plain = true
            };
            b.SetColors(Brushes.Transparent, Brushes.Transparent);
            b.MouseEnter += delegate { Tint(b); };
            b.MouseLeave += delegate { Tint(b); };
            System.Windows.Automation.AutomationProperties.SetName(b, tooltip);
            return b;
        }

        /// <summary>Marks a tab icon (or the gear) as selected and slides the grey square behind it.</summary>
        void SelectButton(Pressable target, bool animate)
        {
            selectedButton = target;
            foreach (Pressable b in tabButtonList) Tint(b);
            Tint(settingsButton);
            MoveTabIndicator(animate);
        }

        void Tint(Pressable b)
        {
            SolidColorBrush brush = b.Tag as SolidColorBrush;
            if (brush == null) return;
            Color to = b == selectedButton ? IconSelected : b.IsMouseOver ? IconHover : IconGrey;
            if (Ui.ReduceMotion) { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
            else brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(to, TimeSpan.FromMilliseconds(180)));
        }

        void MoveTabIndicator(bool animate)
        {
            if (selectedButton == null) return;
            if (selectedButton.ActualWidth <= 0 || !header.IsAncestorOf(selectedButton))
            {
                // Not laid out yet (the panel is just opening): place it once it is.
                Dispatcher.BeginInvoke(new Action(() => { if (selectedButton != null && selectedButton.ActualWidth > 0) MoveTabIndicator(false); }), DispatcherPriority.Loaded);
                return;
            }
            double x = selectedButton.TranslatePoint(new Point(0, 0), header).X;
            bool first = tabIndicator.Opacity < 1;
            Ui.Animate(tabIndicatorShift, TranslateTransform.XProperty, x, animate && !first ? 300 : 0);
            tabIndicator.Opacity = 1;
        }

        /// <summary>The app's logo as a plain grey icon (lighter on hover), the same size as the tab icons.</summary>
        Pressable LogoButton(string app, FrameworkElement logo, SolidColorBrush brush)
        {
            Pressable b = new Pressable
            {
                Width = TabButtonSize,
                Height = 34,
                Margin = new Thickness(2, 0, 0, 0),
                ToolTip = "Open " + app + "'s quick chat",
                Child = logo,
                Tag = brush,
                Plain = true
            };
            b.SetColors(Brushes.Transparent, Brushes.Transparent);
            b.MouseEnter += delegate { Tint(b); };
            b.MouseLeave += delegate { Tint(b); };
            System.Windows.Automation.AutomationProperties.SetName(b, app);
            b.Click += delegate { QuickAction(app); };
            return b;
        }

        void ShowTab(int index, bool opening)
        {
            if (index < 0 || index >= tabs.Length) index = 0;
            if (shownTab != null) { shownTab.OnHidden(); shownTab = null; }
            if (!opening) HideMessage();
            currentTab = index;
            if (tabViews[index] == null) tabViews[index] = tabs[index].Build();
            ShowView(tabViews[index], opening);
            SelectButton(tabButtonList[index], !opening);
            shownTab = tabs[index];
            shownTab.OnShown();
        }

        void ShowSettings()
        {
            if (shownTab != null) { shownTab.OnHidden(); shownTab = null; }
            HideMessage();
            if (settingsView == null) settingsView = new SettingsView(this);
            settingsView.Load();
            ShowView(settingsView, false);
            SelectButton(settingsButton, true);
        }

        /// <summary>Cross-fades to a view and morphs the surface to its size.</summary>
        void ShowView(FrameworkElement view, bool opening)
        {
            view.Width = ViewWidth(view);
            view.HorizontalAlignment = HorizontalAlignment.Left;
            view.VerticalAlignment = VerticalAlignment.Top;
            if (view == currentView) return;

            FrameworkElement old = currentView;
            currentView = view;
            if (old != null)
            {
                contentHost.Children.Remove(old);
                if (opening || Ui.ReduceMotion) { /* panel was closed: nothing to fade */ }
                else
                {
                    // Keep it visible a moment in the canvas (which doesn't count towards the
                    // panel's size), fading out while the new view fades in.
                    old.IsHitTestVisible = false;
                    outgoing.Children.Add(old);
                    Ui.Animate(old, OpacityProperty, 0, 120);
                    DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
                    t.Tick += delegate { t.Stop(); if (old != currentView) outgoing.Children.Remove(old); };
                    t.Start();
                }
            }
            if (outgoing.Children.Contains(view)) outgoing.Children.Remove(view);
            view.IsHitTestVisible = true;
            view.BeginAnimation(OpacityProperty, null);
            contentHost.Children.Add(view);
            if (opening) view.Opacity = 1;
            else { view.Opacity = 0; Ui.Animate(view, OpacityProperty, 1, 220); }
            if (state == State.Expanded && !opening) MorphWidth(PanelWidthFor(view), MorphMs);
            if (state == State.Expanded) SyncMusicHandoff(true);
            UpdateArtFade();
        }



        // ================================================================ messages

        /// <summary>Shows a short message card below the panel content, with an optional action button.</summary>
        public void ShowMessage(string title, string body, string actionLabel, Action action)
        {
            if (state != State.Expanded) SetState(State.Expanded);
            StackPanel p = new StackPanel();
            Grid top = new Grid();
            top.Children.Add(Ui.Label(title, 13, Ui.Text, FontWeights.SemiBold));
            Pressable close = new Pressable { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Right, Child = Ui.Glyph(Ui.GClose, 9, Ui.Text), ToolTip = "Dismiss" };
            close.Click += delegate { HideMessage(); };
            top.Children.Add(close);
            p.Children.Add(top);
            TextBlock text = Ui.Label(body, 12, Ui.TextSecondary);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            text.Margin = new Thickness(0, 4, 0, 0);
            p.Children.Add(text);
            if (actionLabel != null && action != null)
            {
                Pressable b = new Pressable { Height = 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Label(actionLabel, 12, Ui.Text, FontWeights.SemiBold) };
                b.Click += delegate { HideMessage(); action(); };
                p.Children.Add(b);
            }
            message.Child = p;
            message.Visibility = Visibility.Visible;
            message.Opacity = 0;
            Ui.Animate(message, OpacityProperty, 1, 200);
        }

        public void HideMessage()
        {
            message.Visibility = Visibility.Collapsed;
            message.Child = null;
        }

        /// <summary>Opens the settings view (e.g. from a setup message).</summary>
        public void OpenSettings()
        {
            if (state != State.Expanded) SetState(State.Expanded);
            ShowSettings();
        }

        // ================================================================ quick actions

        void QuickAction(string app)
        {
            QuickActions.Run(app, this);
        }

        protected override void OnClosed(EventArgs e)
        {
            if (winEventHook != IntPtr.Zero) Native.UnhookWinEvent(winEventHook);
            base.OnClosed(e);
        }
    }
}
