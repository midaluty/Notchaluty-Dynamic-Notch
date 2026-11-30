using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Notch.Core;
using Notch.Services;
using Notch.UI.Tabs;

namespace Notch.UI
{
    /// <summary>
    /// The notch's settings (gear button), laid out like iOS Settings: grouped rounded cards with one
    /// row per setting (icon, name, short hint; its control on the right). Changes apply at once,
    /// so there's no Save button: switches when flipped, the location on Enter (or leaving the box),
    /// shortcuts as they're pressed. Everything else lives in notch.ini (Edit notch.ini, Reload).
    /// </summary>
    sealed class SettingsView : ScrollViewer
    {
        static readonly Brush SwitchOn = Ui.Frozen(Color.FromRgb(0x02, 0x7D, 0xFA)); // as Wi-Fi in Control Center
        static readonly Brush Card = Ui.Frozen(Ui.Ink(26));
        static readonly Brush Tile = Ui.Frozen(Ui.Ink(46));
        static readonly Brush Danger = Ui.Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));

        readonly NotchWindow host;
        readonly TextBox location = Field();
        readonly TextBox chatgptShortcut = ShortcutField();
        readonly TextBox claudeShortcut = ShortcutField();
        readonly TextBox quickNoteShortcut = ShortcutField();
        TextBlock quickNoteHint;
        readonly Switch startup = new Switch(), onTop = new Switch(), autoHide = new Switch();
        readonly Segmented animations = new Segmented("Auto", "On", "Off");
        readonly Segmented clock = new Segmented("24-hour", "12-hour");
        readonly Slider roundness = new Slider(), opacity = new Slider();
        readonly Segmented surfaceStyle = new Segmented("Black", "Graphite", "Glass");
        readonly Segmented theme = new Segmented("Dark", "Light");
        readonly Segmented textSize = new Segmented("Small", "Medium", "Large");
        Pressable restartPill;
        readonly Segmented idleSize = new Segmented("Small", "Medium", "Large");
        readonly Switch edge = new Switch(), floating = new Switch(), idleClock = new Switch(), lyrics = new Switch();
        readonly Switch songPeek = new Switch(), idleLyrics = new Switch(), timerInNotch = new Switch(), levelInNotch = new Switch();
        readonly Segmented lyricsTiming = new Segmented("\u22120.5 s", "0", "+0.5 s", "+1 s");
        static readonly int[] LyricsOffsets = { -500, 0, 500, 1000 };
        static readonly double[] IdleWidths = { 0.09, 0.125, 0.16 };
        readonly Pressable[] hoverSpots = new Pressable[4];
        readonly Switch musicCover = new Switch(), musicBars = new Switch(), musicTint = new Switch();
        readonly Segmented units = new Segmented("°C", "°F"), weatherEvery = new Segmented("15 min", "30 min", "1 hr");
        readonly Switch showClaude = new Switch(), showChatGpt = new Switch();
        readonly Segmented aiEvery = new Segmented("1 min", "2 min", "5 min", "10 min");
        static readonly string[] HoverKeys = { "cpu", "ram", "gpu", "disk", "battery", "weather", "date", "event", "playing", "none" };
        static readonly string[] HoverNames = { "CPU", "RAM", "GPU", "Disk", "Battery", "Weather", "Date", "Next event", "Now playing", "Nothing" };
        FrameworkElement onTopRow, notesRow;
        TextBlock onTopHint, notesHint;
        Pressable notesReset;
        bool loading;

        public SettingsView(NotchWindow host)
        {
            this.host = host;
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            Focusable = false;
            StackPanel p = new StackPanel();
            Content = p;

            TextBlock title = Ui.Label("Settings", 17, Ui.Text, FontWeights.Bold);
            title.Margin = new Thickness(2, 0, 0, 10);
            p.Children.Add(title);

            // ---- General
            p.Children.Add(Group("General",
                SettingRow("\uE7E8", "Start with Windows", "Opens Notch when you sign in", startup),
                SettingRow("\uE70E", "Auto-hide", "Slides out of view while an app is in front", autoHide),
                onTopRow = SettingRow("\uE718", "Always on top", "", onTop),
                SettingRow("\uE945", "Animations", "Auto follows Windows' animation setting", animations),
                SettingRow("\uE823", "Clock", "Times in the notch and across the tabs", clock)));
            onTopHint = (TextBlock)onTopRow.Tag;

            // ---- Appearance
            // Theme: picked at start-up, so a change shows a Restart button beside the choice.
            restartPill = Pill("\uE72C", "Restart", Ui.Text);
            restartPill.ToolTip = "Restart Notch to switch theme";
            restartPill.Visibility = Visibility.Collapsed;
            restartPill.Click += delegate { Program.Restart(); };
            StackPanel themeControls = new StackPanel { Orientation = Orientation.Horizontal };
            themeControls.Children.Add(restartPill);
            themeControls.Children.Add(theme);
            p.Children.Add(Group("Appearance",
                SettingRow("\uE793", "Theme", "Dark or light surface and text (restarts Notch)", themeControls),
                SettingRow("\uE8D2", "Text size", "In the notch and the panel (restarts Notch)", textSize),
                SettingRow("\uE790", "Style", "Glass: a frosted, see-through tint", surfaceStyle),
                SettingRow("\uE91F", "Roundness", "How rounded the notch and panel corners are", roundness),
                SettingRow("\uE793", "Opacity", "How see-through the surface is", opacity),
                SettingRow("\uE81E", "Edge highlight", "A thin light rim around the notch", edge),
                SettingRow("\uE8A0", "Floating", "A small gap above the notch, like an island", floating)));
            p.Children.Add(Group("Idle notch",
                SettingRow("\uE740", "Size", "How wide the notch is while idle", idleSize),
                SettingRow("\uE823", "Show the time", "Off leaves a plain, empty pill", idleClock)));
            textSize.Changed += delegate
            {
                if (loading) return;
                Settings.Set("Notch", "TextSize", textSize.Value);
                ShowRestart();
            };
            theme.Changed += delegate
            {
                if (loading) return;
                Settings.Set("Notch", "Theme", theme.Value);
                ShowRestart();
            };
            surfaceStyle.Changed += delegate
            {
                if (loading) return;
                Settings.Set("Notch", "Style", surfaceStyle.Value);
                // Glass looks best with its rim; the others start without one (either can be changed after).
                Settings.Set("Notch", "EdgeHighlight", surfaceStyle.Value == "Glass" ? "1" : "0");
                edge.Set(surfaceStyle.Value == "Glass");
                host.ApplySettings();
            };
            edge.Changed += delegate { if (!loading) { Settings.Set("Notch", "EdgeHighlight", edge.On ? "1" : "0"); host.ApplySettings(); } };
            floating.Changed += delegate { if (!loading) { Settings.Set("Notch", "OffsetY", floating.On ? "8" : "0"); host.ApplySettings(); } };
            idleClock.Changed += delegate { if (!loading) { Settings.Set("Notch", "IdleClock", idleClock.On ? "1" : "0"); host.ApplySettings(); } };
            idleSize.Changed += delegate
            {
                if (loading) return;
                int i = Array.IndexOf(new[] { "Small", "Medium", "Large" }, idleSize.Value);
                Settings.Set("Notch", "IdleWidth", IdleWidths[Math.Max(0, i)].ToString(System.Globalization.CultureInfo.InvariantCulture));
                host.ApplySettings();
            };
            roundness.Changed += delegate { LookChanged(); };
            opacity.Changed += delegate { LookChanged(); };
            clock.Changed += delegate { if (loading) return; Settings.Set("Notch", "TimeFormat", clock.Value == "12-hour" ? "h:mm" : "HH:mm"); host.ApplySettings(); };

            // ---- Hover row: four spots, each picked from a menu.
            StackPanel spots = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < 4; i++)
            {
                int spot = i;
                Pressable b = new Pressable { Height = 26, MinWidth = 52, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(i == 2 ? 14 : (i == 0 ? 0 : 4), 0, 0, 0), Child = new TextBlock { FontFamily = Ui.TextFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                b.SetColors(Tile, Ui.ControlHover);
                b.ToolTip = (i < 2 ? "Left of the time, " : "Right of the time, ") + (i % 2 == 0 ? "first" : "second");
                b.Click += delegate { PickHoverItem(b, spot); };
                hoverSpots[i] = b;
                spots.Children.Add(b);
            }
            p.Children.Add(Group("Hover row",
                SettingRow("\uE8A9", "Shows", "Two spots each side of the time", spots)));

            // ---- Music in the notch
            p.Children.Add(Group("Music in the notch",
                SettingRow("\uE93C", "Album cover", "Left of the time while music plays", musicCover),
                SettingRow("\uE8D6", "Audio bars", "Right of the time, moving with the sound", musicBars),
                SettingRow("\uE790", "Colour from album art", "Shaded bars, and the Music tab fades into the cover's colour", musicTint),
                SettingRow("\uE8BD", "Lyrics", "Looks up the song on lrclib.net (title, artist, length)", lyrics),
                SettingRow("\uE916", "Lyrics timing", "+ shows lines earlier, if they lag behind the song", lyricsTiming)));
            lyricsTiming.Changed += delegate
            {
                if (loading) return;
                int i = Array.IndexOf(lyricsTiming.Options, lyricsTiming.Value);
                Settings.Set("Music", "LyricsOffset", LyricsOffsets[Math.Max(0, i)].ToString(System.Globalization.CultureInfo.InvariantCulture));
                Lyrics.ReloadSetting();
            };
            // ---- Live activities
            p.Children.Add(Group("Live activities",
                SettingRow("", "Song change", "Briefly shows the new song's cover and title", songPeek),
                SettingRow("", "Lyrics in the notch", "The line being sung replaces the time (songs with synced lyrics)", idleLyrics),
                SettingRow("", "Timer in the notch", "A running timer or stopwatch, where the audio bars sit", timerInNotch),
                SettingRow("", "Volume and brightness", "A level bar in the notch when they change", levelInNotch)));
            TextBlock liveNote = Ui.Label("Lyrics and the timer keep the notch showing while Auto-hide is on. On the notch: scroll for volume, scroll sideways or with Shift to skip songs, double-click the cover to play or pause.", 11, Ui.TextFaint);
            liveNote.TextWrapping = TextWrapping.Wrap;
            liveNote.TextTrimming = TextTrimming.None;
            liveNote.Margin = new Thickness(12, -4, 12, 12);
            p.Children.Add(liveNote);
            levelInNotch.Changed += delegate { if (!loading) { Settings.Set("Notch", "LevelInNotch", levelInNotch.On ? "1" : "0"); host.ApplySettings(); } };
            songPeek.Changed += delegate { if (!loading) { Settings.Set("Notch", "SongPeek", songPeek.On ? "1" : "0"); host.ApplySettings(); } };
            idleLyrics.Changed += delegate { if (!loading) { Settings.Set("Notch", "IdleLyrics", idleLyrics.On ? "1" : "0"); host.ApplySettings(); } };
            timerInNotch.Changed += delegate { if (!loading) { Settings.Set("Notch", "TimerInNotch", timerInNotch.On ? "1" : "0"); host.ApplySettings(); } };

            lyrics.Changed += delegate
            {
                if (loading) return;
                Settings.Set("Music", "Lyrics", lyrics.On ? "1" : "0");
                Lyrics.ReloadSetting();
                Lyrics.Request(Dispatcher); // clears the lyrics when off; looks the song up when on
            };
            musicCover.Changed += delegate { if (!loading) { Settings.Set("Notch", "MusicCover", musicCover.On ? "1" : "0"); host.ApplySettings(); } };
            musicBars.Changed += delegate { if (!loading) { Settings.Set("Notch", "MusicBars", musicBars.On ? "1" : "0"); host.ApplySettings(); } };
            musicTint.Changed += delegate { if (!loading) { Settings.Set("Notch", "MusicBarsTint", musicTint.On ? "1" : "0"); host.ApplySettings(); } };

            startup.Changed += delegate
            {
                if (loading) return;
                if (!AutoStart.Set(startup.On))
                {
                    startup.Set(AutoStart.Enabled);
                    host.ShowMessage("Couldn't change Start with Windows", "Windows didn't allow it. You can switch it in Settings > Apps > Startup.", null, null);
                }
            };
            autoHide.Changed += delegate { if (loading) return; Settings.Set("Notch", "AutoHide", autoHide.On ? "1" : "0"); UpdateOnTop(); host.ApplySettings(); };
            onTop.Changed += delegate { if (loading) return; Settings.Set("Notch", "AlwaysOnTop", onTop.On ? "1" : "0"); host.ApplySettings(); };
            animations.Changed += delegate { if (loading) return; Settings.Set("Notch", "Animations", animations.Value); host.ApplySettings(); };

            // ---- Weather
            location.Width = 170;
            location.TextAlignment = TextAlignment.Right;
            location.KeyDown += (s, e) => { if (e.Key == Key.Enter) { SaveLocation(); Keyboard.ClearFocus(); e.Handled = true; } };
            location.LostKeyboardFocus += delegate { SaveLocation(); };
            p.Children.Add(Group("Weather",
                SettingRow("\uE753", "Location", "A place name, e.g. London or Paris, France", Boxed(location, "Not set")),
                SettingRow("\uE9CA", "Units", "Also used for the GPU temperature", units),
                SettingRow("\uE72C", "Refresh", "How often the weather is updated", weatherEvery)));
            units.Changed += delegate { if (!loading) { Settings.Set("Weather", "Units", units.Value == "°F" ? "F" : "C"); Weather.Restart(); } };
            weatherEvery.Changed += delegate { if (!loading) { Settings.Set("Weather", "RefreshMinutes", weatherEvery.Value == "15 min" ? "15" : weatherEvery.Value == "1 hr" ? "60" : "30"); Weather.Restart(); } };

            // ---- Notes folder (the Notes tab saves Markdown files here)
            StackPanel notesButtons = new StackPanel { Orientation = Orientation.Horizontal };
            Pressable notesPick = Pill("\uE8B7", "Choose...", Ui.Text);
            notesPick.ToolTip = "Pick any folder, for example your own Obsidian vault";
            notesPick.Margin = new Thickness(0);
            notesPick.Click += delegate { PickNotesFolder(); };
            notesReset = Pill("\uE777", "Default", Ui.Text);
            notesReset.ToolTip = "Go back to Documents\\NotchalutyNotes";
            notesReset.Click += delegate { NotesVault.SetFolder(null); ShowNotesFolder(); };
            notesButtons.Children.Add(notesReset);
            notesButtons.Children.Add(notesPick);
            quickNoteShortcut.Width = 150;
            FrameworkElement quickNoteRow;
            p.Children.Add(Group("Notes",
                notesRow = SettingRow("\uE8F1", "Notes folder", "", notesButtons),
                quickNoteRow = SettingRow("\uE70B", "Quick note", "", Boxed(quickNoteShortcut, "Off"))));
            notesHint = (TextBlock)notesRow.Tag;
            quickNoteHint = (TextBlock)quickNoteRow.Tag;
            quickNoteShortcut.TextChanged += delegate
            {
                if (loading) return;
                Settings.Set("Notes", "QuickNoteShortcut", quickNoteShortcut.Text.Trim());
                host.ApplySettings();
                ShowQuickNoteHint();
            };

            // ---- Quick chat
            chatgptShortcut.Width = claudeShortcut.Width = 150;
            chatgptShortcut.TextChanged += delegate { if (!loading) Settings.Set("QuickActions", "ChatGPTShortcut", chatgptShortcut.Text.Trim()); };
            claudeShortcut.TextChanged += delegate { if (!loading) Settings.Set("QuickActions", "ClaudeShortcut", claudeShortcut.Text.Trim()); };
            p.Children.Add(Group("Quick chat",
                SettingRow(Ui.Logo(Ui.ChatGPTLogo, 13, Ui.Text, "G"), "ChatGPT", "Click, then press its mini-chat shortcut", Boxed(chatgptShortcut, "None")),
                SettingRow(Ui.Logo(Ui.ClaudeSpark(), 14, Ui.Text), "Claude", "Click, then press its Quick Entry shortcut", Boxed(claudeShortcut, "Just open Claude"))));
            TextBlock note = Ui.Label("Backspace clears a shortcut.", 11, Ui.TextFaint);
            note.Margin = new Thickness(12, -4, 0, 12);
            p.Children.Add(note);

            // ---- AI Usage (Home widget)
            p.Children.Add(Group("AI Usage",
                SettingRow(Ui.Logo(Ui.ClaudeSpark(), 14, Ui.Text), "Claude", "Uses Claude Code's sign-in (off by default)", showClaude),
                SettingRow(Ui.Logo(Ui.ChatGPTLogo, 13, Ui.Text, "G"), "ChatGPT", "Uses the Codex app's sign-in (off by default)", showChatGpt),
                SettingRow("\uE72C", "Refresh", "How often usage is synced while Home is open", aiEvery)));
            showClaude.Changed += delegate { if (!loading) Settings.Set("AIUsage", "ShowClaude", showClaude.On ? "1" : "0"); };
            showChatGpt.Changed += delegate { if (!loading) Settings.Set("AIUsage", "ShowChatGPT", showChatGpt.On ? "1" : "0"); };
            aiEvery.Changed += delegate { if (!loading) Settings.Set("AIUsage", "RefreshMinutes", aiEvery.Value.Split(' ')[0]); };

            // ---- Footer: notch.ini, reload, quit.
            Grid foot = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal };
            Pressable edit = Pill("\uE70F", "Edit notch.ini", Ui.Text);
            edit.ToolTip = "Every option, including ones not shown here";
            edit.Click += delegate
            {
                Settings.EnsureFile();
                try { Process.Start("notepad.exe", "\"" + Settings.Path + "\""); } catch (Exception) { }
            };
            Pressable reload = Pill("\uE72C", "Reload", Ui.Text);
            reload.ToolTip = "Apply changes made in notch.ini";
            reload.Click += delegate { host.ApplySettings(); Weather.Restart(); Load(); };
            left.Children.Add(edit);
            left.Children.Add(reload);
            foot.Children.Add(left);
            Pressable quit = Pill("\uE7E8", "Quit Notch", Danger);
            quit.HorizontalAlignment = HorizontalAlignment.Right;
            quit.Click += delegate { Application.Current.Shutdown(); };
            foot.Children.Add(quit);
            p.Children.Add(foot);
        }

        /// <summary>Reads the current values from notch.ini.</summary>
        public void Load()
        {
            loading = true;
            // Fit inside the panel (its maximum height less the tab header), so the list scrolls instead of being cut off.
            MaxHeight = Math.Max(200, Settings.GetInt("Notch", "PanelHeight", 560) - 76);
            location.Text = Settings.Get("Weather", "Location", "");
            chatgptShortcut.Text = Settings.Get("QuickActions", "ChatGPTShortcut", "");
            claudeShortcut.Text = Settings.Get("QuickActions", "ClaudeShortcut", "");
            quickNoteShortcut.Text = Settings.Get("Notes", "QuickNoteShortcut", NotchWindow.DefaultQuickNoteShortcut);
            ShowQuickNoteHint();
            onTop.Set(Settings.GetBool("Notch", "AlwaysOnTop", true));
            autoHide.Set(Settings.GetBool("Notch", "AutoHide", true));
            startup.Set(AutoStart.Enabled);
            string a = Settings.Get("Notch", "Animations", "Auto");
            animations.Select(a == "On" || a == "Off" ? a : "Auto");
            clock.Select(Settings.Get("Notch", "TimeFormat", "HH:mm").StartsWith("h", StringComparison.Ordinal) ? "12-hour" : "24-hour");
            roundness.Set(Settings.GetInt("Notch", "Roundness", 100));
            opacity.Set((Math.Max(40, Math.Min(100, Settings.GetInt("Notch", "Opacity", 100))) - 40) / 0.6);
            ShowLookValues();
            theme.Select(Settings.Get("Notch", "Theme", "Dark").Equals("Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark");
            textSize.Select(Ui.NormalTextSize(Settings.Get("Notch", "TextSize", "Medium")));
            ShowRestart();
            surfaceStyle.Select(NormalStyle(Settings.Get("Notch", "Style", "Black")));
            edge.Set(Settings.GetBool("Notch", "EdgeHighlight", surfaceStyle.Value == "Glass"));
            floating.Set(Settings.GetInt("Notch", "OffsetY", 0) > 0);
            idleClock.Set(Settings.GetBool("Notch", "IdleClock", true));
            double iw = Settings.GetDouble("Notch", "IdleWidth", 0.125);
            idleSize.Select(iw < 0.107 ? "Small" : iw > 0.142 ? "Large" : "Medium");
            lyrics.Set(Lyrics.Enabled);
            {
                // The closest choice to what notch.ini says.
                int best = 0;
                for (int i = 1; i < LyricsOffsets.Length; i++)
                    if (Math.Abs(LyricsOffsets[i] - Lyrics.OffsetMs) < Math.Abs(LyricsOffsets[best] - Lyrics.OffsetMs)) best = i;
                lyricsTiming.Select(lyricsTiming.Options[best]);
            }
            songPeek.Set(Settings.GetBool("Notch", "SongPeek", true));
            idleLyrics.Set(Settings.GetBool("Notch", "IdleLyrics", false));
            timerInNotch.Set(Settings.GetBool("Notch", "TimerInNotch", true));
            levelInNotch.Set(Settings.GetBool("Notch", "LevelInNotch", true));
            string[] slots = NotchWindow.HoverItems();
            for (int i = 0; i < 4; i++) ShowHoverSpot(i, slots[i]);
            musicCover.Set(Settings.GetBool("Notch", "MusicCover", true));
            musicBars.Set(Settings.GetBool("Notch", "MusicBars", true));
            musicTint.Set(Settings.GetBool("Notch", "MusicBarsTint", false));
            units.Select(Settings.Get("Weather", "Units", "C").ToUpperInvariant() == "F" ? "°F" : "°C");
            int every = Settings.GetInt("Weather", "RefreshMinutes", 30);
            weatherEvery.Select(every <= 15 ? "15 min" : every >= 60 ? "1 hr" : "30 min");
            showClaude.Set(Settings.GetBool("AIUsage", "ShowClaude", false));
            showChatGpt.Set(Settings.GetBool("AIUsage", "ShowChatGPT", false));
            int ai = Settings.GetInt("AIUsage", "RefreshMinutes", 2);
            aiEvery.Select(ai <= 1 ? "1 min" : ai <= 2 ? "2 min" : ai <= 5 ? "5 min" : "10 min");
            UpdateOnTop();
            ShowNotesFolder();
            loading = false;
        }

        // ---------------------------------------------------------------- appearance and hover row

        /// <summary>The Restart button shows while the chosen theme isn't the one Notch started with.</summary>
        void ShowRestart()
        {
            bool changed = (theme.Value == "Light") != Ui.Light || textSize.Value != Ui.TextSizeName;
            restartPill.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            restartPill.ToolTip = "Restart Notch to apply the theme and text size";
        }

        /// <summary>What the quick note shortcut does, or that another app already has it.</summary>
        void ShowQuickNoteHint()
        {
            bool set = quickNoteShortcut.Text.Trim().Length > 0;
            quickNoteHint.Text = !set ? "A shortcut that opens a one-line note in the notch"
                : host.QuickNoteShortcutWorks ? "Opens a one-line note in the notch, saved to Quick notes.md"
                : "Another app already uses this shortcut: pick another";
            quickNoteHint.Foreground = set && !host.QuickNoteShortcutWorks ? Ui.Warning : Ui.TextFaint;
        }

        static string NormalStyle(string v)
        {
            if (v.Equals("Glass", StringComparison.OrdinalIgnoreCase)) return "Glass";
            if (v.Equals("Graphite", StringComparison.OrdinalIgnoreCase)) return "Graphite";
            return "Black";
        }

        int RoundnessPercent { get { return (int)Math.Round(roundness.Value); } }
        int OpacityPercent { get { return (int)Math.Round(40 + opacity.Value * 0.6); } } // 40-100 %, so it never vanishes

        void ShowLookValues()
        {
            roundness.Label = RoundnessPercent + "%";
            opacity.Label = OpacityPercent + "%";
        }

        /// <summary>A slider moved: preview at once; save when it's let go.</summary>
        void LookChanged()
        {
            if (loading) return;
            ShowLookValues();
            host.PreviewLook(OpacityPercent, RoundnessPercent);
            if (roundness.Dragging || opacity.Dragging) return;
            Settings.Set("Notch", "Roundness", RoundnessPercent.ToString());
            Settings.Set("Notch", "Opacity", OpacityPercent.ToString());
            host.ApplySettings();
        }

        void ShowHoverSpot(int i, string key)
        {
            int k = Array.IndexOf(HoverKeys, key);
            int none = HoverKeys.Length - 1;
            ((TextBlock)hoverSpots[i].Child).Text = HoverNames[k < 0 ? none : k];
            ((TextBlock)hoverSpots[i].Child).Foreground = k < 0 || k == none ? Ui.TextFaint : Ui.Text;
        }

        /// <summary>Picks what a hover-row spot shows; an item already in another spot swaps places.</summary>
        void PickHoverItem(UIElement target, int spot)
        {
            string[] slots = NotchWindow.HoverItems();
            System.Collections.Generic.List<MenuEntry> items = new System.Collections.Generic.List<MenuEntry>();
            for (int k = 0; k < HoverKeys.Length; k++)
            {
                string key = HoverKeys[k];
                items.Add(new MenuEntry
                {
                    Label = HoverNames[k], Checked = slots[spot] == key,
                    Action = delegate
                    {
                        string[] cur = NotchWindow.HoverItems();
                        if (key != "none") for (int j = 0; j < 4; j++) if (j != spot && cur[j] == key) cur[j] = cur[spot];
                        cur[spot] = key;
                        Settings.Set("Notch", "HoverItems", string.Join(",", cur));
                        for (int j = 0; j < 4; j++) ShowHoverSpot(j, cur[j]);
                        host.ApplySettings();
                    }
                });
            }
            Tabs.Menu.Show(target, items);
        }

        void SaveLocation()
        {
            string v = location.Text.Trim();
            if (v == Settings.Get("Weather", "Location", "")) return;
            Settings.Set("Weather", "Location", v);
            Settings.Set("Weather", "Latitude", "");
            Settings.Set("Weather", "Longitude", "");
            Weather.Restart();
        }

        void ShowNotesFolder()
        {
            string f = NotesVault.Folder;
            notesHint.Text = f;
            notesHint.TextTrimming = TextTrimming.CharacterEllipsis;
            notesHint.ToolTip = f;
            notesReset.Visibility = NotesVault.IsCustom ? Visibility.Visible : Visibility.Collapsed;
        }

        void PickNotesFolder()
        {
            IntPtr owner = new WindowInteropHelper(host).Handle;
            host.KeepOpen = true; // the dialog takes focus; don't close the panel meanwhile
            string chosen;
            try { NotesVault.TryEnsure(); chosen = FolderPicker.Pick(owner, "Choose where the Notes tab saves notes", NotesVault.Folder); }
            finally { host.KeepOpen = false; }
            if (chosen != null)
            {
                // Picking the default folder itself stores nothing, so it keeps following %USERPROFILE%.
                NotesVault.SetFolder(string.Equals(chosen.TrimEnd('\\'), NotesVault.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? null : chosen);
                ShowNotesFolder();
            }
            host.Activate();
        }

        /// <summary>Auto-hide keeps the notch on top anyway, so the switch is shown as on and can't be changed then.</summary>
        void UpdateOnTop()
        {
            bool forced = autoHide.On;
            onTop.IsEnabled = !forced;
            onTop.ShowAs(forced || onTop.On);
            onTopRow.Opacity = forced ? 0.55 : 1;
            onTopHint.Text = forced ? "Always on while Auto-hide is on" : "Stays above other windows";
        }

        // ---------------------------------------------------------------- building blocks

        /// <summary>A small heading above a rounded card holding rows, with thin lines between them.</summary>
        static FrameworkElement Group(string heading, params FrameworkElement[] rows)
        {
            StackPanel s = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            TextBlock h = Ui.Label(heading.ToUpperInvariant(), 10.5, Ui.TextFaint, FontWeights.SemiBold);
            h.Margin = new Thickness(12, 0, 0, 5);
            s.Children.Add(h);
            StackPanel card = new StackPanel();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) card.Children.Add(new Border { Height = 1, Background = Ui.Divider, Margin = new Thickness(46, 0, 0, 0) });
                card.Children.Add(rows[i]);
            }
            s.Children.Add(new Border { Background = Card, CornerRadius = new CornerRadius(14), Child = card });
            return s;
        }

        static FrameworkElement SettingRow(string glyph, string name, string hint, FrameworkElement control)
        {
            return SettingRow(Ui.Glyph(glyph, 13, Ui.Text), name, hint, control);
        }

        /// <summary>[icon tile]  Name           [control]
        ///                       hint</summary>
        static FrameworkElement SettingRow(FrameworkElement icon, string name, string hint, FrameworkElement control)
        {
            Grid g = new Grid { MinHeight = 46, Margin = new Thickness(10, 0, 10, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = Tile, Child = icon, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 10, 6) };
            text.Children.Add(Ui.Label(name, 13, Ui.Text, FontWeights.SemiBold));
            TextBlock h = Ui.Label(hint, 11, Ui.TextFaint);
            h.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
            text.Children.Add(h);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            g.Tag = h; // lets a row's hint change later (Always on top)

            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 2);
            g.Children.Add(control);
            return g;
        }

        /// <summary>A text box with rounded corners and grey placeholder text when empty.</summary>
        static FrameworkElement Boxed(TextBox box, string placeholder)
        {
            box.Background = Brushes.Transparent;
            Grid g = new Grid();
            g.Children.Add(box);
            TextBlock h = Ui.Label(placeholder, 12.5, Ui.TextFaint);
            h.HorizontalAlignment = box.TextAlignment == TextAlignment.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            h.Margin = new Thickness(9, 0, 9, 0);
            h.IsHitTestVisible = false;
            g.Children.Add(h);
            box.TextChanged += delegate { h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            return new Border { CornerRadius = new CornerRadius(8), Background = Tile, Child = g, ClipToBounds = true };
        }

        static Pressable Pill(string glyph, string text, Brush fg)
        {
            StackPanel c = new StackPanel { Orientation = Orientation.Horizontal };
            c.Children.Add(Ui.Glyph(glyph, 11, fg));
            TextBlock t = Ui.Label(text, 12, fg, FontWeights.SemiBold);
            t.Margin = new Thickness(7, 0, 0, 0);
            c.Children.Add(t);
            Pressable b = new Pressable { Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 0, 13, 0), Margin = new Thickness(0, 0, 8, 0), Child = c };
            b.SetColors(Card, Ui.ControlHover);
            return b;
        }

        public static TextBox Field()
        {
            return new TextBox
            {
                Height = 30,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Ui.Control,
                Foreground = Ui.Text,
                CaretBrush = Ui.Text,
                SelectionBrush = Ui.TextSecondary,
                BorderThickness = new Thickness(0),
                FontFamily = Ui.TextFont,
                FontSize = 13
            };
        }

        /// <summary>A read-only box that records the key combination you press (e.g. Ctrl+Alt+Space).</summary>
        static TextBox ShortcutField()
        {
            TextBox t = Field();
            t.IsReadOnly = true;
            t.IsReadOnlyCaretVisible = false;
            t.Cursor = Cursors.Hand;
            t.TextAlignment = TextAlignment.Right;
            t.FontSize = 12.5;
            t.PreviewKeyDown += (s, e) =>
            {
                e.Handled = true;
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Back || key == Key.Delete) { t.Text = ""; return; }
                if (key == Key.Tab) { e.Handled = false; return; }
                if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                    key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
                string combo = "";
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) combo += "Ctrl+";
                if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) combo += "Alt+";
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) combo += "Shift+";
                if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) combo += "Win+";
                t.Text = combo + Shortcut.KeyName(key);
            };
            return t;
        }

        // ---------------------------------------------------------------- controls

        /// <summary>An iOS-style switch (blue when on). Click or Space to flip.</summary>
        sealed class Switch : Border
        {
            public event EventHandler Changed;
            public bool On { get; private set; }
            readonly TranslateTransform knob = new TranslateTransform();

            public Switch()
            {
                Width = 42; Height = 26;
                CornerRadius = new CornerRadius(13);
                Cursor = Cursors.Hand;
                Focusable = true;
                FocusVisualStyle = null;
                Child = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 0), RenderTransform = knob };
                MouseLeftButtonUp += (s, e) => { if (IsEnabled) Flip(); e.Handled = true; };
                KeyDown += (s, e) => { if (IsEnabled && (e.Key == Key.Space || e.Key == Key.Enter)) { Flip(); e.Handled = true; } };
                ShowAs(false);
            }

            void Flip() { Set(!On); if (Changed != null) Changed(this, EventArgs.Empty); }

            /// <summary>Sets the value without raising Changed.</summary>
            public void Set(bool on) { On = on; ShowAs(on); }

            /// <summary>Draws it on or off (without changing the value).</summary>
            public void ShowAs(bool on)
            {
                Background = on ? SwitchOn : Ui.ControlHover;
                Ui.Animate(knob, TranslateTransform.XProperty, on ? 16 : 0, 180);
            }
        }

        /// <summary>A slim slider (0-100) with its value shown to the right.</summary>
        sealed class Slider : StackPanel
        {
            public event EventHandler Changed;
            readonly SlimSlider bar = new SlimSlider { Width = 120 };
            readonly TextBlock valueText = Ui.Label("", 12, Ui.TextSecondary, FontWeights.SemiBold);
            bool setting;

            public Slider()
            {
                Orientation = Orientation.Horizontal;
                bar.UseMinimalStyle(5, Ui.ControlHover, Ui.Text);
                bar.VerticalAlignment = VerticalAlignment.Center;
                valueText.Width = 40;
                valueText.TextAlignment = TextAlignment.Right;
                Children.Add(bar);
                Children.Add(valueText);
                bar.ValueChanged += delegate { if (!setting && Changed != null) Changed(this, EventArgs.Empty); };
            }

            public double Value { get { return bar.Value; } }
            public bool Dragging { get { return bar.UserChanging; } }
            public string Label { set { valueText.Text = value ?? ""; } }
            public void Set(double v) { setting = true; bar.SetPercent(v, false); setting = false; }
        }

        /// <summary>A small segmented control: one option highlighted (white), click another to choose it.</summary>
        sealed class Segmented : Border
        {
            public event EventHandler Changed;
            public string Value { get; private set; }
            public string[] Options { get { return options; } }
            readonly Pressable[] items;
            readonly string[] options;

            public Segmented(params string[] options)
            {
                this.options = options;
                CornerRadius = new CornerRadius(9);
                Background = Tile;
                Padding = new Thickness(2);
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
                items = new Pressable[options.Length];
                for (int i = 0; i < options.Length; i++)
                {
                    string o = options[i];
                    Pressable b = new Pressable { Height = 24, MinWidth = 44, CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 0, 9, 0), Child = new TextBlock { Text = o, FontFamily = Ui.TextFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                    b.Click += delegate { if (Value != o) { Select(o); if (Changed != null) Changed(this, EventArgs.Empty); } };
                    items[i] = b;
                    row.Children.Add(b);
                }
                Child = row;
            }

            public void Select(string value)
            {
                Value = value;
                for (int i = 0; i < items.Length; i++)
                {
                    bool sel = options[i] == value;
                    items[i].SetColors(sel ? Ui.On : Brushes.Transparent, sel ? Ui.On : Ui.ControlHover);
                    ((TextBlock)items[i].Child).Foreground = sel ? Ui.OnText : Ui.Text;
                }
            }
        }
    }
}
