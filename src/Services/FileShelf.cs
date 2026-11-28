using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Notch.Core;

namespace Notch.Services
{
    /// <summary>
    /// Files dropped on the notch are copied into one folder (notch.ini [Files] Folder, chosen in
    /// the Files tab; Downloads by default). Copies, never moves, so the originals stay put. Name
    /// clashes get " (2)", " (3)"... like Explorer. Copying runs in the background.
    /// </summary>
    public static class FileShelf
    {
        /// <summary>Most recently saved paths, newest first.</summary>
        public static readonly List<string> Recent = new List<string>();
        public static event EventHandler Changed;
        const int MaxRecent = 6;

        public sealed class Result
        {
            public int Saved;
            public List<string> Failed = new List<string>();
            public string Folder;
        }

        /// <summary>The folder files are saved to (falls back to Downloads if unset or missing).</summary>
        public static string Folder
        {
            get
            {
                string f = Environment.ExpandEnvironmentVariables(Settings.Get("Files", "Folder", ""));
                return f.Length > 0 && Directory.Exists(f) ? f : Downloads;
            }
        }

        public static void SetFolder(string folder)
        {
            Settings.Set("Files", "Folder", folder);
            Raise();
        }

        public static string Downloads
        {
            get
            {
                IntPtr p;
                Guid downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref downloads, 0, IntPtr.Zero, out p) == 0)
                {
                    try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        /// <summary>Copies files and folders into the save folder. Call from the UI thread; completes on it.</summary>
        public static async Task<Result> SaveAsync(string[] paths)
        {
            string folder = Folder;
            Result r = await Task.Run(() =>
            {
                Result res = new Result { Folder = folder };
                List<string> saved = new List<string>();
                foreach (string src in paths)
                {
                    try
                    {
                        string name = Path.GetFileName(src.TrimEnd('\\'));
                        string dest = Unique(Path.Combine(folder, name));
                        if (Directory.Exists(src))
                        {
                            if (IsInside(folder, src)) throw new IOException("can't copy a folder into itself");
                            CopyDirectory(src, dest);
                        }
                        else File.Copy(src, dest, false);
                        saved.Add(dest);
                        res.Saved++;
                    }
                    catch (Exception e) { res.Failed.Add(Path.GetFileName(src) + " (" + e.Message.TrimEnd('.') + ")"); }
                }
                lock (Recent)
                {
                    foreach (string s in saved) { Recent.Remove(s); Recent.Insert(0, s); }
                    while (Recent.Count > MaxRecent) Recent.RemoveAt(Recent.Count - 1);
                }
                return res;
            });
            Raise();
            return r;
        }

        static void Raise() { if (Changed != null) Changed(null, EventArgs.Empty); }

        /// <summary>"report.pdf" -> "report (2).pdf" if it already exists, and so on.</summary>
        static string Unique(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            if (Directory.Exists(path)) { name = Path.GetFileName(path); ext = ""; }
            for (int i = 2; ; i++)
            {
                string p = Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(p) && !Directory.Exists(p)) return p;
            }
        }

        static bool IsInside(string folder, string dir)
        {
            string f = Path.GetFullPath(folder).TrimEnd('\\') + "\\", d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return f.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        static void CopyDirectory(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), false);
            foreach (string d in Directory.GetDirectories(src)) CopyDirectory(d, Path.Combine(dest, Path.GetFileName(d)));
        }

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
    }
}
