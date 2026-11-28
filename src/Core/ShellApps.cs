using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Notch.Core
{
    /// <summary>
    /// Start-menu apps by their app ID (as PowerShell's Get-StartApps lists them, e.g.
    /// "Microsoft.VisualStudioCode"): their real icon, from the shell, and launching them the same
    /// way the Start menu does (shell:AppsFolder). Also accepts a plain file path.
    /// </summary>
    public static class ShellApps
    {
        static string ParsingName(string target)
        {
            return target.Contains("\\") && (System.IO.File.Exists(target) || System.IO.Directory.Exists(target)) ? target : @"shell:AppsFolder\" + target;
        }

        /// <summary>Is there such a Start-menu app (or file)?</summary>
        public static bool Exists(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            IShellItemImageFactory f;
            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(ParsingName(target), IntPtr.Zero, ref iid, out f) != 0 || f == null) return false;
            Marshal.ReleaseComObject(f);
            return true;
        }

        /// <summary>The app's icon at the given pixel size, with transparency, or null.</summary>
        public static ImageSource Icon(string target, int size)
        {
            IShellItemImageFactory f = null;
            IntPtr hbmp = IntPtr.Zero;
            try
            {
                Guid iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(ParsingName(target), IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
                // SIIGBF_ICONONLY | SIIGBF_SCALEUP: scale small icons up instead of drawing them
                // inside a framed square (which Windows otherwise does for icons without big sizes)
                if (f.GetImage(new SIZE { cx = size, cy = size }, 0x4 | 0x100, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
                return FromHBitmap(hbmp);
            }
            catch (Exception) { return null; }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                if (f != null) Marshal.ReleaseComObject(f);
            }
        }

        /// <summary>
        /// A preview of a file the way Explorer shows it: a real thumbnail for pictures, videos and
        /// documents that have one, otherwise the file's icon. Null if Windows has neither.
        /// </summary>
        public static ImageSource Thumbnail(string path, int size)
        {
            IShellItemImageFactory f = null;
            IntPtr hbmp = IntPtr.Zero;
            try
            {
                Guid iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
                // SIIGBF_BIGGERSIZEOK: thumbnail if there is one, else the icon
                if (f.GetImage(new SIZE { cx = size, cy = size }, 0x1, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
                return FromHBitmap(hbmp);
            }
            catch (Exception) { return null; }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                if (f != null) Marshal.ReleaseComObject(f);
            }
        }

        /// <summary>Opens the app the way the Start menu does. Returns false if Windows couldn't.</summary>
        public static bool Launch(string target)
        {
            try
            {
                if (target.Contains("\\") && System.IO.File.Exists(target)) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                else Process.Start("explorer.exe", @"shell:AppsFolder\" + target);
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The shell hands back a 32-bit DIB with premultiplied alpha. WPF's own conversion drops the
        /// alpha (black corners), so copy the pixels directly, flipping bottom-up bitmaps.
        /// </summary>
        static ImageSource FromHBitmap(IntPtr hbmp)
        {
            DIBSECTION ds = new DIBSECTION();
            if (GetObject(hbmp, Marshal.SizeOf(typeof(DIBSECTION)), ref ds) == 0 || ds.dsBm.bmBits == IntPtr.Zero || ds.dsBm.bmBitsPixel != 32) return null;
            int w = ds.dsBm.bmWidth, h = ds.dsBm.bmHeight, stride = ds.dsBm.bmWidthBytes;
            // Icons usually come back with straight alpha, thumbnails premultiplied. Reading straight
            // alpha as premultiplied brightens every soft edge (white specks around icons), so check:
            // in premultiplied pixels no colour channel can exceed the alpha.
            byte[] px = new byte[stride * h];
            Marshal.Copy(ds.dsBm.bmBits, px, 0, px.Length);
            bool straight = false;
            for (int i = 0; i < px.Length; i += 4)
            {
                byte a = px[i + 3];
                if (px[i] > a || px[i + 1] > a || px[i + 2] > a) { straight = true; break; }
            }
            BitmapSource src = BitmapSource.Create(w, h, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, px, stride);
            if (ds.dsBmih.biHeight > 0) src = new TransformedBitmap(src, new ScaleTransform(1, -1)); // bottom-up rows
            src.Freeze();
            return src;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint bf0, bf1, bf2; public IntPtr dshSection; public uint dsOffset; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref DIBSECTION obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    }
}
