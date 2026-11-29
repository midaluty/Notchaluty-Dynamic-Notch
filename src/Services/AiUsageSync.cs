using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Notch.Services
{
    /// <summary>One usage limit: its length ("5h", "Week", "Month"), the share used (0-100) and when it resets.</summary>
    public sealed class AiWindow
    {
        public string Label;
        public double Percent;
        public DateTime ResetsAt;
    }

    /// <summary>One AI's plan usage: its limits, or why there are none.</summary>
    public sealed class AiPlanUsage
    {
        public string Name;
        public List<AiWindow> Windows = new List<AiWindow>();
        /// <summary>Why there are no figures (e.g. not signed in), or null.</summary>
        public string Problem = "Syncing…";
        public DateTime UpdatedAt;
    }

    /// <summary>
    /// Claude and ChatGPT plan usage for the Home tab's AI Usage widget, read with the sign-ins of
    /// the apps already on this PC (the user chose this):
    ///   Claude:  Claude Code's sign-in (%USERPROFILE%\.claude\.credentials.json, "claudeAiOauth"),
    ///            asking Anthropic the same thing Claude Code's /usage screen shows (5-hour, weekly).
    ///   ChatGPT: the Codex app's sign-in (%USERPROFILE%\.codex\auth.json), asking ChatGPT what
    ///            Codex's usage screen shows (the plan's limits; a free plan has one 30-day limit).
    /// Read-only: Notch never refreshes or rewrites either sign-in (that could sign the app out);
    /// when one expires, the widget says to open that app once. Neither is a public API, so either
    /// may change without notice; failures show as a short message, never as made-up numbers.
    /// Only fetched while the Home tab shows the widget: on opening, then every 2 minutes.
    /// </summary>
    public static class AiUsage
    {
        public static readonly AiPlanUsage Claude = new AiPlanUsage { Name = "Claude" };
        public static readonly AiPlanUsage ChatGpt = new AiPlanUsage { Name = "ChatGPT" };
        public static event EventHandler Changed;

        static bool busy;
        static DateTime lastFetch;

        /// <summary>Fetches both, unless that happened under <paramref name="minSeconds"/> ago.</summary>
        public static async void Refresh(int minSeconds)
        {
            if (busy || (DateTime.Now - lastFetch).TotalSeconds < minSeconds) return;
            busy = true;
            lastFetch = DateTime.Now;
            try
            {
                // Only sync the ones switched on in Settings > AI Usage: a hidden one's sign-in isn't read or sent anywhere.
                if (Core.Settings.GetBool("AIUsage", "ShowClaude", false)) Copy(await Task.Run(() => FetchClaude()), Claude);
                if (Core.Settings.GetBool("AIUsage", "ShowChatGPT", false)) Copy(await Task.Run(() => FetchChatGpt()), ChatGpt);
            }
            catch (Exception e) { Program.Log(e); }
            finally { busy = false; }
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        static void Copy(AiPlanUsage from, AiPlanUsage to)
        {
            to.Windows = from.Windows;
            to.Problem = from.Problem;
            to.UpdatedAt = DateTime.Now;
        }

        static string Home(string rel) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), rel); }

        // ---------------------------------------------------------------- Claude

        static AiPlanUsage FetchClaude()
        {
            AiPlanUsage u = new AiPlanUsage { Name = "Claude" };
            string token = null;
            try
            {
                Dictionary<string, object> creds = ReadJson(Home(@".claude\.credentials.json"));
                Dictionary<string, object> oauth = creds != null && creds.ContainsKey("claudeAiOauth") ? creds["claudeAiOauth"] as Dictionary<string, object> : null;
                if (oauth != null && oauth.ContainsKey("accessToken")) token = oauth["accessToken"] as string;
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(token)) { u.Problem = "Sign in to Claude Code to sync"; return u; }

            Dictionary<string, object> r = Get("https://api.anthropic.com/api/oauth/usage", u, "Claude Code", delegate (WebHeaderCollection h)
            {
                h[HttpRequestHeader.Authorization] = "Bearer " + token;
                h["anthropic-beta"] = "oauth-2025-04-20";
            });
            if (r == null) return u;
            AddClaude(u, r, "five_hour", "5h");
            AddClaude(u, r, "seven_day", "Week");
            u.Problem = u.Windows.Count == 0 ? "No usage limits reported" : null;
            return u;
        }

        static void AddClaude(AiPlanUsage u, Dictionary<string, object> r, string key, string label)
        {
            Dictionary<string, object> w = r.ContainsKey(key) ? r[key] as Dictionary<string, object> : null;
            if (w == null || !w.ContainsKey("utilization") || w["utilization"] == null) return;
            AiWindow a = new AiWindow { Label = label, Percent = Convert.ToDouble(w["utilization"], CultureInfo.InvariantCulture) };
            DateTime at;
            if (w.ContainsKey("resets_at") && w["resets_at"] is string && DateTime.TryParse((string)w["resets_at"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at))
                a.ResetsAt = at.ToLocalTime();
            u.Windows.Add(a);
        }

        // ---------------------------------------------------------------- ChatGPT (Codex)

        static AiPlanUsage FetchChatGpt()
        {
            AiPlanUsage u = new AiPlanUsage { Name = "ChatGPT" };
            string token = null, account = null;
            try
            {
                Dictionary<string, object> auth = ReadJson(Home(@".codex\auth.json"));
                Dictionary<string, object> tokens = auth != null && auth.ContainsKey("tokens") ? auth["tokens"] as Dictionary<string, object> : null;
                if (tokens != null)
                {
                    token = tokens.ContainsKey("access_token") ? tokens["access_token"] as string : null;
                    account = tokens.ContainsKey("account_id") ? tokens["account_id"] as string : null;
                }
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(token)) { u.Problem = "Sign in to Codex to sync"; return u; }

            Dictionary<string, object> r = Get("https://chatgpt.com/backend-api/wham/usage", u, "Codex", delegate (WebHeaderCollection h)
            {
                h[HttpRequestHeader.Authorization] = "Bearer " + token;
                if (!string.IsNullOrEmpty(account)) h["ChatGPT-Account-Id"] = account;
            });
            if (r == null) return u;
            Dictionary<string, object> rl = r.ContainsKey("rate_limit") ? r["rate_limit"] as Dictionary<string, object> : null;
            if (rl != null)
            {
                AddCodex(u, rl, "primary_window");
                AddCodex(u, rl, "secondary_window");
            }
            u.Problem = u.Windows.Count == 0 ? "No usage limits reported" : null;
            return u;
        }

        static void AddCodex(AiPlanUsage u, Dictionary<string, object> rl, string key)
        {
            Dictionary<string, object> w = rl.ContainsKey(key) ? rl[key] as Dictionary<string, object> : null;
            if (w == null || !w.ContainsKey("used_percent") || w["used_percent"] == null) return;
            AiWindow a = new AiWindow { Percent = Convert.ToDouble(w["used_percent"], CultureInfo.InvariantCulture) };
            double secs = w.ContainsKey("limit_window_seconds") && w["limit_window_seconds"] != null ? Convert.ToDouble(w["limit_window_seconds"], CultureInfo.InvariantCulture) : 0;
            a.Label = WindowLabel(secs);
            if (w.ContainsKey("reset_at") && w["reset_at"] != null)
                a.ResetsAt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Convert.ToDouble(w["reset_at"], CultureInfo.InvariantCulture)).ToLocalTime();
            u.Windows.Add(a);
        }

        /// <summary>18000 s -> "5h", 604800 -> "Week", 2592000 -> "Month".</summary>
        static string WindowLabel(double secs)
        {
            double h = secs / 3600;
            if (h <= 0) return "Limit";
            if (h < 24) return Math.Round(h) + "h";
            double d = h / 24;
            if (Math.Abs(d - 7) < 0.5) return "Week";
            if (d >= 28 && d <= 31) return "Month";
            return Math.Round(d) + "d";
        }

        // ---------------------------------------------------------------- helpers

        static Dictionary<string, object> ReadJson(string path)
        {
            if (!File.Exists(path)) return null;
            return new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
        }

        /// <summary>A GET with the given headers; null (and the reason in u.Problem) if it failed.</summary>
        static Dictionary<string, object> Get(string url, AiPlanUsage u, string app, Action<WebHeaderCollection> headers)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 15000;
                req.Accept = "application/json";
                req.UserAgent = "NotchIsland/1.0";
                headers(req.Headers);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
            }
            catch (WebException e)
            {
                HttpWebResponse resp = e.Response as HttpWebResponse;
                int code = resp == null ? 0 : (int)resp.StatusCode;
                u.Problem = code == 401 || code == 403 ? "Sign-in expired: open " + app + " once to refresh it"
                    : code == 0 ? "Offline" : "Couldn't sync (" + code + ")";
                return null;
            }
            catch (Exception) { u.Problem = "Couldn't sync"; return null; }
        }
    }
}
