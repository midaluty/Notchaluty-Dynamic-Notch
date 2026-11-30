using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Notch.Core
{
    /// <summary>
    /// notch.ini next to the exe (plain INI, edit with any text editor; the in-app Settings
    /// view writes the most common values). Created with comments on first run.
    /// </summary>
    public static class Settings
    {
        /// <summary>Folder for app data (calendar items, weather cache): %LOCALAPPDATA%\NotchIsland.</summary>
        public static readonly string DataFolder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchIsland");

        /// <summary>
        /// notch.ini next to the exe (portable), or %LOCALAPPDATA%\NotchIsland\notch.ini when the exe's
        /// folder can't be written to (e.g. C:\Program Files), so settings are still saved.
        /// Declared after DataFolder, which it depends on.
        /// </summary>
        public static readonly string Path = ResolvePath();

        static string ResolvePath()
        {
            string beside = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notch.ini");
            return CanWrite(beside) ? beside : System.IO.Path.Combine(DataFolder, "notch.ini");
        }

        static bool CanWrite(string file)
        {
            try
            {
                if (File.Exists(file))
                {
                    using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { }
                    return true;
                }
                string probe = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file), ".notch-write-test-" + Guid.NewGuid().ToString("N"));
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception) { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder buf, int size, string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool WritePrivateProfileString(string section, string key, string value, string file);

        public static string Get(string section, string key, string def)
        {
            StringBuilder sb = new StringBuilder(1024);
            GetPrivateProfileString(section, key, def, sb, sb.Capacity, Path);
            string v = sb.ToString();
            int comment = v.IndexOf(" ;", StringComparison.Ordinal); // allow "Key=Value ; comment"
            return (comment >= 0 ? v.Substring(0, comment) : v).Trim();
        }

        public static int GetInt(string section, string key, int def)
        {
            int v;
            return int.TryParse(Get(section, key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static double GetDouble(string section, string key, double def)
        {
            double v;
            return double.TryParse(Get(section, key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static bool GetBool(string section, string key, bool def)
        {
            string v = Get(section, key, "").ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes" || v == "on") return true;
            if (v == "0" || v == "false" || v == "no" || v == "off") return false;
            return def;
        }

        public static void Set(string section, string key, string value)
        {
            WritePrivateProfileString(section, key, value, Path);
        }

        public static void EnsureFile()
        {
            if (File.Exists(Path)) return;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                File.WriteAllText(Path, Defaults, Encoding.Unicode);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        const string Defaults =
"; Notch settings. Most of these can also be changed in the notch: click it, then the gear button.\r\n" +
"; After editing this file by hand: gear button > Reload, or restart the app.\r\n" +
"\r\n" +
"[Notch]\r\n" +
"; Which screen: Primary, or 1, 2, 3 ... (Windows' monitor order)\r\n" +
"Monitor=Primary\r\n" +
"; Gap between the top of the screen and the notch, in pixels at 100% scaling. 0 = attached to the edge\r\n" +
"OffsetY=0\r\n" +
"; Notch height in pixels at 100% scaling\r\n" +
"Height=34\r\n" +
"; Widths as a fraction of the screen width: idle (time only) and on hover\r\n" +
"IdleWidth=0.125\r\n" +
"HoverWidth=0.3\r\n" +
"; Maximum panel height in pixels at 100% scaling. The panel fits each tab's content, up to this height\r\n" +
"PanelHeight=560\r\n" +
"; Background opacity 0-100 (100 = solid black)\r\n" +
"Opacity=100\r\n" +
"; 1 = stay above other windows (like a phone's island); 0 = normal window that apps can cover\r\n" +
"AlwaysOnTop=1\r\n" +
"; 1 = show on the desktop, slide up out of view while an app is in front (hover the top edge to show it)\r\n" +
"AutoHide=1\r\n" +
"; 1 = hide while a full-screen app, game, video or presentation is in front\r\n" +
"HideInFullscreen=1\r\n" +
"; Animations: Auto (follows Windows 'Animation effects'), On or Off\r\n" +
"Animations=Auto\r\n" +
"; Clock format (.NET date/time format; 24-hour by default)\r\n" +
"TimeFormat=HH:mm\r\n" +
"; Text font: the first installed one in this list (restart Notch after changing)\r\n" +
"Font=SF Pro Display, SF Pro Text, SF UI Display, SF UI Text, Inter, Segoe UI Variable Display, Segoe UI\r\n" +
"; Rendering: Software (default; lightest for this small see-through window) or GPU\r\n" +
"Rendering=Software\r\n" +
"; Surface style: Black (flat #000000), Graphite (soft dark grey) or Glass (a frosted, see-through tint)\r\n" +
"Style=Black\r\n" +
"; Theme: Dark or Light (restart Notch after changing it here)\r\n" +
"Theme=Dark\r\n" +
"; 1 = a thin light rim around the notch (on by default with Glass)\r\n" +
"; EdgeHighlight=1\r\n" +
"; 0 = hide the time while the notch is idle (a plain pill)\r\n" +
"IdleClock=1\r\n" +
"\r\n" +
"[Music]\r\n" +
"; 1 = the Music tab's lyrics button: songs are looked up on lrclib.net (title, artist, album and length are sent)\r\n" +
"Lyrics=1\r\n" +
"\r\n" +
"[Weather]\r\n" +
"; A place name (e.g. London, or Paris, France) - looked up with Open-Meteo's geocoding service.\r\n" +
"; Or leave empty and set Latitude/Longitude instead.\r\n" +
"Location=\r\n" +
"Latitude=\r\n" +
"Longitude=\r\n" +
"RefreshMinutes=30\r\n" +
"\r\n" +
"[Apps]\r\n" +
"; The Apps tab, set from its + button (right-click an app to remove it): Name|Target[|fallback command].\r\n" +
"; Target is an .exe or .lnk path, or a Start app ID (PowerShell's Get-StartApps lists them). Up to 30 (App1..App30).\r\n" +
"\r\n" +
"[Files]\r\n" +
"; Where files dropped on the notch are saved (empty = your Downloads folder). Change it in the Files tab.\r\n" +
"Folder=\r\n" +
"\r\n" +
"[Notes]\r\n" +
"; Where the Notes tab saves Markdown notes (empty = %USERPROFILE%\\Documents\\NotchalutyNotes, created automatically).\r\n" +
"; Change it in Settings > Notes, e.g. to your own Obsidian vault. Environment variables like %USERPROFILE% work.\r\n" +
"Folder=\r\n" +
"\r\n" +
"[Home]\r\n" +
"; The two Home widgets: reminders, timer or aiusage\r\n" +
"Widget1=reminders\r\n" +
"Widget2=aiusage\r\n" +
"\r\n" +
"[AIUsage]\r\n" +
"; The Home tab's AI Usage widget. Off by default: when on, Notch reads that app's existing sign-in\r\n" +
"; (Claude Code: %USERPROFILE%\\.claude, Codex: %USERPROFILE%\\.codex) and asks only its own service for usage.\r\n" +
"ShowClaude=0\r\n" +
"ShowChatGPT=0\r\n" +
"\r\n" +
"[Reminders]\r\n" +
"; Set from the Home tab's Reminders widget (Item1..Item40)\r\n" +
"\r\n" +
"[QuickActions]\r\n" +
"; App IDs (from PowerShell: Get-StartApps). Defaults are the Microsoft Store versions.\r\n" +
"ChatGPTApp=OpenAI.Codex_2p2nqsd0c76g0!App\r\n" +
"ClaudeApp=AnthropicPBC.Claude_fnn82j28hfe8t!Claude\r\n" +
"; The app's own quick-chat shortcut, e.g. Alt+Win+P. Empty = just open the app.\r\n" +
"; ChatGPT (Windows app): Alt+Win+P shows its mini chat (ChatGPT: Settings > Mini & Pets). Avoid Alt+Space: Windows uses it for the window menu.\r\n" +
"; Claude (Windows app): Ctrl+Alt+Space opens its Quick Entry bar.\r\n" +
"ChatGPTShortcut=Alt+Win+P\r\n" +
"ClaudeShortcut=Ctrl+Alt+Space\r\n" +
"; How long to wait after starting an app before pressing its shortcut (milliseconds)\r\n" +
"LaunchDelayMs=2500\r\n" +
"\r\n" +
"[Clock]\r\n" +
"; Set from the Clock tab: last timer length (seconds), alarms (time|1 = on, separated by ;) and the chime\r\n" +
"Timer=300\r\n" +
"Alarms=\r\n" +
"Chime=1\r\n";
    }
}
