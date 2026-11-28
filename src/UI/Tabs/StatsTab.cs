using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// Live system stats: CPU, memory, GPU and disk, each as a real-time area graph of the last
    /// minute (like Task Manager's) with the current value.
    ///   CPU and memory: the same readings as the hover row.
    ///   GPU: the busiest GPU's usage, and the temperature where the driver reports one.
    ///   Disk: activity (Task Manager's "Active time"), with the free space underneath.
    /// Everything updates once a second, and only while this tab is open: the timer stops when
    /// you switch tabs or close the panel, so the idle notch doesn't poll anything extra.
    /// </summary>
    public sealed class StatsTab : PanelTab
    {
        public override string Title { get { return "System stats"; } }
        public override string Glyph { get { return ""; } }
        public override Geometry Icon { get { return Ui.TabStats; } }
        public override bool KeepWhenClosed { get { return false; } }

        sealed class Card
        {
            public TextBlock Value, Detail;
            public AreaGraph Graph;
        }

        Card cpu, ram, gpu, disk;
        DispatcherTimer timer;
        bool slowBusy;

        public override FrameworkElement Build()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cpu = AddCard(g, 0, 0, "CPU", Ui.CpuIcon, null);
            ram = AddCard(g, 0, 2, "Memory", Ui.RamIcon, null);
            gpu = AddCard(g, 2, 0, "GPU", null, "");
            disk = AddCard(g, 2, 2, "Disk", null, "");

            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate { Refresh(); };
            return g;
        }

        public override void OnShown()
        {
            // Each opening starts a fresh minute of history.
            GpuStats.Reset();
            DiskStats.Reset();
            foreach (Card c in new[] { cpu, ram, gpu, disk }) c.Graph.Clear();
            Refresh();
            timer.Start();
        }

        public override void OnHidden()
        {
            if (timer != null) timer.Stop();
        }

        public override void Release()
        {
            if (timer != null) timer.Stop();
        }

        Card AddCard(Grid host, int row, int col, string title, string iconPath, string glyph)
        {
            Card c = new Card();
            StackPanel p = new StackPanel();

            // Name on the left, the current value on the right.
            Grid head = new Grid { Height = 24 };
            StackPanel name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(iconPath != null ? Ui.Icon(iconPath, 13, Ui.TextSecondary) : (FrameworkElement)Ui.Glyph(glyph, 12, Ui.TextSecondary));
            TextBlock t = Ui.Label(title, 12.5, Ui.TextSecondary, FontWeights.SemiBold);
            t.Margin = new Thickness(6, 0, 0, 0);
            name.Children.Add(t);
            head.Children.Add(name);
            c.Value = Ui.Label("–", 20, Ui.Text, FontWeights.Light);
            c.Value.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(c.Value);
            p.Children.Add(head);

            c.Graph = new AreaGraph { Height = 64, Margin = new Thickness(0, 8, 0, 0) };
            p.Children.Add(c.Graph);

            c.Detail = Ui.Label("", 11.5, Ui.TextFaint);
            c.Detail.Height = 15;
            c.Detail.Margin = new Thickness(0, 7, 0, 0);
            p.Children.Add(c.Detail);

            Border b = new Border { Background = Ui.Control, CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 10, 14, 10), Child = p };
            Grid.SetRow(b, row);
            Grid.SetColumn(b, col);
            host.Children.Add(b);
            return c;
        }

        static string Percent(double v) { return double.IsNaN(v) ? "–" : Math.Round(v) + "%"; }

        // ---------------------------------------------------------------- readings

        void Refresh()
        {
            // CPU and RAM: the shared readings (also used by the hover row).
            SystemStats.SampleIfStale();
            cpu.Value.Text = Percent(SystemStats.Cpu);
            cpu.Graph.Push(SystemStats.Cpu);
            ram.Value.Text = Percent(SystemStats.Ram);
            ram.Detail.Text = Gb(SystemStats.RamUsedBytes) + " of " + Gb(SystemStats.RamTotalBytes);
            ram.Graph.Push(SystemStats.Ram);
            RefreshSlow();
        }

        /// <summary>GPU and disk come from performance counters: read them off the UI thread.</summary>
        async void RefreshSlow()
        {
            if (slowBusy) return;
            slowBusy = true;
            List<GpuInfo> gpus = null;
            double diskActive = double.NaN;
            try
            {
                await Task.Run(() =>
                {
                    try { gpus = GpuStats.Sample(); } catch (Exception) { gpus = new List<GpuInfo>(); }
                    diskActive = DiskStats.Sample();
                });
            }
            finally { slowBusy = false; }

            // GPU: the busiest GPU, and the hottest reported temperature.
            double top = double.NaN, temp = double.NaN;
            foreach (GpuInfo g in gpus)
            {
                if (!double.IsNaN(g.Usage) && (double.IsNaN(top) || g.Usage > top)) top = g.Usage;
                if (!double.IsNaN(g.TempC) && (double.IsNaN(temp) || g.TempC > temp)) temp = g.TempC;
            }
            gpu.Value.Text = Percent(top);
            gpu.Detail.Text = gpus.Count == 0 ? "Not available" : double.IsNaN(temp) ? "" : Temperature(temp);
            gpu.Graph.Push(top);

            // Disk: activity, and the space left on the fixed drives.
            disk.Value.Text = Percent(diskActive);
            disk.Graph.Push(diskActive);
            long total = 0, free = 0;
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    total += d.TotalSize;
                    free += d.TotalFreeSpace;
                }
            }
            catch (Exception) { }
            disk.Detail.Text = total > 0 ? Gb(free) + " free of " + Gb(total) : "";
        }

        /// <summary>A Celsius reading in the unit chosen in Settings > Weather.</summary>
        static string Temperature(double c)
        {
            bool f = Core.Settings.Get("Weather", "Units", "C").ToUpperInvariant() == "F";
            return f ? Math.Round(c * 9 / 5 + 32) + "°F" : Math.Round(c) + "°C";
        }

        static string Gb(long bytes)
        {
            double gb = bytes / 1073741824.0;
            return (gb >= 100 ? gb.ToString("0", CultureInfo.CurrentCulture) : gb.ToString("0.0", CultureInfo.CurrentCulture)) + " GB";
        }
    }

    /// <summary>
    /// A real-time area graph of the last minute (one point a second, newest on the right), 0-100,
    /// over a faint grid, like Task Manager's. Draws itself directly (no child elements) and only
    /// when a new point arrives.
    /// </summary>
    public sealed class AreaGraph : FrameworkElement
    {
        const int Capacity = 60;
        readonly List<double> points = new List<double>();

        static readonly Pen GridPen = FrozenPen(Color.FromArgb(22, 255, 255, 255), 1);
        static readonly Pen LinePen = FrozenPen(Color.FromArgb(235, 255, 255, 255), 1.4);
        static readonly Brush AreaFill = MakeFill();

        static Pen FrozenPen(Color c, double w)
        {
            Pen p = new Pen(new SolidColorBrush(c), w) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        static Brush MakeFill()
        {
            // A flat translucent fill: looks the same as a gradient here and costs less to redraw.
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
            b.Freeze();
            return b;
        }

        public AreaGraph()
        {
            ClipToBounds = true;
            SnapsToDevicePixels = true;
        }

        public void Push(double v)
        {
            if (double.IsNaN(v)) return;
            points.Add(Math.Max(0, Math.Min(100, v)));
            if (points.Count > Capacity) points.RemoveAt(0);
            InvalidateVisual();
        }

        public void Clear()
        {
            points.Clear();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            // Grid: quarters across, six columns (10 s each).
            for (int i = 1; i < 4; i++) { double y = Math.Round(h * i / 4) + 0.5; dc.DrawLine(GridPen, new Point(0, y), new Point(w, y)); }
            for (int i = 1; i < 6; i++) { double x = Math.Round(w * i / 6) + 0.5; dc.DrawLine(GridPen, new Point(x, 0), new Point(x, h)); }
            dc.DrawRectangle(null, GridPen, new Rect(0.5, 0.5, w - 1, h - 1));

            int n = points.Count;
            if (n == 0) return;
            double step = w / (Capacity - 1);
            Func<int, Point> at = i => new Point(w - (n - 1 - i) * step, h - 1 - (h - 2) * points[i] / 100);

            StreamGeometry area = new StreamGeometry();
            using (StreamGeometryContext c = area.Open())
            {
                c.BeginFigure(new Point(at(0).X, h), true, true);
                for (int i = 0; i < n; i++) c.LineTo(at(i), false, false);
                c.LineTo(new Point(w, h), false, false);
            }
            area.Freeze();
            dc.DrawGeometry(AreaFill, null, area);

            if (n < 2) return;
            StreamGeometry line = new StreamGeometry();
            using (StreamGeometryContext c = line.Open())
            {
                c.BeginFigure(at(0), false, false);
                for (int i = 1; i < n; i++) c.LineTo(at(i), true, true);
            }
            line.Freeze();
            dc.DrawGeometry(null, LinePen, line);
        }
    }
}
