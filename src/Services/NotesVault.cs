using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Notch.Core;

namespace Notch.Services
{
    /// <summary>
    /// The folder the Notes tab writes to. Default: %USERPROFILE%\Documents\NotchalutyNotes, created
    /// automatically. Users can pick another folder (their own Obsidian vault, for example) in
    /// Settings > Notes; it's stored in notch.ini as [Notes] Folder= and environment variables such
    /// as %USERPROFILE% are expanded. Notes are plain UTF-8 Markdown, so Obsidian opens them normally.
    /// </summary>
    public static class NotesVault
    {
        /// <summary>Raised after the folder changes, so the Notes tab can refresh its list.</summary>
        public static event EventHandler Changed;

        /// <summary>%USERPROFILE%\Documents\NotchalutyNotes</summary>
        public static string DefaultFolder
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents"), "NotchalutyNotes"); }
        }

        /// <summary>The folder chosen in Settings, or the default when none (or an unusable one) is set.</summary>
        public static string Folder
        {
            get
            {
                string custom = Settings.Get("Notes", "Folder", "").Trim('"');
                if (custom.Length > 0)
                {
                    try
                    {
                        string expanded = Environment.ExpandEnvironmentVariables(custom);
                        if (Path.IsPathRooted(expanded)) return Path.GetFullPath(expanded);
                    }
                    catch (Exception) { }
                }
                return DefaultFolder;
            }
        }

        /// <summary>True when the user picked their own folder.</summary>
        public static bool IsCustom { get { return Settings.Get("Notes", "Folder", "").Length > 0; } }

        /// <summary>Stores a custom folder; null or empty goes back to the default.</summary>
        public static void SetFolder(string path)
        {
            Settings.Set("Notes", "Folder", path ?? "");
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        /// <summary>Ensure() that never throws (used at start-up and when the tab opens).</summary>
        public static void TryEnsure()
        {
            try { Ensure(); } catch (Exception) { }
        }

        /// <summary>Creates the notes folder if needed. Returns true if it was just created.</summary>
        public static bool Ensure()
        {
            string f = Folder;
            if (Directory.Exists(f)) return false;
            Directory.CreateDirectory(f);
            return true;
        }

        /// <summary>
        /// Saves a note. A new note gets a name from its first words (or the date and time) and
        /// never overwrites another file; an already-saved note (<paramref name="existing"/>) is
        /// updated in place. Returns the file's full path.
        /// </summary>
        public static string Save(string text, string existing)
        {
            Ensure();
            string path = existing != null && File.Exists(existing) ? existing : UniquePath(NameFor(text, DateTime.Now));
            // UTF-8 without a byte-order mark, written via a temp file so a crash can't leave half a note.
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text ?? "", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            return path;
        }

        /// <summary>
        /// The first 3-5 words, made safe as a file name ("Meeting with Sam about the roadmap");
        /// fewer than 3 usable words gives the local date and time ("28-11-26@17-51").
        /// </summary>
        public static string NameFor(string text, DateTime now)
        {
            string plain = Regex.Replace(text ?? "", @"!?\[([^\]]*)\]\([^)]*\)", "$1");      // [label](link) -> label
            plain = Regex.Replace(plain, @"[#*_`>~=\[\]|]", " ");                              // Markdown marks
            plain = Regex.Replace(plain, @"(?m)^\s*([-+]|\d+\.)\s+", " ");                       // list bullets
            plain = Regex.Replace(plain, @"[\\/:*?""<>|\x00-\x1F]", " ");                        // not allowed in file names
            string[] words = plain.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                  .Select(w => w.Trim('.', ',', ';', '!', '?', '(', ')', '"', '\'', '-'))
                                  .Where(w => w.Length > 0)
                                  .ToArray();
            if (words.Length < 3) return now.ToString("dd-MM-yy@HH-mm", CultureInfo.InvariantCulture);
            string name = string.Join(" ", words.Take(5));
            if (name.Length > 60) name = name.Substring(0, 60).TrimEnd();
            name = name.TrimEnd('.', ' ');
            if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$", RegexOptions.IgnoreCase)) name = "_" + name;
            return name.Length > 0 ? name : now.ToString("dd-MM-yy@HH-mm", CultureInfo.InvariantCulture);
        }

        /// <summary>"name.md", or "name (2).md", "name (3).md"... if taken.</summary>
        static string UniquePath(string name)
        {
            string folder = Folder;
            string p = Path.Combine(folder, name + ".md");
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(folder, name + " (" + i + ").md");
            return p;
        }

        /// <summary>The most recently changed notes in the folder (newest first).</summary>
        public static List<string> Recent(int max)
        {
            try
            {
                if (!Directory.Exists(Folder)) return new List<string>();
                return new DirectoryInfo(Folder).GetFiles("*.md")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(max).Select(f => f.FullName).ToList();
            }
            catch (Exception) { return new List<string>(); }
        }

        /// <summary>Opens a note (or the notes folder) in Obsidian, which adds the folder as a vault the first time.</summary>
        public static void OpenInObsidian(string path)
        {
            path = path ?? Folder;
            try { System.Diagnostics.Process.Start("obsidian://open?path=" + Uri.EscapeDataString(path)); }
            catch (Exception)
            {
                // Obsidian isn't installed (no obsidian:// handler): show the note or folder in Explorer instead.
                try
                {
                    if (File.Exists(path)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
                    else System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
                }
                catch (Exception) { }
            }
        }

        // ---- draft: unsaved text survives closing the panel and restarting Notch

        static string DraftPath { get { return Path.Combine(Settings.DataFolder, "note-draft.txt"); } }

        /// <summary>Keeps the unsaved text (and which note it belongs to) in Notch's own data folder.</summary>
        public static void SaveDraft(string text, string file)
        {
            try
            {
                Directory.CreateDirectory(Settings.DataFolder);
                if (string.IsNullOrEmpty(text) && file == null) { if (File.Exists(DraftPath)) File.Delete(DraftPath); return; }
                File.WriteAllText(DraftPath, (file ?? "") + "\n" + (text ?? ""), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        public static bool LoadDraft(out string text, out string file)
        {
            text = ""; file = null;
            try
            {
                if (!File.Exists(DraftPath)) return false;
                string all = File.ReadAllText(DraftPath);
                int nl = all.IndexOf('\n');
                if (nl < 0) return false;
                string f = all.Substring(0, nl);
                file = f.Length > 0 && File.Exists(f) ? f : null;
                text = all.Substring(nl + 1);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static void ClearDraft()
        {
            try { if (File.Exists(DraftPath)) File.Delete(DraftPath); } catch (Exception) { }
        }
    }
}
