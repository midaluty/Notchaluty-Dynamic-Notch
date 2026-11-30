using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Notch.Core;

namespace Notch.Services
{
    /// <summary>
    /// Lyrics for the song that's playing. Spotify and Apple Music don't share their lyrics with
    /// other apps (Windows' media sessions only carry the title, artist, album and length), so the
    /// song is looked up on LRCLIB (lrclib.net): a free, open lyrics database with no account or
    /// key. Only the title, artist, album and length are sent. Time-synced lyrics are preferred;
    /// plain lyrics are used when that's all there is.
    ///
    /// Lookups happen only while the player is on screen (the Music tab or Home) and the setting
    /// is on (notch.ini [Music] Lyrics=1). Results are kept in memory for the session.
    /// </summary>
    public static class Lyrics
    {
        public sealed class Line
        {
            public TimeSpan At;
            public string Text;
        }

        public enum Status { None, Loading, Found, NotFound, Offline }

        /// <summary>The song the current result is for (title|artist).</summary>
        public static string ForKey = "";
        public static Status State = Status.None;
        /// <summary>The lines, in order. Null unless State is Found.</summary>
        public static List<Line> Lines;
        /// <summary>True when the lines have times (they follow the song); false for plain lyrics.</summary>
        public static bool Synced;
        public static event EventHandler Changed;

        static Dispatcher ui;
        static int version;
        static DateTime lastTry;
        static readonly Dictionary<string, Result> cache = new Dictionary<string, Result>();
        static readonly Queue<string> cacheOrder = new Queue<string>();
        const int CacheSize = 40;

        sealed class Result { public List<Line> Lines; public bool Synced; public Status State; }

        /// <summary>Settings > Music in the notch > Lyrics (on by default). Read once; ReloadSetting re-reads it.</summary>
        public static bool Enabled
        {
            get
            {
                if (!enabled.HasValue) enabled = Settings.GetBool("Music", "Lyrics", true);
                return enabled.Value;
            }
        }
        static bool? enabled;

        /// <summary>notch.ini changed (Settings, or Reload): read the settings again.</summary>
        public static void ReloadSetting() { enabled = null; offsetMs = null; }

        /// <summary>Lines light up this much before their time, so the highlight lands as they start.</summary>
        const int LeadMs = 250;

        /// <summary>
        /// Settings > Lyrics timing (notch.ini [Music] LyricsOffset, in ms): positive shows each line
        /// earlier, for players whose reported position runs behind the sound. -2000 to 2000.
        /// </summary>
        public static int OffsetMs
        {
            get
            {
                if (!offsetMs.HasValue) offsetMs = Math.Max(-2000, Math.Min(2000, Settings.GetInt("Music", "LyricsOffset", 0)));
                return offsetMs.Value;
            }
        }
        static int? offsetMs;

        /// <summary>How far ahead of the player's position lines are shown (the built-in lead plus the timing setting).</summary>
        public static int AheadMs { get { return LeadMs + OffsetMs; } }

        /// <summary>True when the current song has lyrics ready to show.</summary>
        public static bool Available { get { return State == Status.Found && Lines != null && Lines.Count > 0 && ForKey == KeyFor(Media.Title, Media.Artist); } }

        static string KeyFor(string title, string artist) { return (title ?? "").Trim().ToLowerInvariant() + "|" + (artist ?? "").Trim().ToLowerInvariant(); }

        /// <summary>
        /// Looks up the current song if it hasn't been already. Cheap to call often: it does nothing
        /// unless the song changed.
        /// </summary>
        public static void Request(Dispatcher dispatcher)
        {
            ui = dispatcher;
            if (!Enabled || !Media.HasSession || Media.Title.Length == 0)
            {
                if (State != Status.None || Lines != null) { ForKey = ""; Set(Status.None, null, false); }
                return;
            }
            string key = KeyFor(Media.Title, Media.Artist);
            // Offline: try the same song again, but at most every 30 s.
            if (key == ForKey && (State != Status.Offline || DateTime.UtcNow - lastTry < TimeSpan.FromSeconds(30))) return;
            ForKey = key;
            lastTry = DateTime.UtcNow;
            Result cached;
            if (cache.TryGetValue(key, out cached)) { Set(cached.State, cached.Lines, cached.Synced); return; }

            Set(Status.Loading, null, false);
            int v = ++version;
            string title = Media.Title, artist = Media.Artist, album = Media.Album;
            double seconds = Media.Duration.TotalSeconds;
            Task.Run(() =>
            {
                // Songs found before are kept on disk: instant, and they work offline.
                Result r = FromDisk(key);
                if (r == null)
                {
                    r = Fetch(title, artist, album, seconds);
                    if (r.State == Status.Found) ToDisk(key, r);
                }
                ui.BeginInvoke(new Action(() =>
                {
                    if (r.State != Status.Offline) Remember(key, r);
                    if (v != version || key != ForKey) return; // the song changed meanwhile
                    Set(r.State, r.Lines, r.Synced);
                }));
            });
        }

