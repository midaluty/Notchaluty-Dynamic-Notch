using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Notch.Core;
using Notch.UI;

namespace Notch.Services
{
    /// <summary>
    /// ChatGPT / Claude buttons. These use the installed apps themselves, with their own sign-in
    /// and chat: start the app if it isn't running, then press the app's own quick-chat shortcut
    /// (as configured in notch.ini / the settings view). No chat UI or API keys of our own.
    /// </summary>
    public static class QuickActions
    {
        public static async void Run(string app, NotchWindow host)
        {
            string appId = Settings.Get("QuickActions", app + "App", "");
            string shortcutText = Settings.Get("QuickActions", app + "Shortcut", "");

            if (!Native.AppInstalled(appId))
            {
                host.ShowMessage(app + " isn't installed",
                    "Install the " + app + " app (Microsoft Store), then try again. If it's installed somewhere else, set its app ID in notch.ini: [QuickActions] " +
                    app + "App= (PowerShell: Get-StartApps lists the IDs).", "Open settings", host.OpenSettings);
                return;
            }

            Shortcut shortcut;
            if (!Shortcut.TryParse(shortcutText, out shortcut))
            {
                // No shortcut we can press reliably: say so, and offer to just open the app.
                string why = "No quick-chat shortcut is set for " + app + ".";
                host.ShowMessage("Set up " + app + " quick chat",
                    why + " If your " + app + " app has a quick-chat shortcut, set the same one in Notch settings (gear). Until then this button opens the " + app + " app.",
                    "Open " + app, () => { host.ClosePanel(); Launch(appId); });
                return;
            }

            bool running = IsRunning(appId);
            host.ClosePanel();
            if (!running)
            {
                Launch(appId);
                await Task.Delay(Math.Max(500, Settings.GetInt("QuickActions", "LaunchDelayMs", 2500)));
            }
            else
            {
                await Task.Delay(120); // let the notch give up focus first
            }
            shortcut.Press();
        }

        /// <summary>Starts (or brings to front) an installed app by its AppUserModelID.</summary>
        public static void Launch(string appId)
        {
            try { Process.Start("explorer.exe", @"shell:AppsFolder\" + appId); } catch (Exception) { }
        }

        /// <summary>Is any process of this packaged app running?</summary>
        public static bool IsRunning(string appId)
        {
            string family = appId.Split('!')[0];
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string id = Native.AppIdOfProcess(p.Id);
                    if (id != null && (id.Equals(appId, StringComparison.OrdinalIgnoreCase) ||
                                       id.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
            return false;
        }
    }

    /// <summary>A key combination like Ctrl+Alt+Space, parsed from text and pressed with SendInput.</summary>
    public sealed class Shortcut
    {
        public bool Ctrl, Alt, Shift, Win;
        public Key Key;

        public static bool TryParse(string text, out Shortcut s)
        {
            s = null;
            if (string.IsNullOrEmpty(text)) return false;
            Shortcut r = new Shortcut();
            string[] parts = text.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                string l = p.ToLowerInvariant();
                bool last = i == parts.Length - 1;
                if (!last && (l == "ctrl" || l == "control")) r.Ctrl = true;
                else if (!last && l == "alt") r.Alt = true;
                else if (!last && l == "shift") r.Shift = true;
                else if (!last && (l == "win" || l == "windows")) r.Win = true;
                else if (last)
                {
                    Key k;
                    if (p.Length == 1 && char.IsDigit(p[0])) k = (Key)Enum.Parse(typeof(Key), "D" + p);
                    else if (!Enum.TryParse(p, true, out k)) return false;
                    r.Key = k;
                }
                else return false;
            }
            if (r.Key == Key.None) return false;
            s = r;
            return true;
        }

        public static string KeyName(Key k)
        {
            if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
            return k.ToString();
        }

        public void Press()
        {
            List<Native.INPUT> inputs = new List<Native.INPUT>();
            if (Ctrl) inputs.Add(KeyInput(0x11, false));
            if (Alt) inputs.Add(KeyInput(0x12, false));
            if (Shift) inputs.Add(KeyInput(0x10, false));
            if (Win) inputs.Add(KeyInput(0x5B, false));
            ushort vk = (ushort)KeyInterop.VirtualKeyFromKey(Key);
            inputs.Add(KeyInput(vk, false));
            inputs.Add(KeyInput(vk, true));
            if (Win) inputs.Add(KeyInput(0x5B, true));
            if (Shift) inputs.Add(KeyInput(0x10, true));
            if (Alt) inputs.Add(KeyInput(0x12, true));
            if (Ctrl) inputs.Add(KeyInput(0x11, true));
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        }

        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);

        /// <summary>
        /// One key event, sent the way a real keyboard would: with its scan code, and marked as
        /// an extended key where the hardware key is one (the Windows keys, arrows, Insert/Delete...).
        /// Some apps' global shortcuts ignore a Windows key sent without the extended flag.
        /// </summary>
        static Native.INPUT KeyInput(ushort vk, bool up)
        {
            Native.INPUT i = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            i.ki.wVk = vk;
            i.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            bool extended = vk == 0x5B || vk == 0x5C || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x6F;
            i.ki.dwFlags = (up ? Native.KEYEVENTF_KEYUP : 0) | (extended ? 0x1u : 0);
            return i;
        }
    }
}
