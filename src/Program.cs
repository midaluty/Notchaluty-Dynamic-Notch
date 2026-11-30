using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Notch.Core;
using Notch.Services;
using Notch.UI;

// Run with current .NET Framework 4.8 behaviour (e.g. WPF per-monitor DPI scaling).
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Notch
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (Mutex m = new Mutex(true, @"Local\NotchIsland.SingleInstance", out first))
            {
                if (!first) return; // already running

                Settings.EnsureFile();
                Directory.CreateDirectory(Settings.DataFolder);
                NotesVault.TryEnsure(); // %USERPROFILE%\Documents\NotchalutyNotes (or the chosen folder)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288 /*TLS 1.3*/;

                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    // Keep the notch running if one feature hits an unexpected error; note it in error.log.
                    e.Handled = true;
                    Log(e.Exception);
                };

                // Software rendering is the default: for this small see-through window it used less CPU and far less
                // memory than WPF's GPU path (which reserved ~350 MB on this PC). Rendering=GPU switches back.
                // The Glass style draws the notch window on the GPU instead (see NotchWindow.ApplyRenderMode),
                // so the process isn't locked to software then.
                if (!Settings.Get("Notch", "Rendering", "Software").Equals("GPU", StringComparison.OrdinalIgnoreCase) &&
                    !Settings.Get("Notch", "Style", "Black").Equals("Glass", StringComparison.OrdinalIgnoreCase))
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

                string font = Settings.Get("Notch", "Font", "");
                if (font.Length > 0) Ui.TextFont = new System.Windows.Media.FontFamily(font + ", Segoe UI");
                NotchWindow window = new NotchWindow();
                Weather.Start(app.Dispatcher);
                Services.Startup.Run(window, app.Dispatcher);
                window.Show();

                // Shortly after start-up, hand unused start-up memory back to Windows.
                DispatcherTimer trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                trim.Tick += delegate { trim.Stop(); TrimMemory(); };
                trim.Start();

                app.Run();
            }
        }

        /// <summary>
        /// Frees unused .NET memory and hands the app's idle pages back to Windows (after start-up,
        /// and a few seconds after the panel closes). Pages it needs again are reloaded on demand.
        /// </summary>
        public static void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }

        /// <summary>Appends an error to %LOCALAPPDATA%\NotchIsland\error.log.</summary>
        public static void Log(Exception e)
        {
            try { File.AppendAllText(Path.Combine(Settings.DataFolder, "error.log"), DateTime.Now.ToString("s") + "  " + e + "\r\n\r\n"); }
            catch (Exception) { }
        }
    }
}
