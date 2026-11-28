using System;
using System.Reflection;
using Microsoft.Win32;

namespace Notch.Services
{
    /// <summary>
    /// Start with Windows: the standard per-user Run entry
    /// (HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value "Notch"), the same place
    /// Settings > Apps > Startup lists and can switch off. No admin rights needed.
    /// </summary>
    public static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "Notch";

        static string Command { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\""; } }

        /// <summary>True when Windows will start this copy of Notch at sign-in.</summary>
        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    {
                        string v = k == null ? null : k.GetValue(ValueName) as string;
                        return v != null && string.Equals(v.Trim(), Command, StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>Adds or removes the Run entry. Returns false if Windows refused.</summary>
        public static bool Set(bool enable)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enable) k.SetValue(ValueName, Command, RegistryValueKind.String);
                    else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName);
                }
                return true;
            }
            catch (Exception e) { Program.Log(e); return false; }
        }
    }
}
