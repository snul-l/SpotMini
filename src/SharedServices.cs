using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SpotMini
{
    // Shared album cover downloader + multi-color palette extractor
    static class CoverCache
    {
        public static Bitmap CurrentCover;
        public static string CurrentUrl = "";
        public static Color PrimaryColor = Color.FromArgb(30, 215, 96);
        public static Color SecondaryColor = Color.FromArgb(14, 150, 128);
        public static Color DarkAccent = Color.FromArgb(24, 34, 42);
        public static event Action CoverUpdated;

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

        public static async void Load(string url)
        {
            url = url ?? "";
            if (url == CurrentUrl) return;
            CurrentUrl = url;
            if (url.Length == 0 || !url.StartsWith("http"))
            {
                CurrentCover = null;
                PrimaryColor = Theme.Accent;
                SecondaryColor = Theme.Accent2;
                DarkAccent = Color.FromArgb(24, 32, 38);
                if (CoverUpdated != null) CoverUpdated();
                return;
            }

            Bitmap cached;
            if (cache.TryGetValue(url, out cached))
            {
                Apply(cached);
                return;
            }

            try
            {
                byte[] data;
                using (var wc = new WebClient()) data = await wc.DownloadDataTaskAsync(url);
                if (url != CurrentUrl) return;
                Bitmap bmp;
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms))
                    bmp = new Bitmap(img, 300, 300);

                if (cache.Count > 24)
                {
                    var oldest = cache.Keys.First();
                    if (cache[oldest] != CurrentCover) try { cache[oldest].Dispose(); } catch { }
                    cache.Remove(oldest);
                }
                cache[url] = bmp;
                Apply(bmp);
            }
            catch { }
        }

        static void Apply(Bitmap bmp)
        {
            CurrentCover = bmp;
            ExtractPalette(bmp, out PrimaryColor, out SecondaryColor, out DarkAccent);
            if (CoverUpdated != null) CoverUpdated();
        }

        public static void ExtractPalette(Bitmap b, out Color primary, out Color secondary, out Color dark)
        {
            primary = Theme.Accent;
            secondary = Theme.Accent2;
            dark = Color.FromArgb(26, 26, 34);
            try
            {
                using (var small = new Bitmap(10, 10))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(b, 0, 0, 10, 10);
                    }
                    var list = new List<Tuple<double, Color>>();
                    long ar = 0, ag = 0, ab = 0;
                    for (int y = 0; y < 10; y++)
                        for (int x = 0; x < 10; x++)
                        {
                            var c = small.GetPixel(x, y);
                            ar += c.R; ag += c.G; ab += c.B;
                            double sat = c.GetSaturation();
                            double bri = c.GetBrightness();
                            double score = sat * (1.0 - Math.Abs(bri - 0.5) * 1.45);
                            list.Add(Tuple.Create(score, c));
                        }
                    list.Sort((a, c) => c.Item1.CompareTo(a.Item1));
                    var p = list[0].Item1 > 0.12 ? list[0].Item2 : Color.FromArgb((int)(ar / 100), (int)(ag / 100), (int)(ab / 100));
                    var s = p;
                    foreach (var item in list)
                    {
                        if (Math.Abs(item.Item2.GetHue() - p.GetHue()) > 28 && item.Item1 > 0.08)
                        {
                            s = item.Item2;
                            break;
                        }
                    }
                    primary = Boost(p, 185);
                    secondary = Boost(s, 145);
                    dark = Boost(p, 72);
                }
            }
            catch { }
        }

        static Color Boost(Color c, double targetMax)
        {
            double max = Math.Max(c.R, Math.Max(c.G, c.B));
            if (max < 1) return Color.FromArgb(46, 46, 56);
            double k = targetMax / max;
            return Color.FromArgb(Clamp(c.R * k), Clamp(c.G * k), Clamp(c.B * k));
        }

        public static int Clamp(double v) { return (int)Math.Max(0, Math.Min(255, v)); }
        public static Color Mix(Color a, Color b, double k)
        {
            return Color.FromArgb(Clamp(a.R + (b.R - a.R) * k), Clamp(a.G + (b.G - a.G) * k), Clamp(a.B + (b.B - a.B) * k));
        }
    }

    // Minimalist vector Vibing Cat that bobs to the beat and sleeps when paused
    static class VibingPet
    {
        public static void Draw(Graphics g, RectangleF r, bool playing, float peak, double phase, Color accent)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(r.Width, r.Height);
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;

            float bob = playing ? (float)(Math.Sin(phase * 7.0) * (1.2f + peak * 3.2f)) : 0f;
            float tilt = playing ? (float)(Math.Sin(phase * 3.5) * (4.0f + peak * 7.0f)) : 0f;

            var st = g.Save();
            g.TranslateTransform(cx, cy + bob);
            g.RotateTransform(tilt);

            float hr = s * 0.34f; // head radius
            Color body = Color.FromArgb(236, 236, 242);
            Color earIn = playing ? accent : Color.FromArgb(140, 140, 155);

            // Ears
            var leftEar = new[] { new PointF(-hr * 0.85f, -hr * 0.35f), new PointF(-hr * 0.92f, -hr * 1.25f), new PointF(-hr * 0.22f, -hr * 0.82f) };
            var rightEar = new[] { new PointF(hr * 0.85f, -hr * 0.35f), new PointF(hr * 0.92f, -hr * 1.25f), new PointF(hr * 0.22f, -hr * 0.82f) };
            using (var br = new SolidBrush(body))
            {
                g.FillPolygon(br, leftEar);
                g.FillPolygon(br, rightEar);
                // Head oval
                g.FillEllipse(br, -hr, -hr * 0.85f, hr * 2, hr * 1.75f);
            }
            // Inner ears
            using (var br = new SolidBrush(earIn))
            {
                g.FillPolygon(br, new[] { new PointF(-hr * 0.72f, -hr * 0.50f), new PointF(-hr * 0.76f, -hr * 1.02f), new PointF(-hr * 0.36f, -hr * 0.76f) });
                g.FillPolygon(br, new[] { new PointF(hr * 0.72f, -hr * 0.50f), new PointF(hr * 0.76f, -hr * 1.02f), new PointF(hr * 0.36f, -hr * 0.76f) });
            }

            // Face
            using (var darkPen = new Pen(Color.FromArgb(24, 24, 30), Math.Max(1.2f, s * 0.06f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var darkBr = new SolidBrush(Color.FromArgb(24, 24, 30)))
            {
                if (playing)
                {
                    // Happy vibing eyes ( ^ ^ ) when peak is high, else cute dots
                    if (peak > 0.35f)
                    {
                        g.DrawArc(darkPen, -hr * 0.58f, -hr * 0.22f, hr * 0.36f, hr * 0.32f, 200, 140);
                        g.DrawArc(darkPen, hr * 0.22f, -hr * 0.22f, hr * 0.36f, hr * 0.32f, 200, 140);
                    }
                    else
                    {
                        float er = hr * 0.16f;
                        g.FillEllipse(darkBr, -hr * 0.45f - er, -hr * 0.14f - er, er * 2, er * 2);
                        g.FillEllipse(darkBr, hr * 0.45f - er, -hr * 0.14f - er, er * 2, er * 2);
                    }
                    // Tiny headphones band when vibing!
                    using (var hp = new Pen(accent, Math.Max(1.4f, s * 0.075f)))
                        g.DrawArc(hp, -hr * 1.12f, -hr * 1.12f, hr * 2.24f, hr * 1.75f, 195, 150);
                }
                else
                {
                    // Sleeping closed eyes ( - - )
                    g.DrawArc(darkPen, -hr * 0.58f, -hr * 0.16f, hr * 0.36f, hr * 0.28f, 20, 140);
                    g.DrawArc(darkPen, hr * 0.22f, -hr * 0.16f, hr * 0.36f, hr * 0.28f, 20, 140);
                }
                // Cute nose/mouth (w)
                g.FillEllipse(darkBr, -hr * 0.10f, hr * 0.08f, hr * 0.20f, hr * 0.14f);
            }

            g.Restore(st);

            // Floating "z" when sleeping
            if (!playing)
            {
                float zOff = (float)(Math.Sin(phase * 1.6) * 1.8f);
                using (var f = new Font("Segoe UI Semibold", Math.Max(6f, s * 0.28f)))
                using (var br = new SolidBrush(Color.FromArgb(165, 175, 195)))
                    g.DrawString("z", f, br, cx + hr * 0.72f, cy - hr * 1.35f + zOff);
            }
        }
    }

    // Listening stats tracker (local JSON) for "Mini Wrapped"
    class TrackStat
    {
        public string Title = "";
        public string Artist = "";
        public string Cover = "";
        public int Seconds;
        public int Plays;
        public string LastPlayed = "";
    }

    static class StatsTracker
    {
        static string FilePath { get { return Path.Combine(Cfg.Dir, "stats.json"); } }
        public static Dictionary<string, int> DailySeconds = new Dictionary<string, int>();
        public static Dictionary<string, TrackStat> Tracks = new Dictionary<string, TrackStat>();
        public static Dictionary<string, Dictionary<string, int>> DailyTracks = new Dictionary<string, Dictionary<string, int>>();

        static string lastTrackKey = "";
        static int dirtyTicks;

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var root = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath));
                if (root == null) return;

                object dObj;
                if (root.TryGetValue("daily", out dObj) && dObj is Dictionary<string, object>)
                    foreach (var kv in (Dictionary<string, object>)dObj)
                        DailySeconds[kv.Key] = Convert.ToInt32(kv.Value);

                object tObj;
                if (root.TryGetValue("tracks", out tObj) && tObj is Dictionary<string, object>)
                    foreach (var kv in (Dictionary<string, object>)tObj)
                    {
                        var td = kv.Value as Dictionary<string, object>;
                        if (td == null) continue;
                        Tracks[kv.Key] = new TrackStat
                        {
                            Title = Str(td, "title"),
                            Artist = Str(td, "artist"),
                            Cover = Str(td, "cover"),
                            Seconds = Int(td, "seconds"),
                            Plays = Int(td, "plays"),
                            LastPlayed = Str(td, "last")
                        };
                    }

                object dtObj;
                if (root.TryGetValue("dailyTracks", out dtObj) && dtObj is Dictionary<string, object>)
                    foreach (var kv in (Dictionary<string, object>)dtObj)
                    {
                        var inner = kv.Value as Dictionary<string, object>;
                        if (inner == null) continue;
                        var map = new Dictionary<string, int>();
                        foreach (var ik in inner) map[ik.Key] = Convert.ToInt32(ik.Value);
                        DailyTracks[kv.Key] = map;
                    }
            }
            catch { }
        }

        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
        static int Int(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToInt32(v) : 0; }

        public static void RecordSecond(PlayerState st)
        {
            if (st == null || !st.Playing || string.IsNullOrWhiteSpace(st.Title)) return;
            string day = DateTime.Now.ToString("yyyy-MM-dd");
            int cur;
            DailySeconds.TryGetValue(day, out cur);
            DailySeconds[day] = cur + 1;

            string key = (st.Title + "|" + st.Artist).ToLowerInvariant();
            TrackStat ts;
            if (!Tracks.TryGetValue(key, out ts))
            {
                ts = new TrackStat { Title = st.Title, Artist = st.Artist, Cover = st.Cover };
                Tracks[key] = ts;
            }
            if (!string.IsNullOrEmpty(st.Cover)) ts.Cover = st.Cover;
            ts.Seconds++;
            ts.LastPlayed = day;
            if (key != lastTrackKey)
            {
                ts.Plays++;
                lastTrackKey = key;
            }

            Dictionary<string, int> dmap;
            if (!DailyTracks.TryGetValue(day, out dmap))
            {
                dmap = new Dictionary<string, int>();
                DailyTracks[day] = dmap;
            }
            int dsec;
            dmap.TryGetValue(key, out dsec);
            dmap[key] = dsec + 1;

            dirtyTicks++;
            if (dirtyTicks >= 15) { dirtyTicks = 0; Save(); }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                var tracksOut = new Dictionary<string, object>();
                foreach (var kv in Tracks)
                    tracksOut[kv.Key] = new Dictionary<string, object>
                    {
                        { "title", kv.Value.Title },
                        { "artist", kv.Value.Artist },
                        { "cover", kv.Value.Cover },
                        { "seconds", kv.Value.Seconds },
                        { "plays", kv.Value.Plays },
                        { "last", kv.Value.LastPlayed }
                    };
                var root = new Dictionary<string, object>
                {
                    { "daily", DailySeconds },
                    { "tracks", tracksOut },
                    { "dailyTracks", DailyTracks }
                };
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(root));
            }
            catch { }
        }

        public static int GetTotalSeconds(int rangeDays) // 0 = today, 7 = week, -1 = all
        {
            if (rangeDays < 0) return DailySeconds.Values.Sum();
            int sum = 0;
            for (int i = 0; i <= (rangeDays == 0 ? 0 : rangeDays - 1); i++)
            {
                string d = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd");
                int v;
                if (DailySeconds.TryGetValue(d, out v)) sum += v;
            }
            return sum;
        }

        public static List<Tuple<TrackStat, int>> GetTopTracks(int rangeDays, int count)
        {
            if (rangeDays < 0)
                return Tracks.Values.OrderByDescending(t => t.Seconds).Take(count).Select(t => Tuple.Create(t, t.Seconds)).ToList();

            var agg = new Dictionary<string, int>();
            int days = rangeDays == 0 ? 1 : rangeDays;
            for (int i = 0; i < days; i++)
            {
                string d = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd");
                Dictionary<string, int> dm;
                if (!DailyTracks.TryGetValue(d, out dm)) continue;
                foreach (var kv in dm)
                {
                    int cur; agg.TryGetValue(kv.Key, out cur); agg[kv.Key] = cur + kv.Value;
                }
            }
            return agg.OrderByDescending(kv => kv.Value)
                      .Where(kv => Tracks.ContainsKey(kv.Key))
                      .Take(count)
                      .Select(kv => Tuple.Create(Tracks[kv.Key], kv.Value))
                      .ToList();
        }

        public static int GetStreakDays()
        {
            int streak = 0;
            for (int i = 0; i < 365; i++)
            {
                string d = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd");
                int v;
                if (DailySeconds.TryGetValue(d, out v) && v >= 30) streak++;
                else if (i > 0) break;
            }
            return streak;
        }
    }
}
