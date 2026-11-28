using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Notch.Services
{
    /// <summary>One app from the Start menu's "All apps".</summary>
    public sealed class InstalledApp
    {
        public string Name;
        /// <summary>A Start app ID (e.g. "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App") or a file path.</summary>
        public string Target;
    }

    /// <summary>
    /// The apps in the Start menu's "All apps" list (the same list PowerShell's Get-StartApps
    /// shows), read from the shell's Applications folder. Read on a background thread when asked;
    /// nothing is kept running.
    /// </summary>
    public static class InstalledApps
    {
        public static Task<List<InstalledApp>> LoadAsync()
        {
            TaskCompletionSource<List<InstalledApp>> done = new TaskCompletionSource<List<InstalledApp>>();
            // The Shell's COM objects want a single-threaded apartment.
            Thread t = new Thread(delegate ()
            {
                try { done.SetResult(Load()); }
                catch (Exception e) { Program.Log(e); done.SetResult(new List<InstalledApp>()); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return done.Task;
        }

        static readonly string[] Skip = { ".url", ".chm", ".txt", ".pdf", ".htm", ".html", ".rtf", ".ini", ".log", ".md" };

        static List<InstalledApp> Load()
        {
            List<InstalledApp> list = new List<InstalledApp>();
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return list;
            object shell = Activator.CreateInstance(shellType);
            object folder = Call(shell, "NameSpace", "shell:AppsFolder");
            if (folder == null) return list;
            object items = Call(folder, "Items");
            int count = (int)Get(items, "Count");
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                object item = Call(items, "Item", i);
                if (item == null) continue;
                string name = ((Get(item, "Name") as string) ?? "").Trim();
                string path = ((Get(item, "Path") as string) ?? "").Trim();
                if (name.Length == 0 || path.Length == 0) continue;
                if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue; // web links
                if (name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                bool doc = false;
                foreach (string ext in Skip) if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { doc = true; break; }
                if (doc || !seen.Add(path)) continue;
                list.Add(new InstalledApp { Name = name, Target = path });
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static object Call(object o, string method, params object[] args)
        {
            return o.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, o, args);
        }

        static object Get(object o, string prop)
        {
            return o.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, o, null);
        }
    }
}
