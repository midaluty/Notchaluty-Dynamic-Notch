using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using Notch.Core;
using Notch.Services;

namespace Notch.UI.Tabs
{
    /// <summary>
    /// A drop shelf: drag files or folders onto the notch and they're copied into the chosen folder.
    ///
    ///   [folder]  Save to  Downloads                     [Change] [Open]
    ///             C:\Users\you\Downloads
    ///   ┌ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─┐
    ///     Drop files on the notch to save them here
    ///   └ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─┘
    ///   Recently saved: icon, name (click to open, folder button to show it in Explorer)
    ///
    /// The dropping itself is handled by the notch window (so a drop anywhere on the notch works);
    /// see NotchWindow's drag-and-drop section and Services\FileShelf.
    /// </summary>
    public sealed class FilesTab : PanelTab
    {
        public override string Title { get { return "Files"; } }
        public override string Glyph { get { return "\uE8B7"; } } // folder
        public override System.Windows.Media.Geometry Icon { get { return Ui.TabFiles; } }

        TextBlock folderName, folderPath, dropText, status;
        Grid zone;
        FrameworkElement zoneIdle, arrow;
        StackPanel previewRow;
        string previewKey;
        Border dropZone;
        Rectangle dash;
        StackPanel recent;
        TextBlock recentHead;

        static readonly Brush DashIdle = Ui.Frozen(Color.FromArgb(70, 255, 255, 255));
        static readonly Brush DashActive = Ui.Frozen(Color.FromArgb(230, 255, 255, 255));
        static readonly Brush ZoneActive = Ui.Frozen(Color.FromArgb(26, 255, 255, 255));

