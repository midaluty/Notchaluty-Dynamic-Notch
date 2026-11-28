using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Notch.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Notch.Services
{
    /// <summary>
    /// Now playing, from Windows' media sessions (Windows.Media.Control), the same source as the
    /// media controls in the volume flyout. Works with Spotify, Apple Music, browsers and any
    /// player that reports to Windows. Changes arrive as events, plus a quick check every 4 s because those events are unreliable.
    /// </summary>
    public static class Media
    {
        public static bool HasSession;
        public static string Title = "", Artist = "", Album = "", AppId = "";
        public static BitmapImage Cover;
        public static bool Playing, ShuffleOn, CanShuffle, CanPrevious, CanNext, CanPlayPause, CanSeek;
        public static TimeSpan Position, Duration;
        static DateTimeOffset positionAt;
        public static event EventHandler Changed;

        static GlobalSystemMediaTransportControlsSessionManager manager;
        static GlobalSystemMediaTransportControlsSession session;
        static Dispatcher ui;
        static int propertiesVersion;

        public static async Task Start(Dispatcher dispatcher)
        {
            ui = dispatcher;
            // Windows doesn't reliably raise its media events in this app: the current player, the
            // song and play/pause can all go stale (seen with Spotify and Apple Music: playing, but
            // the notch said "Not playing" until Notch restarted). So every few seconds ask Windows
            // afresh for the current player and re-read its state. They're quick local calls.
            // This timer starts first, so nothing below can stop it.
            DispatcherTimer check = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(4) };
            check.Tick += async delegate { await Check(); };
            check.Start();
            await Check();
        }

        static bool checking;

        /// <summary>
        /// One look at Windows' media sessions. Every call has a time limit: a request Windows never
        /// answers (e.g. at sign-in, before its media service is up) used to leave Notch waiting
        /// forever, with no further checks.
        /// </summary>
        static async Task Check()
        {
            if (checking) return;
            checking = true;
            try
            {
                GlobalSystemMediaTransportControlsSessionManager m = await WithTimeout(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 5000);
                if (m == null) return; // try again next tick
                if (manager == null)
                {
                    // Events, when they do arrive, make changes show at once.
                    manager = m;
                    manager.CurrentSessionChanged += delegate { Post(() => Recheck(manager)); };
                    manager.SessionsChanged += delegate { Post(() => Recheck(manager)); };
                }
                Recheck(m);
            }
            catch (Exception) { }
            finally { checking = false; }
        }

        /// <summary>Awaits a Windows Runtime call for at most <paramref name="ms"/>; default(T) if it doesn't answer in time.</summary>
        static async Task<T> WithTimeout<T>(Windows.Foundation.IAsyncOperation<T> op, int ms)
        {
            Task<T> t = WinRt.AsTask(op);
            if (await Task.WhenAny(t, Task.Delay(ms)) != t)
            {
                try { op.Cancel(); } catch (Exception) { }
                return default(T);
            }
            return await t;
        }

        /// <summary>Attaches to the given manager's current media session if it changed, else refreshes it.</summary>
        static void Recheck(GlobalSystemMediaTransportControlsSessionManager from)
        {
            if (from == null) return;
            GlobalSystemMediaTransportControlsSession s;
            try { s = from.GetCurrentSession(); } catch (Exception) { return; }
            string id = s == null ? null : s.SourceAppUserModelId;
            string currentId = session == null ? null : session.SourceAppUserModelId;
            if (s == null && session == null) return;
            if (s != null && session != null && id == currentId)
            {
                // Same player: keep the session unless it went away (the player restarted), and
                // re-read its state in case Windows didn't tell us about a change.
                try { session.GetPlaybackInfo(); }
                catch (Exception) { Attach(s); return; }
                Refresh(session);
                return;
            }
            Attach(s);
        }

        static int coverTries;

        /// <summary>Re-reads play state and position; reloads the song details if they changed or the cover is missing.</summary>
        static async void Refresh(GlobalSystemMediaTransportControlsSession s)
        {
            string before = Playing + "|" + CanPlayPause + CanNext + CanPrevious + CanShuffle + ShuffleOn + "|" + Duration;
            ReadPlayback(s);
            ReadTimeline(s);
            if (before != Playing + "|" + CanPlayPause + CanNext + CanPrevious + CanShuffle + ShuffleOn + "|" + Duration) Raise();
            try
            {
                GlobalSystemMediaTransportControlsSessionMediaProperties p = await WithTimeout(s.TryGetMediaPropertiesAsync(), 3000);
                if (p == null || s != session) return;
                bool changed = (p.Title ?? "") != Title || ((p.Artist ?? "").Length > 0 && (p.Artist ?? "") != Artist);
                if (changed) coverTries = 0;
                bool needCover = Cover == null && p.Thumbnail != null && coverTries < 3;
                if (changed || needCover)
                {
                    if (needCover && !changed) coverTries++;
                    LoadProperties(s);
                }
            }
            catch (Exception) { }
        }

        static void Post(Action a) { ui.BeginInvoke(a); }

        static void Raise() { if (Changed != null) Changed(null, EventArgs.Empty); }

        static void Attach(GlobalSystemMediaTransportControlsSession s)
        {
            session = s;
            HasSession = s != null;
            if (s == null)
            {
                Title = Artist = Album = AppId = "";
                Cover = null;
                Playing = false;
                Raise();
                return;
            }
            AppId = s.SourceAppUserModelId ?? "";
            coverTries = 0;
            s.MediaPropertiesChanged += (x, e) => { if (x == session) Post(() => LoadProperties(x)); };
            s.PlaybackInfoChanged += (x, e) => { if (x == session) Post(() => { ReadPlayback(x); Raise(); }); };
            s.TimelinePropertiesChanged += (x, e) => { if (x == session) Post(() => { ReadTimeline(x); Raise(); }); };
            ReadPlayback(s);
            ReadTimeline(s);
            LoadProperties(s);
        }

        static async void LoadProperties(GlobalSystemMediaTransportControlsSession s)
        {
            int version = ++propertiesVersion;
            try
            {
                GlobalSystemMediaTransportControlsSessionMediaProperties p = await WithTimeout(s.TryGetMediaPropertiesAsync(), 3000);
                if (p == null) return; // no answer: the next check tries again
                byte[] image = null;
                if (p.Thumbnail != null)
                {
                    try
                    {
                        IRandomAccessStreamWithContentType stream = await WithTimeout(p.Thumbnail.OpenReadAsync(), 3000);
                        if (stream == null) throw new TimeoutException();
                        using (DataReader reader = new DataReader(stream.GetInputStreamAt(0)))
                        {
                            uint size = (uint)Math.Min(stream.Size, 8 * 1024 * 1024);
                            await WinRt.AsTask(reader.LoadAsync(size));
                            image = new byte[size];
                            reader.ReadBytes(image);
                        }
                        stream.Dispose();
                    }
                    catch (Exception) { image = null; }
                }
                Post(() =>
                {
                    if (version != propertiesVersion || s != session) return; // a newer update won
                    Title = p.Title ?? "";
                    Artist = p.Artist ?? "";
                    if (Artist.Length == 0) Artist = p.AlbumArtist ?? "";
                    Album = p.AlbumTitle ?? "";
                    Cover = Decode(image);
                    Raise();
                });
            }
            catch (Exception)
            {
                Post(() => { Title = ""; Artist = ""; Cover = null; Raise(); });
            }
        }

        static BitmapImage Decode(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            try
            {
                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = 160; // a little above the largest size it's shown at (78 px at up to 200% scaling would need 156)
                b.StreamSource = new MemoryStream(data);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch (Exception) { return null; }
        }

        static void ReadPlayback(GlobalSystemMediaTransportControlsSession s)
        {
            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                GlobalSystemMediaTransportControlsSessionPlaybackControls c = info.Controls;
                CanPrevious = c.IsPreviousEnabled;
                CanNext = c.IsNextEnabled;
                CanPlayPause = c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled;
                CanShuffle = c.IsShuffleEnabled;
                CanSeek = c.IsPlaybackPositionEnabled;
                bool? shuffle = info.IsShuffleActive;
                ShuffleOn = shuffle.HasValue && shuffle.Value;
            }
            catch (Exception) { }
        }

        static void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
        {
            try
            {
                GlobalSystemMediaTransportControlsSessionTimelineProperties t = s.GetTimelineProperties();
                Duration = t.EndTime - t.StartTime;
                Position = t.Position - t.StartTime;
                positionAt = t.LastUpdatedTime.Year > 2000 ? t.LastUpdatedTime : DateTimeOffset.Now;
            }
            catch (Exception) { Duration = TimeSpan.Zero; Position = TimeSpan.Zero; }
        }

        /// <summary>Position now: players report it occasionally, so it's advanced locally while playing.</summary>
        public static TimeSpan CurrentPosition
        {
            get
            {
                TimeSpan p = Position;
                if (Playing) p += DateTimeOffset.Now - positionAt;
                if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
                return p < TimeSpan.Zero ? TimeSpan.Zero : p;
            }
        }

        // ---------------------------------------------------------------- controls

        public static async void PlayPause() { if (session != null) await Try(session.TryTogglePlayPauseAsync()); }
        public static async void Next() { if (session != null) await Try(session.TrySkipNextAsync()); }
        public static async void Previous() { if (session != null) await Try(session.TrySkipPreviousAsync()); }
        public static async void ToggleShuffle() { if (session != null) await Try(session.TryChangeShuffleActiveAsync(!ShuffleOn)); }

        public static async void Seek(TimeSpan to)
        {
            if (session == null) return;
            Position = to;
            positionAt = DateTimeOffset.Now;
            await Try(session.TryChangePlaybackPositionAsync(to.Ticks));
        }

        static async Task Try(Windows.Foundation.IAsyncOperation<bool> op)
        {
            try { await WinRt.AsTask(op); } catch (Exception) { }
        }

        /// <summary>
        /// Windows' media sessions don't expose the play queue, so the queue button opens the
        /// player itself (where the queue is).
        /// </summary>
        public static void OpenPlayer()
        {
            if (AppId.Length == 0) return;
            if (AppId.Contains("!")) { QuickActions.Launch(AppId); return; } // packaged app (e.g. Store Spotify, Apple Music)
            string name = Path.GetFileNameWithoutExtension(AppId);           // desktop app: "Spotify.exe" -> Spotify
            foreach (Process p in Process.GetProcessesByName(name))
            {
                IntPtr h = p.MainWindowHandle;
                p.Dispose();
                if (h == IntPtr.Zero) continue;
                if (Native.IsIconic(h)) Native.ShowWindow(h, 9 /*SW_RESTORE*/);
                Native.SetForegroundWindow(h);
                return;
            }
        }

        /// <summary>A friendly name for the player, from its app ID.</summary>
        public static string PlayerName
        {
            get
            {
                string id = AppId.ToLowerInvariant();
                if (id.Contains("spotify")) return "Spotify";
                if (id.Contains("applemusic")) return "Apple Music";
                if (id.Contains("zunemusic") || id.Contains("media.player")) return "Media Player";
                if (id.Contains("chrome")) return "Chrome";
                if (id.Contains("msedge")) return "Edge";
                if (id.Contains("firefox")) return "Firefox";
                if (AppId.Length == 0) return "";
                string n = AppId.Split('!')[0];
                n = n.Contains("_") ? n.Substring(0, n.LastIndexOf('_')) : n;
                n = n.Contains(".") ? n.Substring(n.LastIndexOf('.') + 1) : n;
                return Path.GetFileNameWithoutExtension(n);
            }
        }
    }
}