        static void Remember(string key, Result r)
        {
            if (cache.ContainsKey(key)) return;
            cache[key] = r;
            cacheOrder.Enqueue(key);
            while (cacheOrder.Count > CacheSize) cache.Remove(cacheOrder.Dequeue());
        }

        static void Set(Status s, List<Line> lines, bool synced)
        {
            State = s;
            Lines = lines;
            Synced = synced;
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        /// <summary>The index of the line being sung at a position (-1 before the first).</summary>
        public static int LineAt(TimeSpan position)
        {
            if (!Synced || Lines == null) return -1;
            // A little ahead, so the highlight lands as the line starts rather than just after.
            position += TimeSpan.FromMilliseconds(AheadMs);
            int lo = 0, hi = Lines.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Lines[mid].At <= position) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        // ---------------------------------------------------------------- disk cache

        // %LOCALAPPDATA%\NotchIsland\lyrics: one small text file per song found (named by a hash of
        // title|artist). First line "synced" or "plain"; then "milliseconds<TAB>text" or just text.
        static readonly string CacheFolder = System.IO.Path.Combine(Settings.DataFolder, "lyrics");
        const int MaxCachedSongs = 500;

        static string CacheFile(string key)
        {
            using (System.Security.Cryptography.SHA1 sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                return System.IO.Path.Combine(CacheFolder, BitConverter.ToString(h).Replace("-", "").ToLowerInvariant() + ".txt");
            }
        }

        static Result FromDisk(string key)
        {
            try
            {
                string file = CacheFile(key);
                if (!System.IO.File.Exists(file)) return null;
                string[] rows = System.IO.File.ReadAllLines(file, Encoding.UTF8);
                if (rows.Length < 2) return null;
                bool synced = rows[0] == "synced";
                List<Line> lines = new List<Line>();
                for (int i = 1; i < rows.Length; i++)
                {
                    if (!synced) { lines.Add(new Line { Text = rows[i] }); continue; }
                    int tab = rows[i].IndexOf('\t');
                    long ms;
                    if (tab < 0 || !long.TryParse(rows[i].Substring(0, tab), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) continue;
                    lines.Add(new Line { At = TimeSpan.FromMilliseconds(ms), Text = rows[i].Substring(tab + 1) });
                }
                if (lines.Count == 0) return null;
                System.IO.File.SetLastWriteTimeUtc(file, DateTime.UtcNow); // recently used: kept longest
                return new Result { State = Status.Found, Lines = lines, Synced = synced };
            }
            catch (Exception) { return null; }
        }

        static void ToDisk(string key, Result r)
        {
            try
            {
                System.IO.Directory.CreateDirectory(CacheFolder);
                List<string> rows = new List<string> { r.Synced ? "synced" : "plain" };
                foreach (Line l in r.Lines)
                    rows.Add(r.Synced ? ((long)l.At.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "\t" + l.Text : l.Text);
                System.IO.File.WriteAllLines(CacheFile(key), rows, Encoding.UTF8);
                // Keep it small: drop the least recently used songs past the limit.
                System.IO.FileInfo[] files = new System.IO.DirectoryInfo(CacheFolder).GetFiles("*.txt");
                if (files.Length > MaxCachedSongs)
                {
                    Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                    for (int i = 0; i < files.Length - MaxCachedSongs; i++) files[i].Delete();
                }
            }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- lookup

        static Result Fetch(string title, string artist, string album, double seconds)
        {
            // Apple Music reports the artist as "Artist — Album": split it.
            int dash = artist.IndexOf(" — ", StringComparison.Ordinal);
            if (dash > 0)
            {
                if (album.Length == 0) album = artist.Substring(dash + 3).Trim();
                artist = artist.Substring(0, dash).Trim();
            }
            try
            {
                // 1. An exact match (needs the length).
                if (seconds > 0)
                {
                    string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(title) +
                                 "&artist_name=" + Uri.EscapeDataString(artist) +
                                 (album.Length > 0 ? "&album_name=" + Uri.EscapeDataString(album) : "") +
                                 "&duration=" + Math.Round(seconds).ToString(CultureInfo.InvariantCulture);
                    Dictionary<string, object> exact = GetJson(url) as Dictionary<string, object>;
                    Result r = FromRecord(exact);
                    if (r != null) return r;
                }

                // 2. A search, with the title cleaned of "- Remastered 2011", "(feat. ...)" and the like.
                string clean = CleanTitle(title);
                string firstArtist = FirstArtist(artist);
                object[] found = GetJson("https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(clean) +
                                         "&artist_name=" + Uri.EscapeDataString(firstArtist)) as object[];
                Result best = PickBest(found, seconds);
                if (best != null) return best;

                // 3. One more try with the title and artist as a single query.
                found = GetJson("https://lrclib.net/api/search?q=" + Uri.EscapeDataString(clean + " " + firstArtist)) as object[];
                best = PickBest(found, seconds);
                return best ?? new Result { State = Status.NotFound };
            }
            catch (WebException) { return new Result { State = Status.Offline }; }
            catch (Exception) { return new Result { State = Status.NotFound }; }
        }

        /// <summary>The closest-length record with lyrics (synced ones first), within 4 s when the length is known.</summary>
        static Result PickBest(object[] records, double seconds)
        {
            if (records == null) return null;
            Dictionary<string, object> pick = null;
            double pickScore = double.MaxValue;
            foreach (object o in records)
            {
                Dictionary<string, object> rec = o as Dictionary<string, object>;
                if (rec == null || Bool(rec, "instrumental")) continue;
                bool synced = Str(rec, "syncedLyrics").Length > 0;
                if (!synced && Str(rec, "plainLyrics").Length == 0) continue;
                double d = Num(rec, "duration");
                double off = seconds > 0 && d > 0 ? Math.Abs(d - seconds) : 0;
                if (seconds > 0 && d > 0 && off > 4) continue;
                double score = off + (synced ? 0 : 100);
                if (score < pickScore) { pickScore = score; pick = rec; }
            }
            return FromRecord(pick);
        }

        static Result FromRecord(Dictionary<string, object> rec)
        {
            if (rec == null || Bool(rec, "instrumental")) return null;
            string synced = Str(rec, "syncedLyrics"), plain = Str(rec, "plainLyrics");
            List<Line> lines = synced.Length > 0 ? ParseLrc(synced) : null;
            if (lines != null && lines.Count > 0) return new Result { State = Status.Found, Lines = lines, Synced = true };
            if (plain.Length == 0) return null;
            lines = new List<Line>();
            foreach (string l in plain.Replace("\r", "").Split('\n')) lines.Add(new Line { Text = l.Trim() });
            while (lines.Count > 0 && lines[lines.Count - 1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines.Count > 0 ? new Result { State = Status.Found, Lines = lines, Synced = false } : null;
        }

        static readonly Regex Stamp = new Regex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);

        /// <summary>Parses LRC text ("[01:02.34] words"); a line may carry several times.</summary>
        static List<Line> ParseLrc(string lrc)
        {
            List<Line> lines = new List<Line>();
            foreach (string raw in lrc.Replace("\r", "").Split('\n'))
            {
                MatchCollection ms = Stamp.Matches(raw);
                if (ms.Count == 0) continue;
                string text = Stamp.Replace(raw, "").Trim();
                foreach (Match m in ms)
                {
                    double sec;
                    if (!double.TryParse(m.Groups[2].Value.Replace(':', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out sec)) continue;
                    lines.Add(new Line { At = TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) + TimeSpan.FromSeconds(sec), Text = text });
                }
            }
            lines.Sort((a, b) => a.At.CompareTo(b.At));
            // Drop empty lines at the very end (outros), but keep gaps in the middle as pauses.
            while (lines.Count > 0 && lines[lines.Count - 1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines;
        }

        static readonly Regex Extras = new Regex(@"\s*(\((feat|ft|with)\.?[^)]*\)|\[[^\]]*\]|\s-\s.*(remaster|version|edit|live|mix|mono|stereo|explicit).*$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static string CleanTitle(string t)
        {
            string c = Extras.Replace(t, "").Trim();
            return c.Length > 0 ? c : t;
        }

        static string FirstArtist(string a)
        {
            foreach (string sep in new[] { ", ", " & ", " feat. ", " ft. ", " x ", "; " })
            {
                int i = a.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
                if (i > 0) a = a.Substring(0, i);
            }
            return a.Trim();
        }

        static object GetJson(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "NotchIsland/1.1 (lyrics lookup)";
            req.Timeout = 8000;
            req.ReadWriteTimeout = 8000;
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (System.IO.StreamReader sr = new System.IO.StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(sr.ReadToEnd());
            }
            catch (WebException e)
            {
                // 404 = not in the database: an answer, not a network problem.
                HttpWebResponse r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
        }

        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is string ? (string)v : ""; }
        static bool Bool(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        static double Num(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return 0;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
        }
    }
}
