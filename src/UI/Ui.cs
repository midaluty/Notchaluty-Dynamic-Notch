using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Notch.UI
{
    /// <summary>
    /// Shared look: colours, fonts, the glass surface and small building blocks, so every part
    /// of the notch and panel looks the same. Change the design here.
    /// </summary>
    public static class Ui
    {
        /// <summary>
        /// Text font: the first installed one from notch.ini [Notch] Font (a comma-separated list,
        /// WPF falls back along it). Default prefers Apple's San Francisco, then Inter (a free
        /// look-alike), then Windows' Segoe UI Variable. Set before the window is built.
        /// </summary>
        public static FontFamily TextFont = new FontFamily("SF Pro Display, SF Pro Text, SF UI Display, SF UI Text, Inter, Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily SymbolFont = new FontFamily("Segoe UI Symbol");

        /// <summary>
        /// Light theme (notch.ini [Notch] Theme=Light): a light surface with dark text. Read once at
        /// start-up (the colours below are built from it), so switching restarts Notch.
        /// Declared first: static fields are set up in order.
        /// </summary>
        public static readonly bool Light = Notch.Core.Settings.Get("Notch", "Theme", "Dark").Equals("Light", StringComparison.OrdinalIgnoreCase);

        /// <summary>Text size (notch.ini [Notch] TextSize=Small|Medium|Large), read at start-up like the theme.</summary>
        public static readonly string TextSizeName = NormalTextSize(Notch.Core.Settings.Get("Notch", "TextSize", "Medium"));

        /// <summary>How much text is scaled: Small 0.92, Medium 1, Large 1.1 (a touch, so layouts still fit).</summary>
        public static readonly double TextScale = TextSizeName == "Small" ? 0.92 : TextSizeName == "Large" ? 1.1 : 1.0;

        public static string NormalTextSize(string v)
        {
            if (string.Equals(v, "Small", StringComparison.OrdinalIgnoreCase)) return "Small";
            if (string.Equals(v, "Large", StringComparison.OrdinalIgnoreCase)) return "Large";
            return "Medium";
        }

        /// <summary>The text colour at an alpha: white on the dark theme, near-black on the light one.</summary>
        public static Color Ink(byte alpha) { return Light ? Color.FromArgb(alpha, 0x1C, 0x1C, 0x1E) : Color.FromArgb(alpha, 255, 255, 255); }

        /// <summary>A colour for each theme.</summary>
        public static Color Pick(Color dark, Color light) { return Light ? light : dark; }

        public static readonly Brush Text = Frozen(Ink(255));
        public static readonly Brush TextSecondary = Frozen(Ink(178));
        public static readonly Brush TextFaint = Frozen(Ink(110));
        public static readonly Brush Control = Frozen(Ink(30));
        public static readonly Brush ControlHover = Frozen(Ink(48));
        public static readonly Brush ControlPressed = Frozen(Ink(22));
        public static readonly Brush On = Frozen(Light ? Color.FromArgb(235, 0x1C, 0x1C, 0x1E) : Color.FromArgb(235, 255, 255, 255));
        public static readonly Brush OnText = Frozen(Light ? Colors.White : Color.FromArgb(255, 20, 20, 24));
        public static readonly Brush Divider = Frozen(Ink(28));
        /// <summary>Small menus and pop-ups (solid, on top of everything).</summary>
        public static readonly Brush MenuSurface = Frozen(Pick(Color.FromRgb(28, 28, 30), Color.FromRgb(250, 250, 252)));
        public static readonly Brush Warning = Frozen(Color.FromArgb(255, 255, 120, 110));

        /// <summary>12-hour clock (Settings > Clock); set from notch.ini [Notch] TimeFormat.</summary>
        public static bool Use12Hour;

        /// <summary>A time of day as the clock setting says: 14:05, or 2:05 PM.</summary>
        public static string Time(DateTime t)
        {
            return Use12Hour ? t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Reduced motion: true when animations should be skipped.</summary>
        public static bool ReduceMotion;

        public static SolidColorBrush Frozen(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>The notch surface: flat black (#000000), no gradient, border or shadow. Opacity 0-100.</summary>
        public static Brush Surface(int opacity)
        {
            byte a = (byte)Math.Round(Math.Max(0, Math.Min(100, opacity)) * 2.55);
            return Frozen(Light ? Color.FromArgb(a, 0xF5, 0xF5, 0xF7) : Color.FromArgb(a, 0, 0, 0));
        }

        /// <summary>
        /// The surface for a style (notch.ini [Notch] Style): Black (flat #000000), Graphite (a
        /// soft dark grey) or Glass (a frosted, see-through tint, a little lighter at the top like
        /// light catching it). Opacity 0-100 scales it.
        /// </summary>
        public static Brush SurfaceFor(string style, int opacity)
        {
            double k = Math.Max(0, Math.Min(100, opacity)) / 100.0;
            if (string.Equals(style, "Graphite", StringComparison.OrdinalIgnoreCase))
                return Frozen(Light ? Color.FromArgb((byte)Math.Round(255 * k), 0xE4, 0xE4, 0xE9) : Color.FromArgb((byte)Math.Round(255 * k), 0x1C, 0x1C, 0x1E));
            if (string.Equals(style, "Glass", StringComparison.OrdinalIgnoreCase))
            {
                LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                g.GradientStops.Add(new GradientStop(Light ? Color.FromArgb((byte)Math.Round(222 * k), 255, 255, 255) : Color.FromArgb((byte)Math.Round(178 * k), 50, 50, 58), 0));
                g.GradientStops.Add(new GradientStop(Light ? Color.FromArgb((byte)Math.Round(240 * k), 234, 234, 240) : Color.FromArgb((byte)Math.Round(212 * k), 16, 16, 20), 1));
                g.Freeze();
                return g;
            }
            return Surface(opacity);
        }

        /// <summary>The thin edge highlight: brighter at the top, fading down the sides, like light on a glass rim.</summary>
        public static readonly Brush EdgeHighlight = MakeEdge();

        static Brush MakeEdge()
        {
            LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            // Light theme: a soft dark rim instead (a light one wouldn't show on a light surface).
            g.GradientStops.Add(new GradientStop(Light ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255), 0));
            g.GradientStops.Add(new GradientStop(Light ? Color.FromArgb(22, 0, 0, 0) : Color.FromArgb(34, 255, 255, 255), 0.45));
            g.GradientStops.Add(new GradientStop(Light ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(52, 255, 255, 255), 1));
            g.Freeze();
            return g;
        }

        /// <summary>The rim's brightest colour (at the top), also used for the ears' curved rims.</summary>
        public static Color EdgeTop { get { return Light ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255); } }

        /// <summary>
        /// The rim for a notch attached to the screen edge: nothing for the top <paramref name="earHeight"/>
        /// pixels of the sides (the ears' curved rims take over there), then bright, softening further
        /// down. In pixels, so it doesn't depend on how tall the notch or panel is.
        /// </summary>
        /// <param name="surfaceTop">The surface's colour at the top: the rim takes it beside the ears
        /// (a border isn't painted over by the surface, so transparent would leave a gap).</param>
        public static Brush AttachedEdge(double earHeight, Color surfaceTop)
        {
            Color mid = Light ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(44, 255, 255, 255);
            LinearGradientBrush g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, earHeight + 16) };
            g.GradientStops.Add(new GradientStop(surfaceTop, 0));
            g.GradientStops.Add(new GradientStop(surfaceTop, earHeight / (earHeight + 16)));
            g.GradientStops.Add(new GradientStop(EdgeTop, (earHeight + 0.5) / (earHeight + 16)));
            g.GradientStops.Add(new GradientStop(mid, 1));
            g.Freeze();
            return g;
        }

        public static TextBlock Label(string text, double size, Brush fg, FontWeight weight)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = TextFont,
                FontSize = Math.Round(size * TextScale * 2) / 2, // Settings > Text size
                FontWeight = weight,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        public static TextBlock Label(string text, double size, Brush fg)
        {
            return Label(text, size, fg, FontWeights.Normal);
        }

        /// <summary>An icon from the Windows icon font (Segoe Fluent Icons / MDL2 Assets).</summary>
        public static TextBlock Glyph(string glyph, double size, Brush fg)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = size,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
        }

        /// <summary>Fades/animates a property, or sets it instantly when motion is reduced.</summary>
        public static void Animate(UIElement target, DependencyProperty prop, double to, int ms)
        {
            if (ReduceMotion || ms <= 0)
            {
                target.BeginAnimation(prop, null);
                target.SetValue(prop, to);
                return;
            }
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            target.BeginAnimation(prop, a, HandoffBehavior.SnapshotAndReplace);
        }

        public static void Animate(Animatable target, DependencyProperty prop, double to, int ms)
        {
            if (ReduceMotion || ms <= 0)
            {
                target.BeginAnimation(prop, null);
                target.SetValue(prop, to);
                return;
            }
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            target.BeginAnimation(prop, a, HandoffBehavior.SnapshotAndReplace);
        }

        static readonly IEasingFunction MorphEase = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });
        static IEasingFunction Freeze(QuinticEase e) { e.Freeze(); return e; }

        /// <summary>
        /// Shape changes of the notch surface (width, height, corner radius): a soft ease-out so the
        /// surface grows quickly and settles gently. Instant when motion is reduced.
        /// </summary>
        public static void Morph(UIElement target, DependencyProperty prop, double to, int ms)
        {
            if (ReduceMotion || ms <= 0)
            {
                target.BeginAnimation(prop, null);
                target.SetValue(prop, to);
                return;
            }
            object current = target.GetValue(prop);
            if (current is double && Math.Abs((double)current - to) < 0.5 && !target.HasAnimatedProperties) { target.SetValue(prop, to); return; }
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = MorphEase };
            target.BeginAnimation(prop, a, HandoffBehavior.SnapshotAndReplace);
        }

        // ---------------------------------------------------------------- app logos

        /// <summary>
        /// An image from the project's assets folder (built into the exe by build.ps1), decoded at
        /// the given pixel width to keep memory small. Null if it's missing.
        /// </summary>
        public static ImageSource Asset(string name, int decodeWidth)
        {
            try
            {
                System.IO.Stream s = typeof(Ui).Assembly.GetManifestResourceStream("Notch.Assets." + name);
                if (s == null) return null;
                System.Windows.Media.Imaging.BitmapImage b = new System.Windows.Media.Imaging.BitmapImage();
                b.BeginInit();
                b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = decodeWidth;
                b.StreamSource = s;
                b.EndInit();
                b.Freeze();
                s.Dispose();
                return b;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// The album art's most vivid colour, brightened so it reads on black; null if there's no
        /// picture or it's all greys.
        /// </summary>
        public static Color? ArtColor(ImageSource art)
        {
            System.Windows.Media.Imaging.BitmapSource src = art as System.Windows.Media.Imaging.BitmapSource;
            if (src == null || src.PixelWidth == 0) return null;
            try
            {
                // Shrink to about 24 px across and read the pixels.
                double k = 24.0 / Math.Max(src.PixelWidth, src.PixelHeight);
                System.Windows.Media.Imaging.BitmapSource small = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                    new System.Windows.Media.Imaging.TransformedBitmap(src, new ScaleTransform(k, k)), PixelFormats.Bgra32, null, 0);
                int w = small.PixelWidth, h = small.PixelHeight, stride = w * 4;
                byte[] px = new byte[stride * h];
                small.CopyPixels(px, stride, 0);
                // Average, weighted towards saturated, bright pixels.
                double r = 0, g = 0, b = 0, total = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double pb = px[i] / 255.0, pg = px[i + 1] / 255.0, pr = px[i + 2] / 255.0;
                    double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                    double sat = max <= 0 ? 0 : (max - min) / max;
                    double weight = sat * sat * max + 0.0001;
                    r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
                }
                r /= total; g /= total; b /= total;
                double top = Math.Max(r, Math.Max(g, b)), bottom = Math.Min(r, Math.Min(g, b));
                if (top <= 0.02 || (top - bottom) / top < 0.15) return null; // greys
                double lift = 0.95 / top; // as bright as it can go without changing the hue
                return Color.FromRgb((byte)Math.Min(255, r * lift * 255), (byte)Math.Min(255, g * lift * 255), (byte)Math.Min(255, b * lift * 255));
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// The music bars' brush from the album art: a vertical gradient, a lighter shade of the
        /// cover's colour at the top deepening towards the bottom, so the bars look shaded rather
        /// than flat. White when the art gives no colour.
        /// </summary>
        public static Brush ArtBarBrush(ImageSource art)
        {
            Color? c = ArtColor(art);
            if (!c.HasValue) return Text;
            Color light = Mix(c.Value, Colors.White, 0.4), deep = Mix(c.Value, Colors.Black, 0.38);
            LinearGradientBrush b = new LinearGradientBrush(light, deep, 90);
            b.Freeze();
            return b;
        }

        /// <summary>a moved towards b by t (0-1).</summary>
        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        /// <summary>A filled vector logo (white), sized to fit a square of the given size.</summary>
        public static FrameworkElement Logo(string pathData, double size, Brush fill, string fallbackText)
        {
            Geometry g;
            try { g = Geometry.Parse(pathData); g.Freeze(); }
            catch (Exception) { return Label(fallbackText, 12, fill, FontWeights.SemiBold); }
            Path p = new Path { Data = g, Fill = fill, Stretch = Stretch.Uniform };
            return new Viewbox { Width = size, Height = size, Child = p, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        /// <summary>OpenAI's mark (the ChatGPT app icon), 24x24.</summary>
        public const string ChatGPTLogo = "F1 M22.2819,9.8211a5.9847,5.9847 0 0 0 -.5157,-4.9108 6.0462,6.0462 0 0 0 -6.5098,-2.9A6.0651,6.0651 0 0 0 4.9807,4.1818a5.9847,5.9847 0 0 0 -3.9977,2.9 6.0462,6.0462 0 0 0 .7427,7.0966 5.98,5.98 0 0 0 .511,4.9107 6.051,6.051 0 0 0 6.5146,2.9001A5.9847,5.9847 0 0 0 13.2599,24a6.0557,6.0557 0 0 0 5.7718,-4.2058 5.9894,5.9894 0 0 0 3.9977,-2.9001 6.0557,6.0557 0 0 0 -.7475,-7.0729z" +
            "m-9.022,12.6081a4.4755,4.4755 0 0 1 -2.8764,-1.0408l.1419,-.0804 4.7783,-2.7582a.7948,.7948 0 0 0 .3927,-.6813v-6.7369l2.02,1.1686a.071,.071 0 0 1 .038,.052v5.5826a4.504,4.504 0 0 1 -4.4945,4.4944z" +
            "m-9.6607,-4.1254a4.4708,4.4708 0 0 1 -.5346,-3.0137l.142,.0852 4.783,2.7582a.7712,.7712 0 0 0 .7806,0l5.8428,-3.3685v2.3324a.0804,.0804 0 0 1 -.0332,.0615L9.74,19.9502a4.4992,4.4992 0 0 1 -6.1408,-1.6464z" +
            "M2.3408,7.8956a4.485,4.485 0 0 1 2.3655,-1.9728V11.6a.7664,.7664 0 0 0 .3879,.6765l5.8144,3.3543 -2.0201,1.1685a.0757,.0757 0 0 1 -.071,0l-4.8303,-2.7865A4.504,4.504 0 0 1 2.3408,7.872z" +
            "m16.5963,3.8558L13.1038,8.364 15.1192,7.2a.0757,.0757 0 0 1 .071,0l4.8303,2.7913a4.4944,4.4944 0 0 1 -.6765,8.1042v-5.6772a.79,.79 0 0 0 -.407,-.667z" +
            "m2.0107,-3.0231l-.142,-.0852 -4.7735,-2.7818a.7759,.7759 0 0 0 -.7854,0L9.409,9.2297V6.8974a.0662,.0662 0 0 1 .0284,-.0615l4.8303,-2.7866a4.4992,4.4992 0 0 1 6.6802,4.66z" +
            "M8.3065,12.863l-2.02,-1.1638a.0804,.0804 0 0 1 -.038,-.0567V6.0742a4.4992,4.4992 0 0 1 7.3757,-3.4537l-.142,.0805L8.704,5.459a.7948,.7948 0 0 0 -.3927,.6813z" +
            "m1.0976,-2.3654l2.602,-1.4998 2.6069,1.4998v2.9994l-2.5974,1.4997 -2.6067,-1.4997z";

        /// <summary>
        /// Claude's spark: tapered rays of slightly different lengths around a centre, drawn here
        /// as a 24x24 geometry so it stays crisp at icon sizes.
        /// </summary>
        public static Geometry ClaudeSpark()
        {
            // Angle (degrees, 0 = up, clockwise) and length of each ray, like the irregular Claude mark.
            double[] angles = { 0, 31, 62, 92, 121, 150, 182, 212, 240, 268, 299, 330 };
            double[] lengths = { 11.2, 9.6, 11.0, 9.2, 10.8, 9.8, 11.4, 9.4, 10.6, 9.9, 11.0, 9.5 };
            StreamGeometry g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext c = g.Open())
            {
                for (int i = 0; i < angles.Length; i++)
                {
                    double a = angles[i] * Math.PI / 180, len = lengths[i];
                    Vector dir = new Vector(Math.Sin(a), -Math.Cos(a)), side = new Vector(-dir.Y, dir.X);
                    Point centre = new Point(12, 12);
                    Point baseL = centre + side * 1.35 + dir * 1.2, baseR = centre - side * 1.35 + dir * 1.2;
                    Point tipL = centre + dir * len + side * 0.55, tipR = centre + dir * len - side * 0.55;
                    c.BeginFigure(baseL, true, true);
                    c.LineTo(tipL, true, true);
                    c.ArcTo(tipR, new Size(0.55, 0.55), 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(baseR, true, true);
                }
                c.BeginFigure(new Point(14.2, 12), true, true);
                c.ArcTo(new Point(9.8, 12), new Size(2.2, 2.2), 0, false, SweepDirection.Clockwise, true, true);
                c.ArcTo(new Point(14.2, 12), new Size(2.2, 2.2), 0, false, SweepDirection.Clockwise, true, true);
            }
            g.Freeze();
            return g;
        }

        /// <summary>
        /// A 24x24 icon drawn as vectors: <paramref name="fillData"/> is filled (with slightly
        /// rounded corners), <paramref name="strokeData"/> is drawn as 2px lines. Either may be null.
        /// </summary>
        public static FrameworkElement VectorIcon(string fillData, string strokeData, double size, Brush brush)
        {
            Canvas c = new Canvas { Width = 24, Height = 24 };
            if (fillData != null)
                c.Children.Add(new Path { Data = Geometry.Parse(fillData), Fill = brush, Stroke = brush, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round });
            if (strokeData != null)
                c.Children.Add(new Path { Data = Geometry.Parse(strokeData), Stroke = brush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            return new Viewbox { Width = size, Height = size, Child = c, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        // ---------------------------------------------------------------- filled tab icons (24x24)
        // Solid, rounded shapes (holes are cut out, so they show whatever is behind them).

        public static readonly Geometry TabControls = Cut(
            "M6,4 H18 A4,4 0 0 1 18,12 H6 A4,4 0 0 1 6,4 Z M6,13 H18 A4,4 0 0 1 18,21 H6 A4,4 0 0 1 6,13 Z",
            "M17.6,5.6 A2.4,2.4 0 1 0 17.6,10.4 A2.4,2.4 0 1 0 17.6,5.6 Z M6.4,14.6 A2.4,2.4 0 1 0 6.4,19.4 A2.4,2.4 0 1 0 6.4,14.6 Z");
        public static readonly Geometry TabMusic = Cut(
            "M3.6,18 A3.3,3.3 0 1 0 10.2,18 A3.3,3.3 0 1 0 3.6,18 Z M13.8,15.6 A3.3,3.3 0 1 0 20.4,15.6 A3.3,3.3 0 1 0 13.8,15.6 Z " +
            "M8.2,18 V6.4 A1.2,1.2 0 0 1 9.1,5.2 L19,2.9 A1.2,1.2 0 0 1 20.4,4.1 V15.6 H18.2 V7.4 L10.4,9.2 V18 Z", null);
        public static readonly Geometry TabCalendar = Cut(
            "M5.5,4.5 H18.5 A3,3 0 0 1 21.5,7.5 V18 A3,3 0 0 1 18.5,21 H5.5 A3,3 0 0 1 2.5,18 V7.5 A3,3 0 0 1 5.5,4.5 Z " +
            "M7,2 H8.8 A0.6,0.6 0 0 1 9.4,2.6 V6 H6.4 V2.6 A0.6,0.6 0 0 1 7,2 Z M15.2,2 H17 A0.6,0.6 0 0 1 17.6,2.6 V6 H14.6 V2.6 A0.6,0.6 0 0 1 15.2,2 Z",
            "M2.5,8.6 H21.5 V9.6 H2.5 Z " +
            "M5.6,12 h2.6 v2.4 h-2.6 Z M10.7,12 h2.6 v2.4 h-2.6 Z M15.8,12 h2.6 v2.4 h-2.6 Z M5.6,16.2 h2.6 v2.4 h-2.6 Z M10.7,16.2 h2.6 v2.4 h-2.6 Z");
        public static readonly Geometry TabApps = Cut(
            "M6,3 H8.5 A3,3 0 0 1 11.5,6 V8.5 A3,3 0 0 1 8.5,11.5 H6 A3,3 0 0 1 3,8.5 V6 A3,3 0 0 1 6,3 Z " +
            "M15.5,3 H18 A3,3 0 0 1 21,6 V8.5 A3,3 0 0 1 18,11.5 H15.5 A3,3 0 0 1 12.5,8.5 V6 A3,3 0 0 1 15.5,3 Z " +
            "M6,12.5 H8.5 A3,3 0 0 1 11.5,15.5 V18 A3,3 0 0 1 8.5,21 H6 A3,3 0 0 1 3,18 V15.5 A3,3 0 0 1 6,12.5 Z " +
            "M15.5,12.5 H18 A3,3 0 0 1 21,15.5 V18 A3,3 0 0 1 18,21 H15.5 A3,3 0 0 1 12.5,18 V15.5 A3,3 0 0 1 15.5,12.5 Z", null);
        public static readonly Geometry TabFiles = Cut(
            "M2.5,7 A2.5,2.5 0 0 1 5,4.5 H9.4 A1.6,1.6 0 0 1 10.5,5 L12.2,6.8 H19 A2.5,2.5 0 0 1 21.5,9.3 V17.5 A2.5,2.5 0 0 1 19,20 H5 A2.5,2.5 0 0 1 2.5,17.5 Z",
            "M2.5,9.2 H21.5 V10.2 H2.5 Z");
        public static readonly Geometry TabClock = Cut(
            "M2.5,12 A9.5,9.5 0 1 0 21.5,12 A9.5,9.5 0 1 0 2.5,12 Z",
            "M11.1,6.6 A0.9,0.9 0 0 1 12.9,6.6 V11.5 L15.9,13.2 A0.9,0.9 0 0 1 15,14.8 L11.6,12.85 A0.9,0.9 0 0 1 11.1,12 Z");
        public static readonly Geometry TabHome = Cut(
            "M12,2.6 A1.6,1.6 0 0 1 13,3 L20.8,9.6 A1.8,1.8 0 0 1 21.4,11 V18.8 A2.7,2.7 0 0 1 18.7,21.5 H5.3 A2.7,2.7 0 0 1 2.6,18.8 V11 A1.8,1.8 0 0 1 3.2,9.6 L11,3 A1.6,1.6 0 0 1 12,2.6 Z",
            "M9.7,21.6 V16.2 A2.3,2.3 0 0 1 14.3,16.2 V21.6 Z");
        public static readonly Geometry TabStats = Cut(
            "M3.5,13.5 A1.8,1.8 0 0 1 5.3,11.7 H6.7 A1.8,1.8 0 0 1 8.5,13.5 V19.2 A1.8,1.8 0 0 1 6.7,21 H5.3 A1.8,1.8 0 0 1 3.5,19.2 Z " +
            "M9.5,4.8 A1.8,1.8 0 0 1 11.3,3 H12.7 A1.8,1.8 0 0 1 14.5,4.8 V19.2 A1.8,1.8 0 0 1 12.7,21 H11.3 A1.8,1.8 0 0 1 9.5,19.2 Z " +
            "M15.5,9.3 A1.8,1.8 0 0 1 17.3,7.5 H18.7 A1.8,1.8 0 0 1 20.5,9.3 V19.2 A1.8,1.8 0 0 1 18.7,21 H17.3 A1.8,1.8 0 0 1 15.5,19.2 Z", null);

        // Clock tab's own views (sub-tab bar)
        public static readonly Geometry ClockTimerIcon = Cut(
            "M6,2.5 H18 A1,1 0 0 1 18,4.5 H17 V7 A5,5 0 0 1 13.6,12 A5,5 0 0 1 17,17 V19.5 H18 A1,1 0 0 1 18,21.5 H6 A1,1 0 0 1 6,19.5 H7 V17 A5,5 0 0 1 10.4,12 A5,5 0 0 1 7,7 V4.5 H6 A1,1 0 0 1 6,2.5 Z",
            "M9,4.5 H15 V7 A3,3 0 0 1 12,10 A3,3 0 0 1 9,7 Z M12,14 C10.6,14 9,15.6 9,17 V19.5 H15 V17 C15,15.6 13.4,14 12,14 Z");
        public static readonly Geometry ClockAlarmIcon = Cut(
            "M4,13 A8,8 0 1 0 20,13 A8,8 0 1 0 4,13 Z M2.4,7.4 A4.2,4.2 0 0 1 7.4,2.4 Z M16.6,2.4 A4.2,4.2 0 0 1 21.6,7.4 Z " +
            "M6.2,18.6 L7.6,19.8 L5.6,22 A0.9,0.9 0 0 1 4.3,20.8 Z M17.8,18.6 L16.4,19.8 L18.4,22 A0.9,0.9 0 0 0 19.7,20.8 Z",
            "M11.1,8.6 A0.9,0.9 0 0 1 12.9,8.6 V12.5 L15.4,14 A0.9,0.9 0 0 1 14.5,15.6 L11.6,13.8 A0.9,0.9 0 0 1 11.1,13 Z");
        public static readonly Geometry ClockStopwatchIcon = Cut(
            "M4,13.5 A8,8 0 1 1 20,13.5 A8,8 0 1 1 4,13.5 Z M9.8,1.6 H14.2 A0.9,0.9 0 0 1 14.2,3.4 H9.8 A0.9,0.9 0 0 1 9.8,1.6 Z M11,3 H13 V6 H11 Z " +
            "M17.6,5.4 L18.8,4.2 A0.85,0.85 0 0 1 20,5.4 L18.8,6.6 Z",
            "M11.1,9.2 A0.9,0.9 0 0 1 12.9,9.2 V13.5 A0.9,0.9 0 0 1 11.1,13.5 Z");
        public static readonly Geometry TabSettings = Gear();
        public static readonly Geometry TabNotes = Cut(
            "M6,2.5 H14.5 L20.5,8.5 V18.5 A3,3 0 0 1 17.5,21.5 H6 A3,3 0 0 1 3,18.5 V5.5 A3,3 0 0 1 6,2.5 Z",
            "M14,3.4 V7.4 A1.6,1.6 0 0 0 15.6,9 H19.6 V9.9 H15.6 A2.5,2.5 0 0 1 13.1,7.4 V3.4 Z " +
            "M6.8,12 H16.6 V13.6 H6.8 Z M6.8,15.6 H16.6 V17.2 H6.8 Z M6.8,8.4 H11 V10 H6.8 Z");

        /// <summary>A shape with holes: <paramref name="holes"/> is cut out of <paramref name="shape"/>.</summary>
        static Geometry Cut(string shape, string holes)
        {
            Geometry g = Geometry.Parse("F1 " + shape);
            if (holes != null) g = new CombinedGeometry(GeometryCombineMode.Exclude, g, Geometry.Parse("F1 " + holes));
            Geometry flat = g.GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
            flat.Freeze();
            return flat;
        }

        /// <summary>A solid gear with eight rounded teeth and a round hole.</summary>
        static Geometry Gear()
        {
            StreamGeometry g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext c = g.Open())
            {
                const int teeth = 8;
                double rOut = 10.3, rIn = 8.0;
                Point centre = new Point(12, 12);
                bool first = true;
                for (int i = 0; i < teeth; i++)
                {
                    double a0 = (i - 0.22) * 2 * Math.PI / teeth, a1 = (i + 0.22) * 2 * Math.PI / teeth;
                    double b0 = (i + 0.36) * 2 * Math.PI / teeth, b1 = (i + 0.64) * 2 * Math.PI / teeth;
                    Point p0 = centre + new Vector(Math.Cos(a0 - 0.06), Math.Sin(a0 - 0.06)) * rIn;
                    Point p1 = centre + new Vector(Math.Cos(a0), Math.Sin(a0)) * rOut;
                    Point p2 = centre + new Vector(Math.Cos(a1), Math.Sin(a1)) * rOut;
                    Point p3 = centre + new Vector(Math.Cos(a1 + 0.06), Math.Sin(a1 + 0.06)) * rIn;
                    Point p4 = centre + new Vector(Math.Cos(b1), Math.Sin(b1)) * rIn;
                    if (first) { c.BeginFigure(p0, true, true); first = false; } else c.LineTo(p0, true, true);
                    c.LineTo(p1, true, true);
                    c.ArcTo(p2, new Size(rOut, rOut), 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(p3, true, true);
                    c.ArcTo(p4, new Size(rIn, rIn), 0, false, SweepDirection.Clockwise, true, true);
                }
            }
            Geometry ring = new CombinedGeometry(GeometryCombineMode.Exclude, g, new EllipseGeometry(new Point(12, 12), 3.4, 3.4));
            Geometry flat = ring.GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
            flat.Freeze();
            return flat;
        }

        /// <summary>
        /// A picture icon (a shape on a transparent background, e.g. assets\wifi.png) drawn in any
        /// colour: the picture's shape masks a rectangle filled with <paramref name="fill"/>.
        /// </summary>
        public static FrameworkElement MaskedIcon(string asset, double size, Brush fill)
        {
            ImageSource mask = Asset(asset, 72); // shown at 18 px: 72 stays sharp up to 400% scaling
            if (mask == null) return null;
            Rectangle r = new Rectangle { Width = size, Height = size, Fill = fill, OpacityMask = new ImageBrush(mask) { Stretch = Stretch.Uniform }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(r, BitmapScalingMode.HighQuality);
            return r;
        }

        /// <summary>A filled icon from a 24x24 geometry, drawn with the given (changeable) brush.</summary>
        public static FrameworkElement FilledIcon(Geometry g, double size, Brush brush)
        {
            Canvas c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(new Path { Data = g, Fill = brush });
            return new Viewbox { Width = size, Height = size, Child = c, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        // Filled media icons (24x24)
        public const string IPlay = "M7.5,4.8 L19,12 L7.5,19.2 Z";
        public const string IPause = "M6.5,4.5 H10 V19.5 H6.5 Z M14,4.5 H17.5 V19.5 H14 Z";
        public const string IPrevious = "M5,5 H7.4 V19 H5 Z M19,5 L9.2,12 L19,19 Z";
        public const string INext = "M16.6,5 H19 V19 H16.6 Z M5,5 L14.8,12 L5,19 Z";
        public const string IRewind = "M11.6,6 L2.5,12 L11.6,18 Z M21.5,6 L12.4,12 L21.5,18 Z";
        public const string IForward = "M2.5,6 L11.6,12 L2.5,18 Z M12.4,6 L21.5,12 L12.4,18 Z";
        public const string IShuffleLines = "M3,7 H6.5 C10.5,7 12.5,17 16.5,17 H20 M3,17 H6.5 C8.4,17 9.7,15.4 10.7,13.4 M13.3,10.6 C14.3,8.6 15.4,7 17,7 H20 M17.5,4.5 L20,7 L17.5,9.5 M17.5,14.5 L20,17 L17.5,19.5";

        public static FrameworkElement Logo(Geometry g, double size, Brush fill)
        {
            Path p = new Path { Data = g, Fill = fill, Stretch = Stretch.Uniform };
            return new Viewbox { Width = size, Height = size, Child = p, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        // ---------------------------------------------------------------- vector icons

        /// <summary>16x16 outline icons drawn as vectors (crisp at any size).</summary>
        public static FrameworkElement Icon(string pathData, double size, Brush stroke)
        {
            Path p = new Path
            {
                Data = Geometry.Parse(pathData),
                Stroke = stroke,
                StrokeThickness = 1.3,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.None
            };
            return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 16, Height = 16, Children = { p } }, VerticalAlignment = VerticalAlignment.Center };
        }

        public const string CpuIcon = "M5,3 H11 A2,2 0 0 1 13,5 V11 A2,2 0 0 1 11,13 H5 A2,2 0 0 1 3,11 V5 A2,2 0 0 1 5,3 Z M6.5,6.5 H9.5 V9.5 H6.5 Z M6,0.8 V3 M10,0.8 V3 M6,13 V15.2 M10,13 V15.2 M0.8,6 H3 M0.8,10 H3 M13,6 H15.2 M13,10 H15.2";
        public const string RamIcon = "M1,4.5 H15 V11 H1 Z M3,11 V13.2 M6,11 V13.2 M10,11 V13.2 M13,11 V13.2 M3.5,6.8 H5.5 V8.8 H3.5 Z M7,6.8 H9 V8.8 H7 Z M10.5,6.8 H12.5 V8.8 H10.5 Z";

        // Glyphs from the Windows icon font
        public const string GWifi = "", GBluetooth = "", GAirplane = "", GNightLight = "",
            GBrightness = "", GVolume = "", GMute = "", GPlay = "", GPause = "",
            GPrevious = "", GNext = "", GShuffle = "", GQueue = "", GCalendar = "",
            GSettings = "", GMusic = "", GControls = "", GEdit = "", GDelete = "",
            GAdd = "", GLeft = "", GRight = "", GBell = "", GCheck = "", GClose = "";
    }

    /// <summary>
    /// A clickable surface (used for every button): rounded background that lightens on hover,
    /// keyboard-activatable with Enter/Space.
    /// </summary>
    public class Pressable : Border
    {
        public event EventHandler Click;
        Brush normal = Ui.Control, hover = Ui.ControlHover;
        bool down, flat;

        public Pressable()
        {
            Background = normal;
            Cursor = Cursors.Hand;
            Focusable = true;
            FocusVisualStyle = null;
            MouseEnter += delegate { if (IsEnabled) { Background = hover; UpdateFlat(); } };
            MouseLeave += delegate { Background = normal; down = false; UpdateFlat(); };
            MouseLeftButtonDown += (s, e) => { down = true; if (!flat && !Plain) Background = Ui.ControlPressed; UpdateFlat(); e.Handled = true; };
            MouseLeftButtonUp += (s, e) =>
            {
                if (!down) return;
                down = false;
                Background = IsMouseOver ? hover : normal;
                UpdateFlat();
                e.Handled = true;
                RaiseClick();
            };
            KeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { RaiseClick(); e.Handled = true; } };
            IsEnabledChanged += delegate { if (flat) UpdateFlat(); else Opacity = IsEnabled ? 1 : 0.4; };
        }

        /// <summary>
        /// Never shows a background (not even when pressed) and doesn't dim: the owner handles any
        /// hover or selected look itself (e.g. the panel's tab icons and their sliding circle).
        /// </summary>
        public bool Plain;

        /// <summary>
        /// Borderless: no background or circle at all, just the icon. Hover and press dim it
        /// slightly instead. (The surface stays transparent so the whole area is clickable.)
        /// </summary>
        public bool Flat
        {
            get { return flat; }
            set
            {
                flat = value;
                if (flat) SetColors(Brushes.Transparent, Brushes.Transparent);
                UpdateFlat();
            }
        }

        void UpdateFlat()
        {
            if (!flat) return;
            Opacity = !IsEnabled ? 0.35 : down ? 0.55 : IsMouseOver ? 0.78 : 1;
        }

        /// <summary>Changes the resting/hover colours (e.g. a tile that is On).</summary>
        public void SetColors(Brush normalBrush, Brush hoverBrush)
        {
            normal = normalBrush;
            hover = hoverBrush;
            Background = IsMouseOver ? hover : normal;
        }

        void RaiseClick()
        {
            if (IsEnabled && Click != null) Click(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Minimal slider (track, fill, round thumb), 0-100. Raises ValueChanged while dragging
    /// (UserChanging = true) and once more when released.
    /// </summary>
    public class SlimSlider : Grid
    {
        public event EventHandler ValueChanged;
        public bool UserChanging;
        double value;
        readonly Border fill, thumb;
        readonly Border track;

        public SlimSlider()
        {
            Height = 22;
            Background = Brushes.Transparent; // whole strip is draggable
            Cursor = Cursors.Hand;
            track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.Control, VerticalAlignment = VerticalAlignment.Center };
            fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.Text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            thumb = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Ui.Text, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            Children.Add(track);
            Children.Add(fill);
            Children.Add(thumb);
            SizeChanged += delegate { Layout(); };
            MouseLeftButtonDown += (s, e) => { CaptureMouse(); UserChanging = true; SetFromMouse(e); e.Handled = true; };
            MouseMove += (s, e) => { if (IsMouseCaptured) SetFromMouse(e); };
            MouseLeftButtonUp += (s, e) =>
            {
                if (!IsMouseCaptured) return;
                ReleaseMouseCapture();
                UserChanging = false;
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            };
            MouseWheel += (s, e) => { SetPercent(value + (e.Delta > 0 ? 5 : -5), true); e.Handled = true; };
            IsEnabledChanged += delegate { Opacity = IsEnabled ? 1 : 0.4; };
        }

        public double Value { get { return value; } }

        /// <summary>iOS-style: a thin rounded bar with no thumb (still draggable).</summary>
        public void UseMinimalStyle() { UseMinimalStyle(5, Ui.Frozen(Ui.Ink(70)), Ui.Frozen(Ui.Ink(225))); }

        public void UseMinimalStyle(double barHeight, Brush trackBrush, Brush fillBrush)
        {
            Height = Math.Max(16, barHeight + 10);
            track.Height = fill.Height = barHeight;
            track.CornerRadius = fill.CornerRadius = new CornerRadius(barHeight / 2);
            track.Background = trackBrush;
            fill.Background = fillBrush;
            thumb.Visibility = Visibility.Collapsed;
            minimal = true;
            Layout();
        }
        bool minimal;

        /// <summary>Set from code (no event) or from the user (event).</summary>
        public void SetPercent(double v, bool fromUser)
        {
            value = Math.Max(0, Math.Min(100, v));
            Layout();
            if (fromUser && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        void SetFromMouse(MouseEventArgs e)
        {
            double w = Math.Max(1, ActualWidth - 14);
            SetPercent((e.GetPosition(this).X - 7) / w * 100, true);
        }

        void Layout()
        {
            if (minimal)
            {
                fill.Width = Math.Max(fill.Height, ActualWidth * value / 100);
                return;
            }
            double w = Math.Max(0, ActualWidth - 14);
            double x = w * value / 100;
            fill.Width = Math.Max(6, x + 7);
            thumb.Margin = new Thickness(x, 0, 0, 0);
        }
    }

    /// <summary>
    /// A small row of rounded bars that move with the sound actually playing (the output level from
    /// Windows' Core Audio meter), like the waveform on iOS's Dynamic Island. Each bar follows the
    /// level with its own gentle sway so they flow rather than jump together.
    ///
    /// One shared timer (25 frames a second) drives every visualiser, and it only runs while at
    /// least one is Live, on screen, and music is playing, so it costs nothing otherwise.
    /// </summary>
    public class AudioBars : Canvas
    {
        static readonly List<AudioBars> all = new List<AudioBars>();
        static readonly DispatcherTimer clock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        static readonly Stopwatch time = Stopwatch.StartNew();
        static double level;

        readonly Border[] bars;
        readonly double[] heights, phase, speed;
        readonly double barHeight;
        bool live;

        public AudioBars(int count, double width, double height)
        {
            Width = width;
            Height = height;
            barHeight = height;
            double gap = width / count * 0.45, w = (width - gap * (count - 1)) / count;
            bars = new Border[count];
            heights = new double[count];
            phase = new double[count];
            speed = new double[count];
            Random r = new Random(count * 7 + (int)width);
            for (int i = 0; i < count; i++)
            {
                bars[i] = new Border { Width = w, CornerRadius = new CornerRadius(w / 2), Background = Ui.Text };
                SetLeft(bars[i], i * (w + gap));
                Children.Add(bars[i]);
                phase[i] = r.NextDouble() * Math.PI * 2;
                speed[i] = 5 + r.NextDouble() * 5;
                heights[i] = 0;
            }
            Background = Brushes.Transparent; // the whole area is clickable
            Render();
            all.Add(this);
            IsVisibleChanged += delegate { Evaluate(); };
        }

        /// <summary>Recolours the bars (e.g. tinted from the album art).</summary>
        public void SetColour(Brush brush)
        {
            foreach (Border b in bars) b.Background = brush;
        }

        /// <summary>Whether this visualiser should animate (its owner sets it, e.g. off while the notch is hidden).</summary>
        public bool Live
        {
            get { return live; }
            set { if (live == value) return; live = value; Evaluate(); }
        }

        /// <summary>Starts or stops the shared timer as needed (also call when playback starts or stops).</summary>
        public static void Evaluate()
        {
            bool any = false;
            foreach (AudioBars b in all) if (b.live && b.IsVisible) { any = true; break; }
            bool run = any && Services.Media.Playing && !Ui.ReduceMotion;
            if (run && !clock.IsEnabled) { clock.Tick -= Tick; clock.Tick += Tick; clock.Start(); }
            else if (!run && clock.IsEnabled) clock.Stop();
            if (!run) { level = 0; foreach (AudioBars b in all) b.Settle(); }
        }

        static void Tick(object sender, EventArgs e)
        {
            // Perceived loudness: the meter is linear amplitude, so lift quiet passages a little.
            double peak = Math.Sqrt(Services.Audio.Peak());
            level = peak > level ? peak : level * 0.82 + peak * 0.18;
            double t = time.Elapsed.TotalSeconds;
            foreach (AudioBars b in all) if (b.live && b.IsVisible) b.Step(t);
        }

        void Step(double t)
        {
            for (int i = 0; i < bars.Length; i++)
            {
                // Each bar sways around the level at its own pace; louder music, taller bars.
                double sway = 0.55 + 0.45 * Math.Sin(t * speed[i] + phase[i]);
                double target = level * (0.35 + 0.65 * sway);
                heights[i] += (target - heights[i]) * (target > heights[i] ? 0.55 : 0.25);
            }
            Render();
        }

        /// <summary>Paused or hidden: rest as small dots.</summary>
        void Settle()
        {
            for (int i = 0; i < heights.Length; i++) heights[i] = 0;
            Render();
        }

        void Render()
        {
            for (int i = 0; i < bars.Length; i++)
            {
                double min = bars[i].Width; // a round dot at rest
                double h = min + (barHeight - min) * Math.Max(0, Math.Min(1, heights[i]));
                bars[i].Height = h;
                SetTop(bars[i], (barHeight - h) / 2);
            }
        }
    }

    /// <summary>A small battery drawing whose fill shows the charge level.</summary>
    public class BatteryIcon : Canvas
    {
        readonly Border level;
        readonly TextBlock bolt;

        public BatteryIcon()
        {
            Width = 24;
            Height = 12;
            Children.Add(new Border { Width = 21, Height = 12, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1.2), BorderBrush = Ui.TextSecondary });
            Border nub = new Border { Width = 2, Height = 5, CornerRadius = new CornerRadius(0, 1, 1, 0), Background = Ui.TextSecondary };
            SetLeft(nub, 21.5); SetTop(nub, 3.5);
            Children.Add(nub);
            level = new Border { Height = 7, CornerRadius = new CornerRadius(1.5), Background = Ui.Text };
            SetLeft(level, 2.5); SetTop(level, 2.5);
            Children.Add(level);
            bolt = new TextBlock { Text = "⚡", FontFamily = Ui.SymbolFont, FontSize = 9, Foreground = Ui.OnText, Visibility = Visibility.Collapsed };
            SetLeft(bolt, 7); SetTop(bolt, -0.5);
            Children.Add(bolt);
            VerticalAlignment = VerticalAlignment.Center;
        }

        /// <param name="percent">0-100, or negative if unknown.</param>
        public void Set(int percent, bool charging)
        {
            double p = Math.Max(0, Math.Min(100, percent));
            level.Width = Math.Max(1.5, 16 * p / 100);
            level.Background = percent >= 0 && percent <= 15 && !charging ? Ui.Warning : Ui.Text;
            bolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
            Opacity = percent < 0 ? 0.4 : 1;
        }
    }
}
