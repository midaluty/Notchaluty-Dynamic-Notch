using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Notch.Services
{
    /// <summary>
    /// Recent things copied to the clipboard (text, files, pictures), newest first, for the Notes
    /// tab. Event-driven: Windows tells the notch window when the clipboard changes
    /// (AddClipboardFormatListener), so nothing polls.
    ///
    /// Privacy: kept in memory only (never written to disk) and cleared when Notch closes. Copies
    /// that apps mark as private (password managers set "ExcludeClipboardContentFromMonitorProcessing"
    /// or CanIncludeInClipboardHistory = 0, the same markers Windows' own clipboard history obeys)
    /// are never recorded.
    /// </summary>
    public static class ClipboardHistory
    {
        public enum Kind { Text, Files, Image }

        public sealed class Entry
        {
            public Kind Kind;
            public string Text;               // the text, or the file paths (one per line)
            public BitmapSource Image;        // small preview for pictures
            public int ImageWidth, ImageHeight;
            public DateTime At;
        }

        public static readonly List<Entry> Items = new List<Entry>();
        public static event EventHandler Changed;
        const int Max = 15, MaxText = 20000;

        static Dispatcher ui;
        static bool selfCopy;                 // ignore the change we cause when re-copying an item

        public static void Start(IntPtr hwnd, Dispatcher dispatcher)
        {
            ui = dispatcher;
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src == null || !AddClipboardFormatListener(hwnd)) return;
            src.AddHook(Hook);
        }

        static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_CLIPBOARDUPDATE = 0x031D;
            if (msg == WM_CLIPBOARDUPDATE)
                // Read it a moment later: the copying app may still be adding formats.
                ui.BeginInvoke(new Action(() => Capture(3)), DispatcherPriority.Background);
            return IntPtr.Zero;
        }

        static void Capture(int triesLeft)
        {
            if (selfCopy) { selfCopy = false; return; }
            Entry e = null;
            try
            {
                IDataObject d = Clipboard.GetDataObject();
                if (d == null || IsPrivate(d)) return;
                if (d.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] files = d.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0) e = new Entry { Kind = Kind.Files, Text = string.Join("\n", files) };
                }
                else if (d.GetDataPresent(DataFormats.UnicodeText))
                {
                    string t = d.GetData(DataFormats.UnicodeText) as string;
                    if (!string.IsNullOrWhiteSpace(t)) e = new Entry { Kind = Kind.Text, Text = t.Length > MaxText ? t.Substring(0, MaxText) : t };
                }
                else if (d.GetDataPresent(DataFormats.Bitmap))
                {
                    BitmapSource img = Clipboard.GetImage();
                    if (img != null)
                    {
                        // Keep only a small preview, not the full picture.
                        double scale = Math.Min(1.0, 96.0 / Math.Max(img.PixelWidth, img.PixelHeight));
                        BitmapSource small = new TransformedBitmap(img, new System.Windows.Media.ScaleTransform(scale, scale));
                        WriteableBitmap copy = new WriteableBitmap(small);
                        copy.Freeze();
                        e = new Entry { Kind = Kind.Image, Image = copy, ImageWidth = img.PixelWidth, ImageHeight = img.PixelHeight, Text = "Picture " + img.PixelWidth + " × " + img.PixelHeight };
                    }
                }
            }
            catch (COMException)
            {
                // The clipboard is busy (another app has it open): try again shortly.
                if (triesLeft > 0)
                {
                    DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                    t.Tick += delegate { t.Stop(); Capture(triesLeft - 1); };
                    t.Start();
                }
                return;
            }
            catch (Exception) { return; }
            if (e == null) return;
            e.At = DateTime.Now;
            // Copying the same thing again moves it to the top instead of adding a duplicate.
            Items.RemoveAll(x => x.Kind == e.Kind && x.Kind != Kind.Image && x.Text == e.Text);
            Items.Insert(0, e);
            while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        /// <summary>Apps mark sensitive copies (passwords) so clipboard histories skip them.</summary>
        static bool IsPrivate(IDataObject d)
        {
            if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return true;
            if (d.GetDataPresent("Clipboard Viewer Ignore")) return true;
            if (d.GetDataPresent("CanIncludeInClipboardHistory"))
            {
                MemoryStream m = d.GetData("CanIncludeInClipboardHistory") as MemoryStream;
                if (m != null && m.Length >= 4) { byte[] b = m.ToArray(); if (BitConverter.ToInt32(b, 0) == 0) return true; }
            }
            return false;
        }

        /// <summary>Puts an entry back on the clipboard (moves it to the top of the list).</summary>
        public static bool CopyBack(Entry e)
        {
            try
            {
                if (e.Kind == Kind.Text) Clipboard.SetText(e.Text);
                else if (e.Kind == Kind.Files)
                {
                    StringCollection files = new StringCollection();
                    files.AddRange(e.Text.Split('\n'));
                    Clipboard.SetFileDropList(files);
                }
                else return false; // only a preview of pictures is kept
                selfCopy = true;
                Items.Remove(e);
                e.At = DateTime.Now;
                Items.Insert(0, e);
                if (Changed != null) Changed(null, EventArgs.Empty);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static void Clear()
        {
            Items.Clear();
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool AddClipboardFormatListener(IntPtr hwnd);
    }
}