        public override FrameworkElement Build()
        {
            StackPanel root = new StackPanel();

            // ---- where files go
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // The folder picture (assets\folder.png); the plain glyph only if it's missing.
            ImageSource folderPicture = Ui.Asset("folder.png", 96); // shown at 44 px
            FrameworkElement folderIcon = folderPicture != null
                ? (FrameworkElement)new Image { Source = folderPicture, Width = 44, Height = 44, Stretch = Stretch.Uniform }
                : new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = Ui.Control, Child = Ui.Glyph(Glyph, 17, Ui.Text) };
            folderIcon.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(folderIcon, BitmapScalingMode.HighQuality);
            head.Children.Add(folderIcon);
            StackPanel names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 10, 0) };
            StackPanel line1 = new StackPanel { Orientation = Orientation.Horizontal };
            line1.Children.Add(Ui.Label("Save to ", 14, Ui.TextSecondary));
            folderName = Ui.Label("", 14, Ui.Text, FontWeights.Bold);
            line1.Children.Add(folderName);
            names.Children.Add(line1);
            // Just "Save to <folder>": the full path is in the tooltip, not on screen.
            folderPath = Ui.Label("", 11.5, Ui.TextFaint);
            line1.Background = Brushes.Transparent; // so the whole line shows the tooltip
            Grid.SetColumn(names, 1);
            head.Children.Add(names);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Pressable change = Pill("Change", "Choose the folder dropped files are saved to");
            change.Click += delegate { ChooseFolder(); };
            Pressable open = Pill("Open", "Open the folder in File Explorer");
            open.Margin = new Thickness(6, 0, 0, 0);
            open.Click += delegate { if (Host != null) Host.ClosePanel(); Start("explorer.exe", "\"" + FileShelf.Folder + "\""); };
            buttons.Children.Add(change);
            buttons.Children.Add(open);
            Grid.SetColumn(buttons, 2);
            head.Children.Add(buttons);
            root.Children.Add(head);

            // ---- drop zone (dashed outline that lights up while something is dragged over the notch)
            zone = new Grid { Height = 92, Margin = new Thickness(0, 14, 0, 0) };
            dropZone = new Border { CornerRadius = new CornerRadius(18) };
            zone.Children.Add(dropZone);
            dash = new Rectangle { RadiusX = 18, RadiusY = 18, Stroke = DashIdle, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 5, 4 } };
            zone.Children.Add(dash);
            StackPanel zoneText = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrow = Ui.Glyph("\uE898", 20, Ui.TextSecondary); // upload arrow
            zoneText.Children.Add(arrow);
            // While dragging: what's being dropped (thumbnails / icons and names), above the text.
            previewRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
            zoneText.Children.Add(previewRow);
            dropText = Ui.Label("Drop files on the notch to save them here", 13, Ui.TextSecondary);
            dropText.HorizontalAlignment = HorizontalAlignment.Center;
            dropText.Margin = new Thickness(0, 8, 0, 0);
            zoneText.Children.Add(dropText);
            zone.Children.Add(zoneText);
            zoneIdle = arrow;
            root.Children.Add(zone);

            status = Ui.Label("", 12, Ui.TextSecondary);
            status.Margin = new Thickness(2, 8, 0, 0);
            status.TextWrapping = TextWrapping.Wrap;
            status.TextTrimming = TextTrimming.None;
            status.Visibility = Visibility.Collapsed;
            root.Children.Add(status);

            // ---- recently saved
            recentHead = Ui.Label("Recently saved", 11.5, Ui.TextSecondary, FontWeights.Bold);
            recentHead.Margin = new Thickness(2, 14, 0, 4);
            root.Children.Add(recentHead);
            recent = new StackPanel();
            root.Children.Add(recent);

            shelfChanged = delegate { Refresh(); };
            FileShelf.Changed += shelfChanged;
            Refresh();
            return root;
        }

        public override void OnShown() { Refresh(); }

        EventHandler shelfChanged;

        // The folder and recent items are re-read when it's rebuilt, so nothing is lost.
        public override bool KeepWhenClosed { get { return false; } }

        public override void Release()
        {
            if (shelfChanged != null) FileShelf.Changed -= shelfChanged;
            shelfChanged = null;
        }

        void Refresh()
        {
            if (folderName == null) return;
            string f = FileShelf.Folder;
            folderName.Text = Path.GetFileName(f.TrimEnd('\\'));
            if (folderName.Text.Length == 0) folderName.Text = f;
            folderPath.Text = f;
            ((FrameworkElement)folderName.Parent).ToolTip = f;

            recent.Children.Clear();
            List<string> items;
            lock (FileShelf.Recent) items = new List<string>(FileShelf.Recent);
            items.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
            recentHead.Visibility = recent.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (string p in items.GetRange(0, Math.Min(4, items.Count))) recent.Children.Add(RecentRow(p));
        }

        FrameworkElement RecentRow(string path)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ImageSource icon = ShellApps.Icon(path, 32);
            FrameworkElement iconEl = icon != null
                ? (FrameworkElement)new Image { Source = icon, Width = 20, Height = 20 }
                : Ui.Glyph(Directory.Exists(path) ? "\uE8B7" : "\uE8A5", 14, Ui.TextSecondary);
            iconEl.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(iconEl);
            TextBlock name = Ui.Label(Path.GetFileName(path), 13, Ui.Text);
            name.Margin = new Thickness(10, 0, 8, 0);
            Grid.SetColumn(name, 1);
            g.Children.Add(name);

            Pressable show = new Pressable { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = Ui.Glyph("\uE838", 12, Ui.TextSecondary), ToolTip = "Show in File Explorer" };
            show.SetColors(Brushes.Transparent, Ui.ControlHover);
            show.Click += delegate { if (Host != null) Host.ClosePanel(); Start("explorer.exe", "/select,\"" + path + "\""); };
            Grid.SetColumn(show, 2);
            g.Children.Add(show);

            Pressable row = new Pressable { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 4, 4, 4), Child = g, ToolTip = "Open " + path };
            row.SetColors(Brushes.Transparent, Ui.Control);
            row.Click += delegate { if (Host != null) Host.ClosePanel(); Start(path, null); };
            return row;
        }

        /// <summary>
        /// Called by the notch while files are dragged over it (null when the drag ends): lights up
        /// the drop zone and previews what's being dropped.
        /// </summary>
        public void SetDragActive(bool active, string[] files)
        {
            if (dash == null) return;
            active = active && files != null && files.Length > 0;
            dash.Stroke = active ? DashActive : DashIdle;
            dropZone.Background = active ? ZoneActive : null;
            dropText.Foreground = active ? Ui.Text : Ui.TextSecondary;
            arrow.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            previewRow.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (!active)
            {
                previewKey = null;
                previewRow.Children.Clear();
                zone.Height = 92;
                dropText.Text = "Drop files on the notch to save them here";
                return;
            }
            string key = string.Join("|", files);
            if (key == previewKey) return; // drag-over fires constantly; build the preview once
            previewKey = key;
            BuildPreview(files);
            zone.Height = 142;
            dropText.Text = "Release to save " + (files.Length == 1 ? "it" : files.Length + " items") + " in " + folderName.Text + Summary(files);
        }

        void BuildPreview(string[] files)
        {
            previewRow.Children.Clear();
            int shown = Math.Min(files.Length, 4);
            for (int i = 0; i < shown; i++) previewRow.Children.Add(PreviewItem(files[i]));
            if (files.Length > shown)
            {
                Border more = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), Background = Ui.Control, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Top };
                more.Child = Ui.Label("+" + (files.Length - shown), 15, Ui.Text, FontWeights.Bold);
                ((TextBlock)more.Child).HorizontalAlignment = HorizontalAlignment.Center;
                previewRow.Children.Add(more);
            }
        }

        /// <summary>A thumbnail (pictures, videos and documents that have one) or the file's icon, with its name.</summary>
        static FrameworkElement PreviewItem(string path)
        {
            StackPanel item = new StackPanel { Width = 76, Margin = new Thickness(4, 0, 4, 0) };
            ImageSource thumb = ShellApps.Thumbnail(path, 96);
            Border box = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center };
            if (thumb != null && IsPicture(path))
            {
                // Pictures fill a rounded square, like a photo thumbnail.
                box.Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill };
            }
            else if (thumb != null)
            {
                box.Child = new Image { Source = thumb, Width = 48, Height = 48, Stretch = Stretch.Uniform };
            }
            else
            {
                box.Background = Ui.Control;
                box.Child = Ui.Glyph(Directory.Exists(path) ? "\uE8B7" : "\uE8A5", 20, Ui.TextSecondary);
            }
            RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.HighQuality);
            item.Children.Add(box);
            TextBlock name = Ui.Label(Path.GetFileName(path.TrimEnd('\\')), 11, Ui.TextSecondary);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.MaxWidth = 76;
            name.Margin = new Thickness(0, 5, 0, 0);
            item.Children.Add(name);
            item.ToolTip = path;
            return item;
        }

        static bool IsPicture(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".jpg" || e == ".jpeg" || e == ".png" || e == ".gif" || e == ".bmp" || e == ".webp" || e == ".heic" || e == ".tif" || e == ".tiff";
        }

        /// <summary>" · 4.2 MB" for files (folders aren't measured: that could take a while).</summary>
        static string Summary(string[] files)
        {
            long total = 0;
            bool any = false;
            foreach (string f in files)
            {
                try { if (File.Exists(f)) { total += new FileInfo(f).Length; any = true; } } catch (Exception) { }
            }
            if (!any) return "";
            string[] units = { "bytes", "KB", "MB", "GB" };
            double v = total;
            int u = 0;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            return " · " + (u == 0 ? v.ToString("0") : v.ToString(v < 10 ? "0.0" : "0")) + " " + units[u];
        }

        /// <summary>Shows how a drop went.</summary>
        public void ShowStatus(string text, bool error)
        {
            if (status == null) return;
            status.Text = text;
            status.Foreground = error ? Ui.Warning : Ui.TextSecondary;
            status.Visibility = Visibility.Visible;
        }

        void ChooseFolder()
        {
            if (Host == null) return;
            IntPtr owner = new WindowInteropHelper(Host).Handle;
            Host.KeepOpen = true; // the dialog takes focus; don't close the panel meanwhile
            string chosen;
            try { chosen = FolderPicker.Pick(owner, "Choose where files dropped on the notch are saved", FileShelf.Folder); }
            finally { Host.KeepOpen = false; }
            if (chosen != null)
            {
                FileShelf.SetFolder(chosen);
                ShowStatus("Files you drop will now be saved in " + chosen, false);
            }
            Host.Activate();
        }

        static Pressable Pill(string text, string tooltip)
        {
            return new Pressable { Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(13, 0, 13, 0), Child = Ui.Label(text, 12.5, Ui.Text, FontWeights.Bold), ToolTip = tooltip };
        }

        static void Start(string file, string args)
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo(file) { UseShellExecute = true };
                if (args != null) p.Arguments = args;
                Process.Start(p);
            }
            catch (Exception) { }
        }
    }
}
