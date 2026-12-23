using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace SpotMini
{
    class LyricLine
    {
        public double TimeSec;
        public string Text;
    }

    // ------------------------------------------------------------------ 4. Apple Music-style Zen Lyrics Mode
    class ZenLyricsForm : Form
    {
        enum Btn { None, Prev, Play, Next, Like, Full, Close, Seek }
        readonly MainForm m;
        readonly float S;
        readonly Timer anim;
        readonly Bitmap bgMesh = new Bitmap(64, 36);
        PlayerState st = new PlayerState();

        Color c1 = Theme.Accent, c2 = Theme.Accent2, c3 = Color.FromArgb(24, 30, 46);
        double phase;
        bool isFullscreen;
        Rectangle savedBounds;
        Btn hover = Btn.None, down = Btn.None;
        bool draggingSeek;
        double dragRatio;

        // Lyrics state
        string loadedKey = "";
        string statusText = "Дуу тоглуулахад үг энд харагдана…";
        List<LyricLine> lines = new List<LyricLine>();
        bool isSynced;
        double smoothPosSec;
        DateTime lastPosTick = DateTime.UtcNow;
        float scrollY;

        public ZenLyricsForm(MainForm m)
        {
            this.m = m; S = m.S;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            Text = "SpotMini — Zen Lyrics";
            Icon = MainForm.AppIcon;
            Size = new Size((int)(1040 * S), (int)(660 * S));
            MinimumSize = new Size((int)(680 * S), (int)(440 * S));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            anim = new Timer { Interval = 33 };
            anim.Tick += (s, e) => TickAnim();
            CoverCache.CoverUpdated += () => { if (Visible) Invalidate(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Style(Handle, Theme.Edge); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { anim.Start(); SyncLyricsIfNeeded(); }
            else anim.Stop();
        }

        public void SetState(PlayerState s)
        {
            double parsed = ParseSec(s.Pos);
            if (Math.Abs(parsed - smoothPosSec) > 1.8 || !s.Playing || s.Title != st.Title)
                smoothPosSec = parsed;
            lastPosTick = DateTime.UtcNow;
            st = s;
            if (Visible) SyncLyricsIfNeeded();
        }

        static double ParseSec(string t)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            double s = 0;
            foreach (var p in t.Trim().TrimStart('-').Split(':')) { int v; if (!int.TryParse(p, out v)) return 0; s = s * 60 + v; }
            return s;
        }

        void TickAnim()
        {
            if (!Visible) return;
            phase += 0.018;
            c1 = CoverCache.Mix(c1, CoverCache.PrimaryColor, 0.04);
            c2 = CoverCache.Mix(c2, CoverCache.SecondaryColor, 0.04);
            c3 = CoverCache.Mix(c3, CoverCache.DarkAccent, 0.04);

            var now = DateTime.UtcNow;
            double dt = (now - lastPosTick).TotalSeconds;
            lastPosTick = now;
            if (st.Playing) smoothPosSec += dt;

            // Smooth scroll toward active lyric line
            if (lines.Count > 0 && isSynced)
            {
                int active = GetActiveIndex();
                float target = active * (56f * S);
                scrollY += (target - scrollY) * 0.14f;
            }
            Invalidate();
        }

        int GetActiveIndex()
        {
            int idx = 0;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].TimeSec <= smoothPosSec + 0.35) idx = i;
                else break;
            return idx;
        }

        async void SyncLyricsIfNeeded()
        {
            string title = (st.Title ?? "").Trim(), artist = (st.Artist ?? "").Trim();
            string key = title + "|" + artist;
            if (key == loadedKey) return;
            loadedKey = key;
            lines = new List<LyricLine>();
            isSynced = false;
            scrollY = 0;

            if (title.Length == 0) { statusText = "Дуу тоглуулахад үг энд харагдана…"; return; }
            statusText = "Дууны үг хайж байна…";

            try
            {
                string cleanTitle = Regex.Replace(title, @"\s*[\(\[].*?[\)\]]", "").Trim();
                string firstArtist = artist.Split(',')[0].Trim();
                string url = "https://lrclib.net/api/get?artist_name=" + Uri.EscapeDataString(firstArtist) + "&track_name=" + Uri.EscapeDataString(cleanTitle);
                string json = await FetchString(url);
                if (key != loadedKey) return;

                var js = new JavaScriptSerializer();
                Dictionary<string, object> obj = null;
                if (!string.IsNullOrEmpty(json)) obj = js.Deserialize<Dictionary<string, object>>(json);

                // Fallback to search endpoint
                if (obj == null || (Str(obj, "syncedLyrics").Length == 0 && Str(obj, "plainLyrics").Length == 0))
                {
                    string sUrl = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(cleanTitle + " " + firstArtist);
                    string sJson = await FetchString(sUrl);
                    if (key != loadedKey) return;
                    if (!string.IsNullOrEmpty(sJson))
                    {
                        var arr = js.Deserialize<object[]>(sJson);
                        if (arr != null && arr.Length > 0) obj = arr[0] as Dictionary<string, object>;
                    }
                }

                if (obj != null)
                {
                    string synced = Str(obj, "syncedLyrics");
                    string plain = Str(obj, "plainLyrics");
                    if (synced.Length > 0)
                    {
                        lines = ParseLrc(synced);
                        isSynced = lines.Count > 0;
                        statusText = isSynced ? "" : "Энэ дууны үг олдсонгүй";
                        return;
                    }
                    if (plain.Length > 0)
                    {
                        lines = plain.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                     .Select(l => new LyricLine { TimeSec = 0, Text = l.Trim() }).ToList();
                        isSynced = false;
                        statusText = "";
                        return;
                    }
                }
                statusText = "Энэ дууны үг олдсонгүй";
            }
            catch
            {
                if (key == loadedKey) statusText = "Дууны үг татаж чадсангүй";
            }
        }

        static async System.Threading.Tasks.Task<string> FetchString(string url)
        {
            try
            {
                using (var wc = new WebClient { Encoding = Encoding.UTF8 })
                {
                    wc.Headers.Add("User-Agent", "SpotMini/2.0 (https://github.com)");
                    return await wc.DownloadStringTaskAsync(url);
                }
            }
            catch { return null; }
        }

        static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }

        static List<LyricLine> ParseLrc(string lrc)
        {
            var res = new List<LyricLine>();
            var rx = new Regex(@"\[(\d+):(\d+(?:\.\d+)?)\](.*)");
            foreach (var raw in lrc.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var m = rx.Match(raw);
                if (!m.Success) continue;
                int min = int.Parse(m.Groups[1].Value);
                double sec = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                string txt = m.Groups[3].Value.Trim();
                if (txt.Length == 0) txt = "♪";
                res.Add(new LyricLine { TimeSec = min * 60 + sec, Text = txt });
            }
            res.Sort((a, b) => a.TimeSec.CompareTo(b.TimeSec));
            return res;
        }

        public void ToggleFullscreen()
        {
            if (!isFullscreen)
            {
                savedBounds = Bounds;
                Bounds = Screen.FromControl(this).Bounds;
                isFullscreen = true;
            }
            else
            {
                Bounds = savedBounds;
                isFullscreen = false;
            }
            Invalidate();
        }

        // ---------------- layout & painting
        RectangleF SeekTrackR
        {
            get
            {
                int leftW = (int)(Width * 0.42f);
                float covSize = Math.Min(leftW - 90 * S, Height * 0.44f);
                float covX = (leftW - covSize) / 2f;
                float covBottom = Height * 0.14f + covSize;
                float barY = covBottom + 96 * S;
                return new RectangleF(covX, barY, covSize, 5 * S);
            }
        }

        Rectangle BtnR(Btn b)
        {
            if (b == Btn.Seek)
            {
                var tr = SeekTrackR;
                return Rectangle.Round(new RectangleF(tr.X - 6 * S, tr.Y - 10 * S, tr.Width + 12 * S, tr.Height + 20 * S));
            }
            int ib = (int)(34 * S);
            if (b == Btn.Close) return new Rectangle(Width - (int)(16 * S) - ib, (int)(16 * S), ib, ib);
            if (b == Btn.Full) return new Rectangle(Width - (int)(22 * S) - ib * 2, (int)(16 * S), ib, ib);

            int leftW = (int)(Width * 0.42f);
            int cx = leftW / 2, cy = (int)(Height * 0.84f);
            int d = (int)(50 * S), sb = (int)(40 * S), gap = (int)(18 * S);
            if (b == Btn.Play) return new Rectangle(cx - d / 2, cy - d / 2, d, d);
            if (b == Btn.Prev) return new Rectangle(cx - d / 2 - gap - sb, cy - sb / 2, sb, sb);
            if (b == Btn.Next) return new Rectangle(cx + d / 2 + gap, cy - sb / 2, sb, sb);
            if (b == Btn.Like) return new Rectangle(cx + d / 2 + gap * 2 + sb, cy - sb / 2, sb, sb);
            return Rectangle.Empty;
        }

        Btn Hit(Point p)
        {
            foreach (Btn b in new[] { Btn.Seek, Btn.Play, Btn.Prev, Btn.Next, Btn.Like, Btn.Full, Btn.Close })
                if (BtnR(b).Contains(p)) return b;
            return Btn.None;
        }

        void RenderAmbientBg(Graphics g)
        {
            using (var mg = Graphics.FromImage(bgMesh))
            {
                mg.SmoothingMode = SmoothingMode.AntiAlias;
                mg.Clear(Color.FromArgb(12, 12, 18));

                // 3 slow drifting color orbs
                DrawOrb(mg, (float)(32 + Math.Sin(phase * 0.7) * 20), (float)(18 + Math.Cos(phase * 0.5) * 12), 42, Color.FromArgb(165, c1));
                DrawOrb(mg, (float)(46 + Math.Cos(phase * 0.6) * 16), (float)(26 + Math.Sin(phase * 0.8) * 10), 38, Color.FromArgb(145, c2));
                DrawOrb(mg, (float)(14 + Math.Sin(phase * 0.4) * 14), (float)(8 + Math.Cos(phase * 0.9) * 10), 36, Color.FromArgb(140, c3));
            }
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bgMesh, ClientRectangle);
            using (var dim = new SolidBrush(Color.FromArgb(115, 6, 6, 10)))
                g.FillRectangle(dim, ClientRectangle);
        }

        static void DrawOrb(Graphics g, float cx, float cy, float r, Color col)
        {
            var rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(rect);
                using (var pg = new PathGradientBrush(gp) { CenterColor = col, SurroundColors = new[] { Color.FromArgb(0, col) } })
                    g.FillEllipse(pg, rect);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RenderAmbientBg(g);

            int leftW = (int)(Width * 0.42f);
            float covSize = Math.Min(leftW - 90 * S, Height * 0.44f);
            var covR = new RectangleF((leftW - covSize) / 2f, Height * 0.14f, covSize, covSize);

            // Soft shadow under album art
            using (var gp = new GraphicsPath())
            {
                var sr = RectangleF.Inflate(covR, 14 * S, 14 * S); sr.Offset(0, 12 * S);
                gp.AddRectangle(sr);
                using (var pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(135, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } })
                    g.FillRectangle(pg, sr);
            }

            using (var path = Theme.RR(covR, 16 * S))
            {
                if (CoverCache.CurrentCover != null)
                {
                    var s0 = g.Save(); g.SetClip(path);
                    g.DrawImage(CoverCache.CurrentCover, covR);
                    g.Restore(s0);
                    using (var pen = new Pen(Color.FromArgb(45, 255, 255, 255), 1.2f)) g.DrawPath(pen, path);
                }
                else
                {
                    using (var br = new SolidBrush(Color.FromArgb(30, 30, 38))) g.FillPath(br, path);
                    float ls = covSize * 0.4f;
                    Theme.DrawLogo(g, new RectangleF(covR.X + (covSize - ls) / 2, covR.Y + (covSize - ls) / 2, ls, ls), m.Bars);
                }
            }

            // Title & artist under cover
            int textY = (int)(covR.Bottom + 24 * S);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
            using (var ft = new Font("Segoe UI Semibold", 16f))
                TextRenderer.DrawText(g, string.IsNullOrEmpty(st.Title) ? "SpotMini Zen" : st.Title, ft,
                    new Rectangle((int)(24 * S), textY, leftW - (int)(48 * S), (int)(32 * S)), Color.White, flags);
            using (var fa = new Font("Segoe UI", 11.5f))
                TextRenderer.DrawText(g, st.Artist ?? "", fa,
                    new Rectangle((int)(24 * S), textY + (int)(34 * S), leftW - (int)(48 * S), (int)(24 * S)), Color.FromArgb(200, 255, 255, 255), flags);

            // Interactive Progress bar
            var tr = SeekTrackR;
            bool seekHot = hover == Btn.Seek || draggingSeek;
            float barH = seekHot ? 7 * S : 4.5f * S;
            float barY = tr.Y + (tr.Height - barH) / 2f;
            double ratio = draggingSeek ? dragRatio : st.Progress;
            using (var pBg = Theme.RR(new RectangleF(tr.X, barY, tr.Width, barH), barH / 2f))
            using (var br = new SolidBrush(Color.FromArgb(55, 255, 255, 255))) g.FillPath(br, pBg);
            float pw = (float)(tr.Width * ratio);
            if (pw > 1)
                using (var pFg = Theme.RR(new RectangleF(tr.X, barY, pw, barH), barH / 2f))
                using (var br = new SolidBrush(seekHot ? Theme.Accent : Color.White)) g.FillPath(br, pFg);
            if (seekHot)
            {
                float kr = 6.5f * S;
                using (var br = new SolidBrush(Color.White))
                    g.FillEllipse(br, tr.X + pw - kr, barY + barH / 2f - kr, kr * 2, kr * 2);
            }

            string posDisp = draggingSeek ? FormatSec(ParseSec(st.Dur) * dragRatio) : st.Pos;
            using (var fs = new Font("Segoe UI", 8.5f))
            {
                TextRenderer.DrawText(g, posDisp, fs, new Rectangle((int)tr.X, (int)(tr.Y + 10 * S), (int)(50 * S), (int)(18 * S)), Color.FromArgb(180, 255, 255, 255), TextFormatFlags.Left);
                TextRenderer.DrawText(g, st.Dur, fs, new Rectangle((int)(tr.X + tr.Width - 50 * S), (int)(tr.Y + 10 * S), (int)(50 * S), (int)(18 * S)), Color.FromArgb(180, 255, 255, 255), TextFormatFlags.Right);
            }

            // Transport controls + Like
            foreach (var b in new[] { Btn.Prev, Btn.Next })
            {
                var r = BtnR(b);
                if (hover == b) using (var br = new SolidBrush(Color.FromArgb(35, 255, 255, 255))) g.FillEllipse(br, r);
                Theme.Glyph(g, b == Btn.Prev ? "\uE892" : "\uE893", 13f, r, Color.White);
            }
            var pr = BtnR(Btn.Play);
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, pr);
            Theme.Glyph(g, st.Playing ? "\uE769" : "\uE768", 14f, pr, Color.Black);

            var lr = BtnR(Btn.Like);
            if (hover == Btn.Like) using (var br = new SolidBrush(Color.FromArgb(35, 255, 255, 255))) g.FillEllipse(br, lr);
            Theme.Glyph(g, st.Liked ? "\uEB52" : "\uEB51", 12f, lr, st.Liked ? Theme.Accent : Color.FromArgb(200, 255, 255, 255));

            // Right column: Synced Lyrics
            var lyrR = new Rectangle(leftW + (int)(10 * S), (int)(60 * S), Width - leftW - (int)(56 * S), Height - (int)(110 * S));
            var clip = g.Save();
            g.SetClip(lyrR);

            if (lines.Count == 0)
            {
                using (var f = new Font("Segoe UI Semibold", 15f))
                    TextRenderer.DrawText(g, statusText, f, lyrR, Color.FromArgb(165, 255, 255, 255),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
            else
            {
                int active = isSynced ? GetActiveIndex() : -1;
                float centerY = lyrR.Top + lyrR.Height * 0.42f;
                float step = 56f * S;

                using (var fActive = new Font("Segoe UI Bold", 20f))
                using (var fDim = new Font("Segoe UI Semibold", 16f))
                {
                    for (int i = 0; i < lines.Count; i++)
                    {
                        float y = isSynced ? (centerY + i * step - scrollY) : (lyrR.Top + 16 * S + i * (36f * S) - scrollY);
                        if (y < lyrR.Top - 80 * S || y > lyrR.Bottom + 60 * S) continue;

                        bool isAct = i == active;
                        int alpha = isAct ? 255 : (Math.Abs(i - active) == 1 ? 135 : 75);
                        if (!isSynced) alpha = 210;
                        var lineR = new Rectangle(lyrR.Left, (int)y, lyrR.Width, (int)(54 * S));
                        TextRenderer.DrawText(g, lines[i].Text, isAct ? fActive : fDim, lineR,
                            Color.FromArgb(alpha, 255, 255, 255),
                            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    }
                }
            }
            g.Restore(clip);

            // Top right buttons
            foreach (var b in new[] { Btn.Full, Btn.Close })
            {
                var r = BtnR(b);
                if (hover == b) using (var br = new SolidBrush(Color.FromArgb(42, 255, 255, 255))) g.FillEllipse(br, r);
                Theme.Glyph(g, b == Btn.Close ? "\uE8BB" : (isFullscreen ? "\uE73F" : "\uE740"), 10f, r, Color.White);
            }
        }

        static string FormatSec(double sec)
        {
            int s = (int)Math.Max(0, Math.Round(sec));
            return string.Format("{0}:{1:D2}", s / 60, s % 60);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!isSynced && lines.Count > 0)
            {
                float maxScroll = Math.Max(0, lines.Count * 36f * S - 200 * S);
                scrollY = Math.Max(0, Math.Min(maxScroll, scrollY - e.Delta * 0.4f));
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        double RatioFromX(int x)
        {
            var tr = SeekTrackR;
            return tr.Width <= 0 ? 0 : Math.Max(0, Math.Min(1, (x - tr.X) / tr.Width));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (draggingSeek)
            {
                dragRatio = RatioFromX(e.X);
                Invalidate();
                base.OnMouseMove(e);
                return;
            }
            var h = Hit(e.Location);
            if (h != hover) { hover = h; Cursor = h == Btn.None ? Cursors.Default : Cursors.Hand; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            down = Hit(e.Location);
            if (down == Btn.Seek)
            {
                draggingSeek = true;
                dragRatio = RatioFromX(e.X);
                Capture = true;
                Invalidate();
                return;
            }
            if (down == Btn.None)
            {
                if (e.Clicks == 2) { ToggleFullscreen(); return; }
                if (!isFullscreen) Native.Dragging(Handle, Native.HTCAPTION);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (draggingSeek)
            {
                draggingSeek = false;
                Capture = false;
                dragRatio = RatioFromX(e.X);
                smoothPosSec = ParseSec(st.Dur) * dragRatio;
                lastPosTick = DateTime.UtcNow;
                m.Seek(dragRatio);
                down = Btn.None;
                Invalidate();
                base.OnMouseUp(e);
                return;
            }
            var h = Hit(e.Location);
            if (e.Button == MouseButtons.Left && h == down)
            {
                switch (h)
                {
                    case Btn.Play: m.Cmd("play"); break;
                    case Btn.Next: m.Cmd("next"); break;
                    case Btn.Prev: m.Cmd("prev"); break;
                    case Btn.Like: m.Cmd("like"); st.Liked = !st.Liked; Invalidate(); break;
                    case Btn.Full: ToggleFullscreen(); break;
                    case Btn.Close: Hide(); break;
                }
            }
            down = Btn.None;
            base.OnMouseUp(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && bgMesh != null) bgMesh.Dispose();
            base.Dispose(disposing);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { if (isFullscreen) ToggleFullscreen(); else Hide(); return true; }
            if (keyData == Keys.F11) { ToggleFullscreen(); return true; }
            if (keyData == Keys.Space) { m.Cmd("play"); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    // ------------------------------------------------------------------ 7. Mini Wrapped Stats Card
    class WrappedForm : Form
    {
        readonly MainForm m;
        readonly float S;
        int tab; // 0 = Today, 1 = 7 Days, 2 = All Time
        int hoverTab = -1;
        bool hoverClose;

        public WrappedForm(MainForm m)
        {
            this.m = m; S = m.S;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(14, 14, 18);
            Size = new Size((int)(460 * S), (int)(560 * S));
            Text = "SpotMini — Mini Wrapped";
            Icon = MainForm.AppIcon;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Style(Handle, Theme.Edge); }

        Rectangle CloseR { get { int s = (int)(30 * S); return new Rectangle(Width - (int)(16 * S) - s, (int)(16 * S), s, s); } }
        Rectangle TabR(int i)
        {
            int w = (Width - (int)(48 * S)) / 3;
            return new Rectangle((int)(24 * S) + i * w, (int)(66 * S), w - (int)(6 * S), (int)(32 * S));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color accent = CoverCache.PrimaryColor;
            using (var bg = new LinearGradientBrush(ClientRectangle, CoverCache.Mix(Color.FromArgb(16, 16, 22), accent, 0.34), Color.FromArgb(10, 10, 14), 115f))
                g.FillRectangle(bg, ClientRectangle);

            // Header
            using (var ft = new Font("Segoe UI Bold", 15f))
                TextRenderer.DrawText(g, "Mini Wrapped", ft, new Rectangle((int)(24 * S), (int)(16 * S), (int)(260 * S), (int)(32 * S)), Color.White, TextFormatFlags.Left);

            // Close button
            var cr = CloseR;
            if (hoverClose) using (var br = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillEllipse(br, cr);
            Theme.Glyph(g, "\uE8BB", 9f, cr, Color.White);

            // Tabs
            string[] tabLabels = { "Өнөөдөр", "7 хоног", "Бүх цаг үе" };
            using (var fTab = new Font("Segoe UI Semibold", 9.5f))
                for (int i = 0; i < 3; i++)
                {
                    var tr = TabR(i);
                    using (var p = Theme.RR(tr, 16 * S))
                    using (var br = new SolidBrush(tab == i ? accent : Color.FromArgb(hoverTab == i ? 45 : 24, 255, 255, 255)))
                        g.FillPath(br, p);
                    TextRenderer.DrawText(g, tabLabels[i], fTab, tr, tab == i ? Color.Black : Color.FromArgb(220, 220, 230),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }

            int range = tab == 0 ? 0 : (tab == 1 ? 7 : -1);
            int totalSec = StatsTracker.GetTotalSeconds(range);
            int streak = StatsTracker.GetStreakDays();
            var top = StatsTracker.GetTopTracks(range, 5);

            // Hero stat card
            var heroR = new RectangleF(24 * S, 114 * S, Width - 48 * S, 118 * S);
            using (var p = Theme.RR(heroR, 14 * S))
            using (var br = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            using (var pen = new Pen(Color.FromArgb(42, 255, 255, 255)))
            { g.FillPath(br, p); g.DrawPath(pen, p); }

            string timeStr = totalSec >= 3600
                ? string.Format("{0} цаг {1} мин", totalSec / 3600, (totalSec % 3600) / 60)
                : string.Format("{0} мин {1} сек", totalSec / 60, totalSec % 60);

            using (var fLbl = new Font("Segoe UI", 9f))
            using (var fBig = new Font("Segoe UI Bold", 22f))
            using (var fSub = new Font("Segoe UI Semibold", 9.5f))
            {
                TextRenderer.DrawText(g, "НИЙТ СОНССОН ХУГАЦАА", fLbl, new Rectangle((int)(40 * S), (int)(128 * S), Width - (int)(80 * S), (int)(18 * S)), Color.FromArgb(180, 255, 255, 255), TextFormatFlags.Left);
                TextRenderer.DrawText(g, timeStr, fBig, new Rectangle((int)(40 * S), (int)(148 * S), Width - (int)(80 * S), (int)(40 * S)), Color.White, TextFormatFlags.Left);

                string vibe = GetVibe(totalSec);
                TextRenderer.DrawText(g, string.Format("🔥 {0} хоног дараалан   ·   ✨ {1}", streak, vibe), fSub,
                    new Rectangle((int)(40 * S), (int)(196 * S), Width - (int)(80 * S), (int)(22 * S)), accent, TextFormatFlags.Left);
            }

            // Top tracks section
            using (var fSec = new Font("Segoe UI Semibold", 10.5f))
                TextRenderer.DrawText(g, "Хамгийн их сонссон дуунууд", fSec, new Rectangle((int)(24 * S), (int)(250 * S), Width - (int)(48 * S), (int)(24 * S)), Color.White, TextFormatFlags.Left);

            if (top.Count == 0)
            {
                using (var fEmpty = new Font("Segoe UI", 10f))
                    TextRenderer.DrawText(g, "Одоогоор бүртгэгдсэн дуу алга.\nДуу тоглуулахад энд автоматаар бүртгэгдэнэ.", fEmpty,
                        new Rectangle((int)(24 * S), (int)(310 * S), Width - (int)(48 * S), (int)(80 * S)), Color.FromArgb(160, 255, 255, 255),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
            }
            else
            {
                int maxSec = Math.Max(1, top[0].Item2);
                int y = (int)(286 * S);
                using (var fRank = new Font("Segoe UI Bold", 12f))
                using (var fT = new Font("Segoe UI Semibold", 10f))
                using (var fA = new Font("Segoe UI", 8.5f))
                {
                    for (int i = 0; i < top.Count; i++)
                    {
                        var ts = top[i].Item1;
                        int sec = top[i].Item2;
                        var rowR = new RectangleF(24 * S, y, Width - 48 * S, 46 * S);
                        using (var p = Theme.RR(rowR, 10 * S))
                        using (var br = new SolidBrush(Color.FromArgb(20, 255, 255, 255))) g.FillPath(br, p);

                        // Progress fill behind row
                        float fillW = Math.Max(12 * S, rowR.Width * ((float)sec / maxSec));
                        using (var p = Theme.RR(new RectangleF(rowR.X, rowR.Y, fillW, rowR.Height), 10 * S))
                        using (var br = new SolidBrush(Color.FromArgb(32, accent))) g.FillPath(br, p);

                        TextRenderer.DrawText(g, (i + 1).ToString(), fRank, new Rectangle((int)(34 * S), y, (int)(26 * S), (int)(46 * S)),
                            i == 0 ? accent : Color.FromArgb(175, 255, 255, 255), TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);

                        var fl = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                        TextRenderer.DrawText(g, ts.Title, fT, new Rectangle((int)(66 * S), y + (int)(5 * S), Width - (int)(164 * S), (int)(20 * S)), Color.White, fl);
                        TextRenderer.DrawText(g, ts.Artist, fA, new Rectangle((int)(66 * S), y + (int)(24 * S), Width - (int)(164 * S), (int)(16 * S)), Color.FromArgb(180, 255, 255, 255), fl);

                        string dur = sec >= 60 ? (sec / 60) + " мин" : sec + " сек";
                        TextRenderer.DrawText(g, dur, fA, new Rectangle(Width - (int)(92 * S), y, (int)(60 * S), (int)(46 * S)),
                            Color.FromArgb(215, 255, 255, 255), TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

                        y += (int)(52 * S);
                    }
                }
            }
        }

        static string GetVibe(int sec)
        {
            int hour = DateTime.Now.Hour;
            if (sec >= 7200) return "Non-Stop Music Lover";
            if (hour >= 23 || hour < 5) return "Шөнийн сонсогч";
            if (sec >= 1800) return "Deep Focus Vibe";
            if (sec >= 300) return "Chill Mood";
            return "Дөнгөж эхэлж байна";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hc = CloseR.Contains(e.Location);
            int ht = -1;
            for (int i = 0; i < 3; i++) if (TabR(i).Contains(e.Location)) ht = i;
            if (hc != hoverClose || ht != hoverTab)
            {
                hoverClose = hc; hoverTab = ht;
                Cursor = (hc || ht >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (CloseR.Contains(e.Location)) { Hide(); return; }
            for (int i = 0; i < 3; i++) if (TabR(i).Contains(e.Location)) { tab = i; Invalidate(); return; }
            Native.Dragging(Handle, Native.HTCAPTION);
            base.OnMouseDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Hide(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
