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
        // Glass: a separate blur window sits just below the notch, matched to the surface while it changes shape.
        Glass backdrop;
        bool restackGlass;
        // Glass tracking (see OnShapeFrame).
        struct BlurShape { public bool Empty; public int L, T, R, B, TopR, BotR; }
        BlurShape shapePrev;
        bool shapeHooked, hasPrev;
        int shapeQuiet;
        string placedShape = "";
        readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<DateTime, BlurShape>> shapeHistory = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<DateTime, BlurShape>>();
        const int ShapeLagMs = 24;
        double PanelRadius { get { return Math.Round(26 * roundness); } }
        const int MorphMs = 380, FadeMs = 180;
        const double EdgeInset = 20, StatGap = 18; // hover row: distance from the notch's ends, and between items

        // The surface
        readonly Grid shape = new Grid();          // width animates; holds the ears and the body
        readonly Border body = new Border();       // the black surface; height animates
        readonly Path leftEar = new Path(), rightEar = new Path();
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
        readonly Border tabIndicator = new Border { Width = TabButtonSize, Height = 34, CornerRadius = new CornerRadius(12), Background = Ui.Frozen(Color.FromArgb(255, 58, 58, 62)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 0 };
        const double TabButtonSize = 34; // nine tabs plus three buttons fit the standard panel width
        static readonly Color IconGrey = Color.FromArgb(255, 130, 130, 136), IconHover = Color.FromArgb(255, 200, 200, 205), IconSelected = Colors.White;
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

            topRow.Background = Brushes.Transparent; // clickable
            topRow.Cursor = Cursors.Hand;
            BuildHoverRow();
            topRow.Children.Add(hoverRow);
            BuildAlertRow();
            topRow.Children.Add(alertRow);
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
            topRow.MouseLeftButtonUp += delegate { if (state == State.Expanded) ClosePanel(); else SetState(State.Expanded); };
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
            // Glass: keep the blurred area matched to the surface as it morphs.
            body.SizeChanged += delegate { KickShape(); };

            // ---- behaviour ----
            KeyDown += (s, e) => { if (e.Key == Key.Escape && state == State.Expanded) ClosePanel(); };
            Deactivated += delegate { if (state == State.Expanded && !KeepOpen) ClosePanel(); };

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
            Media.Changed += delegate { UpdateMusic(false); };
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
            // Ears only make sense when the surface touches the screen edge (and not on glass, which floats like a pill).
            leftEar.Visibility = rightEar.Visibility = offsetY > 0 || glassOn ? Visibility.Collapsed : Visibility.Visible;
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
            Ui.Animate(timeText, OpacityProperty, alertTimer.IsEnabled || (state == State.Idle && !idleClock) ? 0 : 1, 0);
            if (hwnd != IntPtr.Zero) { EnsureZOrder(); Reposition(); SetupFullscreenHook(); }
            ApplyRenderMode();
            UpdateGlass();
        }

        /// <summary>The surface fill and edge highlight for the current style at an opacity (0-100).</summary>
        void ApplySurface(int opacity)
        {
            Brush fill = Ui.SurfaceFor(style, opacity);
            body.Background = fill;
            leftEar.Fill = rightEar.Fill = fill;
            body.BorderBrush = edgeOn ? Ui.EdgeHighlight : null;
            // No line along the top where the notch meets the screen edge.
            body.BorderThickness = edgeOn ? new Thickness(1, offsetY > 0 || glassOn ? 1 : 0, 1, 1) : new Thickness(0);
        }

        /// <summary>
        /// Glass draws this window on the GPU: in software the notch's frames reached the screen
        /// later than Windows moved the blur, so the blur showed ahead of the surface while it
        /// morphed. Other styles keep software drawing (lighter for this window). Only possible
        /// when the process wasn't started in software-only mode (see Program; a restart applies it).
        /// </summary>
        void ApplyRenderMode()
        {
            HwndSource src = hwnd == IntPtr.Zero ? null : HwndSource.FromHwnd(hwnd);
            if (src == null || src.CompositionTarget == null) return;
            bool gpu = glassOn || Settings.Get("Notch", "Rendering", "Software").Equals("GPU", StringComparison.OrdinalIgnoreCase);
            RenderMode want = gpu ? RenderMode.Default : RenderMode.SoftwareOnly;
            if (src.CompositionTarget.RenderMode != want) src.CompositionTarget.RenderMode = want;
        }

        /// <summary>True when Glass can't use the GPU until Notch restarts (it started in software-only mode).</summary>
        public static bool GlassNeedsRestart
        {
            get { return RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly; }
        }

        /// <summary>Glass style: Windows blurs what's behind the notch (only within its shape).</summary>
        void UpdateGlass()
        {
            if (hwnd == IntPtr.Zero) return;
            if (glassOn)
            {
                if (backdrop == null) backdrop = new Glass();
                hasPrev = false;
                placedShape = "";
                restackGlass = true;
                KickShape();
            }
            else if (backdrop != null)
            {
                Unhook();
                backdrop.Dispose();
                backdrop = null;
                placedShape = "";
            }
        }

        /// <summary>The surface may be changing shape or moving: follow it frame by frame until it settles.</summary>
        void KickShape() { KickShape(true); }

        /// <param name="moving">False when nothing moved (only re-stacking the blur below the notch).</param>
        void KickShape(bool moving)
        {
            if (!glassOn || hwnd == IntPtr.Zero || backdrop == null) return;
            shapeQuiet = 0;
            if (!shapeHooked)
            {
                shapeHooked = true;
                CompositionTarget.Rendering += OnShapeFrame;
            }
        }

        void Unhook()
        {
            lastShapeFrame = DateTime.MinValue;
            if (!shapeHooked) return;
            shapeHooked = false;
            CompositionTarget.Rendering -= OnShapeFrame;
        }

        void HideBlur()
        {
            if (backdrop != null) backdrop.Hide();
            placedShape = "";
            hasPlacedBlur = false;
        }

        /// <summary>
        /// Once per drawn frame while the surface is changing: puts the blur under it. Windows moves
        /// the blur windows a frame or two before the notch's own drawing shows, so following the
        /// surface exactly made the blur run ahead of it. Instead, while it moves, the blur uses a
        /// slightly smaller shape: what fits inside the last two frames and the next one (guessed
        /// from how fast it's moving), so it never shows outside the surface. It uses coarser
        /// corner steps while moving (fewer windows to move), and the exact shape once it settles.
        /// Only runs while something changes; then it unhooks, so an idle notch costs nothing.
        /// </summary>
        void OnShapeFrame(object sender, EventArgs e)
        {
            if (backdrop == null) { Unhook(); return; }
            BlurShape cur = MeasureShape();
            if (cur.Empty)
            {
                hasPrev = false;
                shapeHistory.Clear();
                HideBlur();
                if (++shapeQuiet > 20) Unhook();
                return;
            }
            bool same = hasPrev && Same(cur, shapePrev);
            shapeQuiet = same ? shapeQuiet + 1 : 0;
            shapePrev = cur;
            hasPrev = true;

            // The notch's drawing reaches the screen well after its layout (measured: ~60 ms on
            // this software-rendered window), while Windows moves the blur at once. So while it
            // moves, the blur covers only what the surface has covered for the whole of the last
            // ShapeLagMs, and what it will still cover ShapeLagMs ahead at its current speed.
            DateTime now = DateTime.UtcNow;
            // A long gap since the last frame (the UI was busy, e.g. building the panel): the layout
            // has jumped ahead and the drawing will take a while to show it. Hold the blur back.
            if (lastShapeFrame != DateTime.MinValue && (now - lastShapeFrame).TotalMilliseconds > 45) blurHoldFrames = Math.Max(blurHoldFrames, BlurHoldFrames);
            lastShapeFrame = now;
            shapeHistory.Add(new System.Collections.Generic.KeyValuePair<DateTime, BlurShape>(now, cur));
            int drop = 0;
            while (drop < shapeHistory.Count - 1 && (now - shapeHistory[drop + 1].Key).TotalMilliseconds >= ShapeLagMs) drop++;
            if (drop > 0) shapeHistory.RemoveRange(0, drop);
            BlurShape oldest = shapeHistory[0].Value;
            BlurShape blur = cur;
            bool settled = true;
            foreach (System.Collections.Generic.KeyValuePair<DateTime, BlurShape> h in shapeHistory)
            {
                BlurShape s = h.Value;
                if (!Same(s, cur)) settled = false;
                blur.L = Math.Max(blur.L, s.L); blur.T = Math.Max(blur.T, s.T);
                blur.R = Math.Min(blur.R, s.R); blur.B = Math.Min(blur.B, s.B);
                blur.TopR = Math.Max(blur.TopR, s.TopR); blur.BotR = Math.Max(blur.BotR, s.BotR);
            }
            if (!settled)
            {
                // Ahead: where it will be if it keeps moving as it did over the history.
                blur.L = Math.Max(blur.L, cur.L + (cur.L - oldest.L)); blur.T = Math.Max(blur.T, cur.T + (cur.T - oldest.T));
                blur.R = Math.Min(blur.R, cur.R + (cur.R - oldest.R)); blur.B = Math.Min(blur.B, cur.B + (cur.B - oldest.B));
            }
            // History covering at least ShapeLagMs of standing still: the exact shape.
            settled = settled && (now - shapeHistory[0].Key).TotalMilliseconds >= ShapeLagMs * 0.9;
            // Just after the panel opens or a tab is shown, the first frames take longer to draw
            // (new content): don't let the blur grow past where it was until they're on screen.
            if (blurHoldFrames > 0) blurHoldFrames--;
            if ((blurHoldFrames > 0 || now < blurHoldUntil) && hasPlacedBlur)
            {
                blur.L = Math.Max(blur.L, placedBlur.L); blur.T = Math.Max(blur.T, placedBlur.T);
                blur.R = Math.Min(blur.R, placedBlur.R); blur.B = Math.Min(blur.B, placedBlur.B);
                blur.TopR = Math.Max(blur.TopR, placedBlur.TopR); blur.BotR = Math.Max(blur.BotR, placedBlur.BotR);
                settled = false;
            }

            string key = blur.L + "," + blur.T + "," + blur.R + "," + blur.B + "," + blur.TopR + "," + blur.BotR + (settled ? "" : "~");
            if (blur.R - blur.L <= 0 || blur.B - blur.T <= 0) { HideBlur(); hasPlacedBlur = false; }
            else if (key != placedShape || restackGlass)
            {
                backdrop.Place(hwnd, blur.L, blur.T, blur.R - blur.L, blur.B - blur.T, blur.TopR, blur.BotR, true, !settled);
                placedShape = key;
                placedBlur = blur;
                hasPlacedBlur = true;
                restackGlass = false;
            }
            if (shapeQuiet > 20 && settled) Unhook(); // still for about a third of a second
        }

        BlurShape placedBlur;
        bool hasPlacedBlur;
        DateTime blurHoldUntil, lastShapeFrame = DateTime.MinValue;
        int blurHoldFrames;
        const int BlurHoldMs = 120, BlurHoldFrames = 8;

        /// <summary>New content is about to be drawn (panel opening, tab shown): hold the blur back for a moment.</summary>
        void HoldBlur()
        {
            if (!glassOn) return;
            blurHoldUntil = DateTime.UtcNow.AddMilliseconds(BlurHoldMs);
            blurHoldFrames = BlurHoldFrames;
            KickShape();
        }

        static bool Same(BlurShape a, BlurShape b)
        {
            return a.L == b.L && a.T == b.T && a.R == b.R && a.B == b.B && a.TopR == b.TopR && a.BotR == b.BotR;
        }

        /// <summary>The surface's place on screen (device pixels) and corner radii; Empty if it isn't showing.</summary>
        BlurShape MeasureShape()
        {
            BlurShape none = new BlurShape { Empty = true };
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null || !IsVisible || !body.IsVisible) return none;
            Matrix m = src.CompositionTarget.TransformToDevice;
            Rect b = body.TransformToAncestor(this).TransformBounds(new Rect(0, 0, body.ActualWidth, body.ActualHeight));
            // Only the part inside the window (so nothing shows above the screen edge while it slides up).
            b.Intersect(new Rect(0, 0, ActualWidth, ActualHeight));
            Native.RECT win;
            if (b.IsEmpty || b.Width < 1 || b.Height < 1 || !Native.GetWindowRect(hwnd, out win)) return none;
            CornerRadius cr = body.CornerRadius;
            return new BlurShape
            {
                L = win.Left + Px(b.Left, m.M11), T = win.Top + Px(b.Top, m.M22),
                R = win.Left + Px(b.Right, m.M11), B = win.Top + Px(b.Bottom, m.M22),
                TopR = Px(cr.TopLeft, m.M11), BotR = Px(cr.BottomLeft, m.M11)
            };
        }

        static int Px(double dip, double scale) { return (int)Math.Round(dip * scale); }

        /// <summary>A quick preview while a Settings slider is dragged: opacity (0-100) and roundness (0-100).</summary>
        public void PreviewLook(int opacity, int roundnessPercent)
        {
            ApplySurface(opacity);
            roundness = Math.Max(0, Math.Min(100, roundnessPercent)) / 100.0;
            Ui.Morph(this, SurfaceRadiusProperty, state == State.Expanded ? PanelRadius : NotchRadius, 0);
            ApplyRadius();
            KickShape();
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
            ApplyRenderMode();
            UpdateGlass();
            ClipboardHistory.Start(hwnd, Dispatcher); // recent copies for the Notes tab (memory only)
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
            // Glass: stay full size. Growing the window as the panel opens delays its first frames,
            // and the blur (which Windows moves at once) would get ahead of the surface.
            if (glassOn) compact = false;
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
            KickShape();
            Ui.Morph(shape, WidthProperty, width, ms);
            Ui.Morph(hoverRow, WidthProperty, Math.Max(HoverTargetWidth, width), ms);
            PlaceMusic(width, ms);
        }

        /// <summary>The hover width, a little wider while music shows so the cover and bars fit beside the time.</summary>
        double HoverTargetWidth
        {
            get { return Math.Min(screenWidth - 2 * (EdgeMargin + Ear), hoverWidth + (showMusic ? MusicHoverExtra : 0)); }
        }

        double TargetWidth()
        {
            if (state == State.Expanded) return PanelWidthFor(currentView);
            if (state == State.Hover || alertTimer.IsEnabled) return HoverTargetWidth;
            return idleWidth + (showMusic ? MusicIdleExtra : 0);
        }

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
            restackGlass = true;
            KickShape(false); // nothing moved: keep the blur showing, just re-stack it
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
                        && !shape.IsMouseOver && !revealStrip.IsMouseOver && !musicLayer.IsMouseOver;
            if (want == retracted) return;
            retracted = want;
            island.IsHitTestVisible = !want;
            revealStrip.IsHitTestVisible = true;
            Ui.Animate(islandShift, TranslateTransform.YProperty, want ? -(offsetY + notchHeight + 4) : 0, instant ? 0 : MorphMs - 80);
            UpdateMusicLive();
            KickShape();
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
                HideBlur();
            }
            else if (!fullscreen && hiddenForFullscreen)
            {
                hiddenForFullscreen = false;
                Visibility = Visibility.Visible;
                restackGlass = true;
                KickShape();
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
            bool alerting = alertTimer.IsEnabled;
            Ui.Animate(timeText, OpacityProperty, alerting || (s == State.Idle && !idleClock) ? 0 : 1, fade);
            Ui.Animate(hoverRow, OpacityProperty, wide && !alerting ? 1 : 0, instant ? 0 : wide ? fade + 60 : fade - 60);
            hoverRow.IsHitTestVisible = wide;
            Ui.Animate(musicLayer, OpacityProperty, showMusic && !alerting ? 1 : 0, fade);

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
            restackGlass = true; // opening the panel brings the notch to the front: keep the blur right below it
            KickShape();
        }

        void OpenPanel(bool instant)
        {
            HoldBlur();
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
            LayoutHoverRow();
            UpdateWeatherText();
        }

        readonly System.Collections.Generic.Dictionary<string, FrameworkElement> stats = new System.Collections.Generic.Dictionary<string, FrameworkElement>();
        TextBlock dateText;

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

            MouseButtonEventHandler open = (s, e) => { e.Handled = true; OpenMusicTab(); };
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
                Color bottom = Ui.Mix(c.Value, Colors.Black, 0.45); // deep enough for the white controls on top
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
            // Settings > Music in the notch.
            musicCover.Visibility = musicCoverOn ? Visibility.Visible : Visibility.Hidden;
            musicBars.Visibility = musicBarsOn ? Visibility.Visible : Visibility.Hidden;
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
                showMusic = want;
                musicLayer.IsHitTestVisible = want;
                if (currentView != null) currentView.Width = ViewWidth(currentView);
                SyncMusicHandoff(false);
                Ui.Animate(musicLayer, OpacityProperty, want && !alertTimer.IsEnabled ? 1 : 0, FadeMs);
                MorphWidth(TargetWidth(), MorphMs);
            }
            UpdateMusicLive();
            UpdateArtFade();
        }

        /// <summary>The bars only animate while they can actually be seen.</summary>
        void UpdateMusicLive()
        {
            if (musicBars == null) return;
            musicBars.Live = showMusic && !retracted && !hiddenForFullscreen;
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
            alertTimer.Stop();
            alertTimer.Start();
            UpdateRetract(false); // reminders drop the notch down even while it's hidden
            if (state == State.Idle) MorphWidth(hoverWidth, MorphMs);
            Ui.Animate(timeText, OpacityProperty, 0, FadeMs);
            Ui.Animate(hoverRow, OpacityProperty, 0, FadeMs);
            Ui.Animate(musicLayer, OpacityProperty, 0, FadeMs);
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
            HoldBlur();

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
            Unhook();
            if (backdrop != null) backdrop.Dispose();
            base.OnClosed(e);
        }
    }
}
