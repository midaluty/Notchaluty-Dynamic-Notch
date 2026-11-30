using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Core;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Your own app shortcuts in a grid, with their real Windows icons. Starts empty.
    /// Adding: + shows the installed apps (the Start menu's "All apps") right in the panel, with a
    /// search box: click one to add it (click again to take it off). Anything else (a specific
    /// .exe or a shortcut): drag it onto the notch. Click an app to open it; right-click to remove.
    ///
    /// The list is saved in notch.ini [Apps]: App1=Name|Target[|fallback command], App2=...
    /// Target is a file path (.exe/.lnk) or a Start app ID (PowerShell's Get-StartApps lists them).
    /// </summary>
    public sealed class AppsTab : PanelTab
    {
        public override string Title { get { return "Apps"; } }
        public override string Glyph { get { return ""; } } // grid
        public override Geometry Icon { get { return Ui.TabApps; } }

        // Icons are re-read from Windows when it's rebuilt.
        public override bool KeepWhenClosed { get { return false; } }

        const int MaxApps = 30, Columns = 5;
        static readonly Brush AddGrey = Ui.Frozen(Ui.Pick(Color.FromRgb(0x3B, 0x3D, 0x3F), Color.FromRgb(0xD1, 0xD1, 0xD6))); // the + button

        internal sealed class AppEntry { public string Name, Target, Fallback; }

        List<AppEntry> apps;
        TextBlock title;
        Grid body, gridHost;
        Border dropHint;
        Popup menu;
        readonly RotateTransform plusTurn = new RotateTransform();
        Pressable addButton;

        // ---------------------------------------------------------------- the list in notch.ini

        internal static List<AppEntry> LoadList()
        {
            List<AppEntry> list = new List<AppEntry>();
            for (int i = 1; i <= MaxApps; i++)
            {
                string[] p = Settings.Get("Apps", "App" + i, "").Split('|');
                if (p.Length < 2 || p[0].Trim().Length == 0 || p[1].Trim().Length == 0) continue;
                list.Add(new AppEntry { Name = p[0].Trim(), Target = p[1].Trim(), Fallback = p.Length > 2 ? p[2].Trim() : "" });
            }
            return list;
        }

        void SaveList()
        {
            for (int i = 1; i <= MaxApps; i++)
            {
                if (i <= apps.Count)
                {
                    AppEntry a = apps[i - 1];
                    Settings.Set("Apps", "App" + i, a.Name.Replace("|", " ") + "|" + a.Target + (a.Fallback.Length > 0 ? "|" + a.Fallback : ""));
                }
                else Settings.Set("Apps", "App" + i, null); // removes the line
            }
        }

        bool Has(string target)
        {
            return apps.Exists(x => string.Equals(x.Target, target, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Adds an app (if it isn't there and there's room). True if added.</summary>
        bool AddApp(string name, string target)
        {
            if (Has(target)) return false;
            if (apps.Count >= MaxApps)
            {
                if (Host != null) Host.ShowMessage("Apps is full", "There's room for " + MaxApps + " apps. Remove some (right-click) to add more.", null, null);
                return false;
            }
            apps.Add(new AppEntry { Name = name, Target = target, Fallback = "" });
            SaveList();
            return true;
        }

        void RemoveApp(string target)
        {
            apps.RemoveAll(x => string.Equals(x.Target, target, StringComparison.OrdinalIgnoreCase));
            SaveList();
        }

        // ---------------------------------------------------------------- view

        public override FrameworkElement Build()
        {
            apps = LoadList();
            picking = false;
            pickerView = null;
            DockPanel root = new DockPanel();

            Grid head = new Grid { Height = 32, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(head, Dock.Top);
            title = Ui.Label("Apps", 15, Ui.Text, FontWeights.SemiBold);
            head.Children.Add(title);
            // +: a grey circle with a white plus. It turns into an × while the app list is open.
            FrameworkElement plus = Ui.VectorIcon(null, "M12,5 V19 M5,12 H19", 14, Ui.Text);
            plus.RenderTransformOrigin = new Point(0.5, 0.5);
            plus.RenderTransform = plusTurn;
            addButton = new Pressable
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Flat = true,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Add apps", Child = plus
            };
            addButton.SetColors(AddGrey, AddGrey); // after Flat, which clears the background
            addButton.Click += delegate { SetPicking(!picking); };
            System.Windows.Automation.AutomationProperties.SetName(addButton, "Add apps");
            head.Children.Add(addButton);
            root.Children.Add(head);

            body = new Grid();
            gridHost = new Grid();
            body.Children.Add(gridHost);
            // Shown while .exe files or shortcuts are dragged over the notch.
            TextBlock dropText = Ui.Label("Drop to add to Apps", 13, Ui.Text, FontWeights.SemiBold);
            dropText.HorizontalAlignment = HorizontalAlignment.Center;
            dropHint = new Border
            {
                Background = Ui.Control, CornerRadius = new CornerRadius(16), MinHeight = 110,
                BorderBrush = Ui.TextFaint, BorderThickness = new Thickness(1.2), Child = dropText,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            body.Children.Add(dropHint);
            root.Children.Add(body);
            Render();
            return root;
        }

        public override void OnHidden()
        {
            if (picking) SetPicking(false);
        }

        void Render()
        {
            gridHost.Children.Clear();
            if (apps.Count == 0)
            {
                TextBlock empty = Ui.Label("Looks pretty empty... try adding a few apps", 13, Ui.TextFaint);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 0, 0, 14);
                gridHost.Height = 110;
                gridHost.Children.Add(empty);
                return;
            }
            gridHost.Height = double.NaN;
            UniformGrid grid = new UniformGrid { Columns = Columns, VerticalAlignment = VerticalAlignment.Top };
            foreach (AppEntry a in apps) grid.Children.Add(Tile(a));
            gridHost.Children.Add(grid);
        }

        FrameworkElement Tile(AppEntry a)
        {
            bool exists = ShellApps.Exists(a.Target);
            bool usable = exists || a.Fallback.Length > 0;

            StackPanel content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            Border square = new Border { Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
            // Ask for 48 px: some apps only ship small icons, and above 48 px Windows draws those
            // inside a framed square instead of scaling them up.
            ImageSource icon = exists ? ShellApps.Icon(a.Target, 48) : null;
            if (icon != null) square.Child = new Image { Source = icon, Width = 36, Height = 36, Stretch = Stretch.Uniform };
            else square.Child = Ui.Glyph("", 22, Ui.TextSecondary); // generic app
            RenderOptions.SetBitmapScalingMode(square, BitmapScalingMode.HighQuality);
            content.Children.Add(square);

            TextBlock label = Ui.Label(a.Name, 12.5, Ui.Text, FontWeights.Bold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            label.Margin = new Thickness(0, 8, 0, 0);
            label.MaxWidth = 80;
            label.TextWrapping = TextWrapping.Wrap; // "GitHub / Desktop" on two lines rather than cut off
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.MaxHeight = 34;
            label.LineHeight = 15;
            content.Children.Add(label);

            Pressable tile = new Pressable
            {
                Padding = new Thickness(4, 8, 4, 8),
                Margin = new Thickness(2, 0, 2, 4),
                Child = content,
                ToolTip = usable ? a.Name + "\nRight-click to remove" : a.Name + " can't be found (moved or uninstalled?)\nRight-click to remove",
                Flat = true
            };
            // A missing app stays right-clickable (to remove it), just dimmed and not openable.
            if (usable) tile.Click += delegate { Open(a); };
            else { tile.Opacity = 0.4; tile.Cursor = Cursors.Arrow; }
            tile.MouseRightButtonUp += (s, e) => { ShowMenu(tile, a); e.Handled = true; };
            return tile;
        }

        // ---------------------------------------------------------------- remove (right-click)

        /// <summary>A small dark menu at the pointer with one item: Remove.</summary>
        void ShowMenu(UIElement target, AppEntry a)
        {
            if (menu != null) menu.IsOpen = false;
            StackPanel item = new StackPanel { Orientation = Orientation.Horizontal };
            item.Children.Add(Ui.Glyph(Ui.GDelete, 12, Ui.Warning));
            TextBlock t = Ui.Label("Remove " + a.Name, 12.5, Ui.Warning, FontWeights.SemiBold);
            t.Margin = new Thickness(8, 0, 0, 0);
            t.MaxWidth = 200;
            item.Children.Add(t);
            Pressable remove = new Pressable { Height = 32, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 12, 0), Child = item };
            remove.SetColors(Brushes.Transparent, Ui.ControlHover);
            remove.Click += delegate { menu.IsOpen = false; RemoveApp(a.Target); Render(); };

            menu = new Popup
            {
                Placement = PlacementMode.MousePoint,
                PlacementTarget = target,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = Ui.ReduceMotion ? PopupAnimation.None : PopupAnimation.Fade,
                Child = new Border
                {
                    Background = Ui.MenuSurface,
                    BorderBrush = Ui.Divider, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(4), Child = remove
                }
            };
            menu.IsOpen = true;
            remove.Focus();
        }

        // ---------------------------------------------------------------- add: installed apps (+)

        bool picking;
        FrameworkElement pickerView;
        TextBox search;
        StackPanel pickList;
        TextBlock pickStatus;
        readonly List<PickRow> pickRows = new List<PickRow>();

        sealed class PickRow
        {
            public InstalledApp App;
            public Pressable Row;
            public Border Check;
            public Border IconHost;
        }

        void SetPicking(bool on)
        {
            picking = on;
            title.Text = on ? "Add apps" : "Apps";
            addButton.ToolTip = on ? "Done" : "Add apps";
            Ui.Animate(plusTurn, RotateTransform.AngleProperty, on ? 45 : 0, 220); // + turns into ×
            if (on)
            {
                if (pickerView == null) pickerView = BuildPicker();
                if (!body.Children.Contains(pickerView)) body.Children.Insert(1, pickerView);
                gridHost.Visibility = Visibility.Collapsed;
                search.Text = "";
                search.Focus();
                Refresh();
            }
            else
            {
                if (pickerView != null) body.Children.Remove(pickerView);
                gridHost.Visibility = Visibility.Visible;
                Render();
            }
        }

        FrameworkElement BuildPicker()
        {
            StackPanel p = new StackPanel();
            search = SettingsView.Field();
            search.Background = Brushes.Transparent;
            search.Height = 32;
            search.Padding = new Thickness(30, 0, 8, 0);
            search.TextChanged += delegate { Filter(); };
            search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { SetPicking(false); e.Handled = true; }
                else if (e.Key == Key.Enter) { PickRow first = pickRows.Find(r => r.Row.Visibility == Visibility.Visible); if (first != null) Toggle(first); e.Handled = true; }
            };
            Grid sg = new Grid();
            sg.Children.Add(search);
            TextBlock glass = Ui.Glyph("", 12, Ui.TextFaint); // search
            glass.HorizontalAlignment = HorizontalAlignment.Left;
            glass.Margin = new Thickness(11, 0, 0, 0);
            glass.IsHitTestVisible = false;
            sg.Children.Add(glass);
            TextBlock hint = Ui.Label("Search apps", 12.5, Ui.TextFaint);
            hint.Margin = new Thickness(31, 0, 0, 0);
            hint.IsHitTestVisible = false;
            sg.Children.Add(hint);
            search.TextChanged += delegate { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            p.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = Ui.Control, Child = sg, ClipToBounds = true });

            Grid listArea = new Grid { Height = 232, Margin = new Thickness(0, 8, 0, 0) };
            pickList = new StackPanel();
            listArea.Children.Add(new ScrollViewer { Content = pickList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            pickStatus = Ui.Label("Loading apps…", 12.5, Ui.TextFaint);
            pickStatus.HorizontalAlignment = HorizontalAlignment.Center;
            pickStatus.IsHitTestVisible = false;
            listArea.Children.Add(pickStatus);
            p.Children.Add(listArea);

            TextBlock foot = Ui.Label("Not listed? Drag an .exe or shortcut onto the notch.", 11.5, Ui.TextFaint);
            foot.HorizontalAlignment = HorizontalAlignment.Center;
            foot.Margin = new Thickness(0, 8, 0, 0);
            p.Children.Add(foot);

            LoadPicker();
            return p;
        }

        async void LoadPicker()
        {
            List<InstalledApp> list = await InstalledApps.LoadAsync();
            if (pickList == null) return;
            pickRows.Clear();
            pickList.Children.Clear();
            foreach (InstalledApp a in list)
            {
                PickRow r = BuildPickRow(a);
                pickRows.Add(r);
                pickList.Children.Add(r.Row);
            }
            Filter();
            // Icons: one at a time in the background, so the list appears at once and stays responsive.
            foreach (PickRow r in pickRows)
            {
                PickRow row = r;
                pickList.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (row.IconHost.Child != null) return;
                    ImageSource icon = ShellApps.Icon(row.App.Target, 32);
                    row.IconHost.Child = icon != null
                        ? (UIElement)new Image { Source = icon, Width = 24, Height = 24, Stretch = Stretch.Uniform }
                        : Ui.Glyph("", 14, Ui.TextSecondary);
                }), DispatcherPriority.Background);
            }
        }

        PickRow BuildPickRow(InstalledApp a)
        {
            PickRow r = new PickRow { App = a };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.IconHost = new Border { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(r.IconHost, BitmapScalingMode.HighQuality);
            g.Children.Add(r.IconHost);
            TextBlock name = Ui.Label(a.Name, 13, Ui.Text);
            Grid.SetColumn(name, 1);
            g.Children.Add(name);
            // Added: a white circle with a black tick.
            r.Check = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Ui.On,
                Child = Ui.VectorIcon(null, "M6,12.5 L10.2,16.5 L18,8", 12, Ui.OnText)
            };
            Grid.SetColumn(r.Check, 2);
            g.Children.Add(r.Check);
            r.Row = new Pressable { Height = 38, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 0, 10, 0), Child = g, ToolTip = a.Name };
            r.Row.SetColors(Brushes.Transparent, Ui.ControlHover);
            r.Row.Click += delegate { Toggle(r); };
            UpdateRow(r);
            return r;
        }

        void Toggle(PickRow r)
        {
            if (Has(r.App.Target)) RemoveApp(r.App.Target);
            else AddApp(r.App.Name, r.App.Target);
            UpdateRow(r);
        }

        void UpdateRow(PickRow r)
        {
            bool added = Has(r.App.Target);
            r.Check.Visibility = added ? Visibility.Visible : Visibility.Hidden;
            r.Row.ToolTip = added ? r.App.Name + " is in Apps: click to take it off" : "Add " + r.App.Name;
        }

        void Refresh() { foreach (PickRow r in pickRows) UpdateRow(r); }

        void Filter()
        {
            string q = search == null ? "" : search.Text.Trim();
            int shown = 0;
            foreach (PickRow r in pickRows)
            {
                bool match = q.Length == 0 || r.App.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
                r.Row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) shown++;
            }
            pickStatus.Text = pickRows.Count == 0 ? "Loading apps…" : shown == 0 ? "No apps match \"" + q + "\"" : "";
            pickStatus.Visibility = pickStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------------------------------------------------------------- add: drag and drop

        /// <summary>True if every dragged item is an .exe or a shortcut (then the drop belongs here, not in Files).</summary>
        public static bool AreApps(string[] files)
        {
            if (files == null || files.Length == 0) return false;
            foreach (string f in files)
                if (!(f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) || !File.Exists(f)) return false;
            return true;
        }

        public void SetDragActive(bool on)
        {
            if (dropHint == null) return;
            if (on && picking) SetPicking(false);
            dropHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            gridHost.Opacity = on ? 0 : 1;
        }

        public void AddDropped(string[] files)
        {
            SetDragActive(false);
            if (apps == null) return;
            foreach (string f in files) AddApp(NameFor(f), f);
            Render();
        }

        /// <summary>A shortcut's own name; for an .exe its product description ("Visual Studio Code"), else its file name.</summary>
        static string NameFor(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    string d = (v.FileDescription ?? "").Trim();
                    if (d.Length == 0) d = (v.ProductName ?? "").Trim();
                    if (d.Length > 0 && d.Length <= 32) name = d;
                }
                catch (Exception) { }
            }
            return name;
        }

        // ---------------------------------------------------------------- open

        void Open(AppEntry a) { OpenApp(a, Host); }

        /// <summary>Opens an app (also used by the Home tab's pinned apps).</summary>
        internal static void OpenApp(AppEntry a, NotchWindow Host)
        {
            if (Host != null) Host.ClosePanel();
            if (ShellApps.Exists(a.Target) && ShellApps.Launch(a.Target)) return;
            if (a.Fallback.Length > 0)
            {
                try
                {
                    string cmd = a.Fallback, args = "";
                    int sp = cmd.IndexOf(' ');
                    if (sp > 0) { args = cmd.Substring(sp + 1); cmd = cmd.Substring(0, sp); }
                    Process.Start(new ProcessStartInfo(cmd, args) { UseShellExecute = true });
                    return;
                }
                catch (Exception) { }
            }
            if (Host != null) Host.ShowMessage("Couldn't open " + a.Name, "Windows couldn't start it. It may have been moved or uninstalled: right-click it to remove it, then add it again.", null, null);
        }
    }
}
