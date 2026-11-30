using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Services;
using Windows.Devices.Radios;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Wi-Fi, Bluetooth, Airplane Mode and Night Light tiles (2x2), then volume and brightness.
    ///
    ///   Wi-Fi / Bluetooth  read and switched with Windows.Devices.Radios
    ///   Airplane Mode      every radio Windows lets apps control, switched together
    ///                      (Radios.SetAirplane). Shows On only when all of them really report Off.
    ///   Night Light        Windows has no supported API to read or switch it (only an undocumented
    ///                      registry value, which this app deliberately doesn't touch), so the tile
    ///                      says so and opens Settings > Display > Night light
    ///   Volume             Core Audio (default playback device)
    ///   Brightness         WMI brightness (built-in screens)
    /// </summary>
    public sealed class ControlCenterTab : PanelTab
    {
        public override string Title { get { return "Control Center"; } }
        public override string Glyph { get { return Ui.GControls; } }
        public override System.Windows.Media.Geometry Icon { get { return Ui.TabControls; } }

        Tile wifi, bluetooth, airplane, nightLight;
        SlimSlider volume, brightness;
        TextBlock volumeText, brightnessText;
        TextBlock volumeGlyph;
        bool muted;
        readonly DispatcherTimer poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int pollCount;

        public override FrameworkElement Build()
        {
            StackPanel root = new StackPanel();

            Grid tiles = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.RowDefinitions.Add(new RowDefinition());
            tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            tiles.RowDefinitions.Add(new RowDefinition());

            wifi = new Tile(Ui.GWifi, "Wi-Fi", "wifi.png");
            bluetooth = new Tile(Ui.GBluetooth, "Bluetooth", "bluetooth.png");
            airplane = new Tile(Ui.GAirplane, "Airplane mode");
            nightLight = new Tile(Ui.GNightLight, "Night light");
            Place(tiles, wifi, 0, 0);
            Place(tiles, bluetooth, 0, 2);
            Place(tiles, airplane, 2, 0);
            Place(tiles, nightLight, 2, 2);
            root.Children.Add(tiles);

            wifi.Click += async delegate { await Radios.Toggle(Radios.WiFi); };
            bluetooth.Click += async delegate { await Radios.Toggle(Radios.Bluetooth); };
            airplane.Click += async delegate
            {
                if (Radios.Switching || Radios.Problem != null || Radios.All.Count == 0) return;
                bool turnOn = !Radios.AirplaneOn;
                List<string> failed = await Radios.SetAirplane(turnOn);
                UpdateRadios();
                if (failed.Count > 0 && Host != null)
                    Host.ShowMessage("Airplane mode", "Windows didn't let the app switch " + string.Join(" and ", failed)
                        + (turnOn ? " off" : " on") + ", so airplane mode isn't fully " + (turnOn ? "on" : "off")
                        + ". The tile shows the radios' real state.", "Open Settings",
                        () => OpenSettings("ms-settings:network-airplanemode"));
            };
            airplane.Set(false, "…", false);

            // No supported API: say so on the tile itself and open Settings instead.
            nightLight.Set(false, "Settings", true);
            nightLight.ToolTip = "Windows has no supported way for apps to read or switch night light\n(only an undocumented registry value, which this app doesn't change).\nClick to open Settings > Display > Night light.";
            nightLight.Click += delegate { OpenSettings("ms-settings:nightlight"); };

            // Sliders: icon and name on the left, percentage on the right.
            // Just an icon (like the brightness sun): it shows the muted symbol while sound is muted.
            volumeGlyph = Ui.Glyph(Ui.GVolume, 14, Ui.Text);
            Border volumeIcon = new Border { Width = 30, Height = 30, Child = volumeGlyph };
            volume = new SlimSlider();
            volumeText = Ui.Label("–", 13, Ui.Text, FontWeights.SemiBold);
            volume.ValueChanged += delegate
            {
                Audio.SetVolume((int)Math.Round(volume.Value));
                volumeText.Text = Math.Round(volume.Value) + "%";
            };
            root.Children.Add(SliderRow(volumeIcon, "Volume", volumeText, volume, 0));

            FrameworkElement sun = Ui.Glyph(Ui.GBrightness, 14, Ui.Text);
            Border sunHolder = new Border { Width = 30, Height = 30, Child = sun };
            brightness = new SlimSlider();
            brightnessText = Ui.Label("–", 13, Ui.Text, FontWeights.SemiBold);
            brightness.ValueChanged += delegate
            {
                Brightness.Set((int)Math.Round(brightness.Value));
                brightnessText.Text = Math.Round(brightness.Value) + "%";
            };
            root.Children.Add(SliderRow(sunHolder, "Brightness", brightnessText, brightness, 6));

            radiosChanged = delegate { UpdateRadios(); };
            Radios.Changed += radiosChanged;
            pollTick = delegate
            {
                // Keep in sync with changes made elsewhere (keyboard keys, taskbar), only while visible.
                if (!volume.UserChanging) ReadVolume();
                if (++pollCount % 3 == 0 && !brightness.UserChanging) ReadBrightness();
            };
            poll.Tick += pollTick;
            return root;
        }

        EventHandler radiosChanged, pollTick;

        // Nothing here needs keeping between uses: it's rebuilt from Windows' current settings.
        public override bool KeepWhenClosed { get { return false; } }

        public override void Release()
        {
            poll.Stop();
            if (radiosChanged != null) Radios.Changed -= radiosChanged;
            if (pollTick != null) poll.Tick -= pollTick;
            radiosChanged = pollTick = null;
        }

        public override async void OnShown()
        {
            ReadVolume();
            ReadBrightness();
            poll.Start();
            await Radios.EnsureLoaded(Dispatcher.CurrentDispatcher);
            UpdateRadios();
        }

        public override void OnHidden()
        {
            poll.Stop();
        }

        void UpdateRadios()
        {
            UpdateRadio(wifi, Radios.WiFi, true);
            UpdateRadio(bluetooth, Radios.Bluetooth, false);
            UpdateAirplane();
        }

        static void UpdateRadio(Tile tile, Radio r, bool isWifi)
        {
            if (Radios.Problem != null) { tile.Set(false, Radios.Problem, false); tile.ToolTip = Radios.Problem; return; }
            if (r == null) { tile.Set(false, "Not available", false); tile.ToolTip = "No adapter found on this PC"; return; }
            bool on = r.State == RadioState.On;
            string state = on ? "On" : r.State == RadioState.Disabled ? "Disabled" : "Off";
            if (on && isWifi)
            {
                string network = Radios.WiFiNetworkName();
                if (network != null) state = network;
            }
            tile.Set(on, state, r.State != RadioState.Disabled && !Radios.Switching);
            tile.ToolTip = r.State == RadioState.Disabled ? "The adapter is disabled (for example in Device Manager)" : null;
        }

        void UpdateAirplane()
        {
            if (Radios.Problem != null) { airplane.Set(false, Radios.Problem, false); airplane.ToolTip = Radios.Problem; return; }
            if (Radios.All.Count == 0) { airplane.Set(false, "No radios found", false); airplane.ToolTip = null; return; }
            bool on = Radios.AirplaneOn;
            if (Radios.Switching) { airplane.Set(on, "Switching…", false); return; }
            List<string> stillOn = Radios.StillOn;
            airplane.Set(on, on ? "On · all radios off" : "Off", true);
            airplane.ToolTip = "Switches every radio Windows lets apps control (" + string.Join(", ", Radios.All.ConvertAll(Radios.Name)) + ").\n"
                + "Shows On only when all of them are really off" + (stillOn.Count > 0 ? " (on now: " + string.Join(", ", stillOn) + ")" : "") + ".\n"
                + "Windows' own airplane-mode switch has no app API, so Quick Settings may show it separately.";
        }

        void ReadVolume()
        {
            int v = Audio.GetVolume(out muted);
            if (v < 0)
            {
                volume.IsEnabled = false;
                volumeText.Text = "Unavailable";
                return;
            }
            volume.IsEnabled = true;
            volume.SetPercent(v, false);
            volumeText.Text = muted ? "Muted" : v + "%";
            volumeGlyph.Text = muted ? Ui.GMute : Ui.GVolume;
        }

        async void ReadBrightness()
        {
            int b = await Brightness.GetAsync();
            if (brightness.UserChanging) return;
            if (b < 0)
            {
                brightness.IsEnabled = false;
                brightnessText.Text = "Unavailable";
                brightness.ToolTip = "This display doesn't expose brightness to Windows (common for external monitors).";
                return;
            }
            brightness.IsEnabled = true;
            brightness.SetPercent(b, false);
            brightnessText.Text = b + "%";
        }

        void OpenSettings(string uri)
        {
            if (Host != null) Host.ClosePanel();
            try { Process.Start(uri); } catch (Exception) { }
        }

        static void Place(Grid g, UIElement e, int row, int col)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            g.Children.Add(e);
        }

        /// <summary>One compact row: icon and name on the left, the slider, and the percentage on the right.</summary>
        static FrameworkElement SliderRow(FrameworkElement icon, string name, TextBlock value, SlimSlider slider, double top)
        {
            Grid g = new Grid { Margin = new Thickness(0, top, 0, 0), Height = 34 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            g.Children.Add(icon);
            TextBlock label = Ui.Label(name, 13, Ui.Text);
            label.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(label, 1);
            g.Children.Add(label);
            slider.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(slider, 2);
            g.Children.Add(slider);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(value, 3);
            g.Children.Add(value);
            return g;
        }

        // Wi-Fi and Bluetooth colours: blue circle with a white icon when on, white circle with a black icon when off.
        static readonly Brush RadioOn = Ui.Frozen(Color.FromRgb(0x02, 0x7D, 0xFA));
        // Light theme: a grey circle when off (a white one wouldn't show on the light surface).
        static readonly Brush RadioOff = Ui.Light ? Ui.ControlHover : Ui.Frozen(Colors.White);

        /// <summary>Rectangular toggle tile: round icon, name, and state.</summary>
        sealed class Tile : Pressable
        {
            readonly Border circle;
            readonly TextBlock glyph, state;
            readonly SolidColorBrush iconFill;   // for picture icons (assets\wifi.png, bluetooth.png)
            readonly bool radio;

            /// <param name="asset">A picture icon from assets; for Wi-Fi and Bluetooth, which use the blue/white radio colours.</param>
            public Tile(string icon, string name, string asset = null)
            {
                Height = 58;
                CornerRadius = new CornerRadius(16);
                Padding = new Thickness(11, 0, 12, 0);
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                glyph = Ui.Glyph(icon, 15, Ui.Text);
                FrameworkElement iconEl = glyph;
                if (asset != null)
                {
                    iconFill = new SolidColorBrush(Colors.Black);
                    FrameworkElement picture = Ui.MaskedIcon(asset, 18, iconFill);
                    if (picture != null) { iconEl = picture; radio = true; }
                }
                circle = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = Ui.Control, Child = iconEl, VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(circle);
                StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                text.Children.Add(Ui.Label(name, 13, Ui.Text, FontWeights.SemiBold));
                state = Ui.Label("…", 11.5, Ui.TextSecondary);
                text.Children.Add(state);
                Grid.SetColumn(text, 1);
                g.Children.Add(text);
                Child = g;
            }

            public void Set(bool on, string stateText, bool enabled)
            {
                if (radio)
                {
                    circle.Background = on ? RadioOn : RadioOff;
                    iconFill.Color = on ? Colors.White : Colors.Black;
                }
                else
                {
                    circle.Background = on ? Ui.On : Ui.Control;
                    glyph.Foreground = on ? Ui.OnText : Ui.Text;
                }
                state.Text = stateText;
                IsEnabled = enabled;
            }
        }
    }
}
