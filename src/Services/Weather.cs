using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Notch.Core;

namespace Notch.Services
{
    /// <summary>
    /// Current temperature (Celsius) and conditions from Open-Meteo (https://open-meteo.com):
    /// free, documented, no account or API key. The location is set in notch.ini [Weather] or in
    /// the notch's settings view: a place name (looked up with Open-Meteo's geocoding API) or
    /// latitude/longitude. Refreshes every RefreshMinutes (default 30) on a background thread.
    /// </summary>
    public static class Weather
    {
        public static double TemperatureC = double.NaN; // in the chosen unit (see Unit), despite the name
        /// <summary>"C" or "F", from notch.ini [Weather] Units.</summary>
        public static string Unit = "C";
        public static int Code = -1;           // WMO weather code
        public static string Place = "";
        /// <summary>Why there's no reading (shown instead of a number), or null when there is one.</summary>
        public static string Problem = "Set a location";
        public static DateTime UpdatedAt;
        public static event EventHandler Updated;

        static DispatcherTimer timer;
        static Dispatcher ui;
        static bool busy;

        public static void Start(Dispatcher dispatcher)
        {
            ui = dispatcher;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            timer.Tick += delegate { Refresh(); };
            Restart();
        }

        /// <summary>Re-read settings and fetch now (e.g. after the location changed).</summary>
        public static void Restart()
        {
            timer.Stop();
            timer.Interval = TimeSpan.FromMinutes(Math.Max(5, Settings.GetInt("Weather", "RefreshMinutes", 30)));
            timer.Start();
            Refresh();
        }

        public static void Refresh()
        {
            if (busy) return;
            busy = true;
            string location = Settings.Get("Weather", "Location", "");
            string lat = Settings.Get("Weather", "Latitude", ""), lon = Settings.Get("Weather", "Longitude", "");
            string unit = Settings.Get("Weather", "Units", "C").ToUpperInvariant() == "F" ? "F" : "C";
            Task.Run(() =>
            {
                string problem = null, place = "";
                double temp = double.NaN;
                int code = -1;
                try
                {
                    double la, lo;
                    bool haveCoords = double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out la)
                                    & double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out lo);
                    if (!haveCoords && location.Length == 0)
                    {
                        problem = "Set a location";
                    }
                    else
                    {
                        if (!haveCoords)
                        {
                            Dictionary<string, object> geo = GetJson("https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&format=json&name="
                                + Uri.EscapeDataString(location));
                            IList results = geo.ContainsKey("results") ? geo["results"] as IList : null; // JSON arrays arrive as object[]
                            if (results == null || results.Count == 0) throw new WeatherException("Location not found");
                            Dictionary<string, object> r = (Dictionary<string, object>)results[0];
                            la = Convert.ToDouble(r["latitude"], CultureInfo.InvariantCulture);
                            lo = Convert.ToDouble(r["longitude"], CultureInfo.InvariantCulture);
                            place = r.ContainsKey("name") ? (string)r["name"] : location;
                        }
                        else place = location.Length > 0 ? location : "";

                        Dictionary<string, object> w = GetJson(string.Format(CultureInfo.InvariantCulture,
                            "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current=temperature_2m,weather_code&temperature_unit={2}&timezone=auto",
                            la, lo, unit == "F" ? "fahrenheit" : "celsius"));
                        Dictionary<string, object> cur = (Dictionary<string, object>)w["current"];
                        temp = Convert.ToDouble(cur["temperature_2m"], CultureInfo.InvariantCulture);
                        code = Convert.ToInt32(cur["weather_code"], CultureInfo.InvariantCulture);
                    }
                }
                catch (WeatherException e) { problem = e.Message; }
                catch (WebException) { problem = "Weather offline"; }
                catch (Exception) { problem = "Weather unavailable"; }

                ui.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    Problem = problem;
                    if (problem == null)
                    {
                        TemperatureC = temp; Unit = unit; Code = code; Place = place; UpdatedAt = DateTime.Now;
                    }
                    else
                    {
                        TemperatureC = double.NaN; Code = -1; // never show a stale or guessed reading
                    }
                    if (Updated != null) Updated(null, EventArgs.Empty);
                }));
            });
        }

        static Dictionary<string, object> GetJson(string url)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.UserAgent] = "NotchIsland/1.0";
                string json = wc.DownloadString(url);
                return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            }
        }

        class WeatherException : Exception { public WeatherException(string m) : base(m) { } }

        // ------------------------------------------------------------------ WMO codes

        /// <summary>A small monochrome symbol for the weather code.</summary>
        public static string Symbol(int code)
        {
            if (code < 0) return "";
            if (code == 0 || code == 1) return "☀";               // clear / mainly clear
            if (code == 2) return "⛅";                             // partly cloudy
            if (code == 3) return "☁";                             // overcast
            if (code == 45 || code == 48) return "☁";              // fog
            if (code >= 71 && code <= 77 || code == 85 || code == 86) return "❄"; // snow
            if (code >= 95) return "⚡";                            // thunderstorm
            return "☂";                                            // drizzle / rain / showers
        }

        public static string Describe(int code)
        {
            switch (code)
            {
                case 0: return "Clear";
                case 1: return "Mainly clear";
                case 2: return "Partly cloudy";
                case 3: return "Overcast";
                case 45: case 48: return "Fog";
                case 51: case 53: case 55: case 56: case 57: return "Drizzle";
                case 61: case 63: case 65: case 66: case 67: return "Rain";
                case 71: case 73: case 75: case 77: return "Snow";
                case 80: case 81: case 82: return "Showers";
                case 85: case 86: return "Snow showers";
                case 95: case 96: case 99: return "Thunderstorm";
                default: return "";
            }
        }
    }
}
