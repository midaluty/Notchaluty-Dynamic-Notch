using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Notch.Core
{
    /// <summary>
    /// The "Glass" style's blur. Windows can blur what's behind a window (the old Aero glass
    /// effect, via SetWindowCompositionAttribute), but it always blurs the window's whole
    /// rectangle: it ignores the notch window's see-through pixels and any window region. So the
    /// blur is built from a few empty, click-through windows kept just below the notch: one for
    /// the middle of the surface, and thin horizontal strips that step in along each rounded
    /// corner, all inside the curve so no square corner shows. Windows does the blurring, so it
    /// costs nothing per frame; the strips are only moved while the notch changes shape.
    /// </summary>
    sealed class Glass : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct AccentPolicy { public int AccentState, AccentFlags; public uint GradientColor; public int AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX
        {
            public int cbSize, style;
            public WndProc lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);

        const int WCA_ACCENT_POLICY = 19, ACCENT_ENABLE_BLURBEHIND = 3;
        const uint WS_POPUP = 0x80000000;
        const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;
        const uint WM_NCHITTEST = 0x84, WM_MOUSEACTIVATE = 0x21;
        const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4;
        const int BLACK_BRUSH = 4;
        const string ClassName = "NotchGlassBackdrop";
        const double StripPx = 2.5, CoarseStripPx = 6; // height of each corner step (device pixels): smaller = smoother curve, more windows to move

        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int n);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr info, IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr info);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int i);

        static WndProc proc; // kept alive for the class's lifetime
        static bool registered;
        readonly List<IntPtr> windows = new List<IntPtr>();
        readonly List<bool> visible = new List<bool>();
        string placed = "";

        struct Strip { public int X, Y, W, H; }

        public Glass()
        {
            if (registered) return;
            proc = (h, msg, w, l) =>
            {
                if (msg == WM_NCHITTEST) return new IntPtr(-1);     // HTTRANSPARENT: clicks go to the notch
                if (msg == WM_MOUSEACTIVATE) return new IntPtr(3);  // MA_NOACTIVATE
                return DefWindowProc(h, msg, w, l);
            };
            // Painted black: with the blur on, black pixels show the blur instead.
            WNDCLASSEX c = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = proc, hInstance = GetModuleHandle(null), hbrBackground = GetStockObject(BLACK_BRUSH), lpszClassName = ClassName };
            RegisterClassEx(ref c);
            registered = true;
        }

        IntPtr NewWindow()
        {
            IntPtr h = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT, ClassName, "", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (h != IntPtr.Zero) SetBlur(h);
            return h;
        }

        static void SetBlur(IntPtr h)
        {
            AccentPolicy accent = new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                WindowCompositionAttributeData data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(h, ref data);
            }
            catch (Exception) { }
            finally { Marshal.FreeHGlobal(ptr); }
        }

        /// <summary>
        /// Puts the blur under a rounded rectangle on screen (device pixels) with its own top and
        /// bottom corner radii, just below <paramref name="above"/> in the z-order. Empty hides it.
        /// </summary>
        public void Place(IntPtr above, int x, int y, int w, int h, int topRadius, int bottomRadius, bool restack, bool coarse)
        {
            if (w <= 0 || h <= 0) { Hide(); return; }
            string key = x + "," + y + "," + w + "," + h + "," + topRadius + "," + bottomRadius + (coarse ? "~" : "");
            if (key == placed && !restack) return;
            placed = key;

            List<Strip> strips = Shape(w, h, Math.Min(topRadius, Math.Min(w, h) / 2), Math.Min(bottomRadius, Math.Min(w, h) / 2), coarse ? CoarseStripPx : StripPx);
            while (windows.Count < strips.Count)
            {
                IntPtr nw = NewWindow();
                if (nw == IntPtr.Zero) break;
                windows.Add(nw);
                visible.Add(false);
            }
            IntPtr batch = BeginDeferWindowPos(windows.Count);
            for (int i = 0; i < windows.Count; i++)
            {
                if (i < strips.Count)
                {
                    Strip s = strips[i];
                    IntPtr after = i == 0 ? above : windows[i - 1]; // chained below the notch in list order
                    if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, windows[i], after, x + s.X, y + s.Y, s.W, s.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    else SetWindowPos(windows[i], after, x + s.X, y + s.Y, s.W, s.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    visible[i] = true;
                }
                else if (visible[i])
                {
                    if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, windows[i], IntPtr.Zero, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER);
                    else SetWindowPos(windows[i], IntPtr.Zero, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER);
                    visible[i] = false;
                }
            }
            if (batch != IntPtr.Zero) EndDeferWindowPos(batch);
        }

        /// <summary>
        /// Splits a rounded rectangle into rectangles that all lie inside it: the middle band,
        /// then strips stepping in along the top and bottom corners (each as wide as the curve
        /// allows at its far edge).
        /// </summary>
        /// <remarks>
        /// Each corner step is a tall window reaching back to the middle band, not a thin strip:
        /// Windows blurs each window on its own, so a few-pixel strip would barely blur and show as
        /// bands. The windows overlap, wider ones on top, so each shows only its own step. The
        /// list is in z-order, top first.
        /// </remarks>
        static List<Strip> Shape(int w, int h, int topR, int botR, double step)
        {
            List<Strip> list = new List<Strip>();
            int midTop = topR, midBottom = h - botR;
            if (midBottom > midTop) list.Add(new Strip { X = 0, Y = midTop, W = w, H = midBottom - midTop });
            // Bottom corners: steps from the middle down, widest (highest) first.
            AddCorner(list, w, midBottom, botR, false, midTop, step);
            // Top corners: steps from the middle up, widest (lowest) first.
            AddCorner(list, w, 0, topR, true, midBottom, step);
            return list;
        }

        static void AddCorner(List<Strip> list, int w, int top, int r, bool upper, int reach, double step)
        {
            if (r <= 0) return;
            int n = Math.Max(1, (int)Math.Ceiling(r / step));
            for (int k = 0; k < n; k++)
            {
                int i = upper ? n - 1 - k : k; // nearest the middle first
                int y0 = top + (int)Math.Round((double)r * i / n), y1 = top + (int)Math.Round((double)r * (i + 1) / n);
                if (y1 <= y0) continue;
                // Distance of the step's outer edge from the corner circle's centre line.
                double dy = upper ? r - (y0 - top) : y1 - top;
                double inset = r - Math.Sqrt(Math.Max(0, (double)r * r - dy * dy));
                int x0 = (int)Math.Ceiling(inset);
                if (w - 2 * x0 <= 0) continue;
                int from = upper ? y0 : Math.Min(reach, y0), to = upper ? Math.Max(reach, y1) : y1;
                list.Add(new Strip { X = x0, Y = from, W = w - 2 * x0, H = to - from });
            }
        }

        public void Hide()
        {
            placed = "";
            for (int i = 0; i < windows.Count; i++)
            {
                if (!visible[i]) continue;
                SetWindowPos(windows[i], IntPtr.Zero, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER);
                visible[i] = false;
            }
        }

        public void Dispose()
        {
            foreach (IntPtr h in windows) DestroyWindow(h);
            windows.Clear();
            visible.Clear();
        }
    }
}
