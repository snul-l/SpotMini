using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SpotMini
{
    static class LayeredUtil
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);

        public static void ApplyBitmap(IntPtr hwnd, Bitmap bmp, Point screenPos)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                oldBmp = SelectObject(memDc, hBmp);
                var sz = new SIZE { cx = bmp.Width, cy = bmp.Height };
                var src = new POINT { X = 0, Y = 0 };
                var dst = new POINT { X = screenPos.X, Y = screenPos.Y };
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(hwnd, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                if (oldBmp != IntPtr.Zero) SelectObject(memDc, oldBmp);
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    // ------------------------------------------------------------------ 1. Dynamic Island
    class DynamicIslandForm : Form
    {
        enum Btn { None, Prev, Play, Next, Open, Seek, Like }
        readonly MainForm m;
        readonly float S;
        readonly Timer anim;
        PlayerState st = new PlayerState();

        // Smooth animation state (current vs target dimensions)
        float curW, curH, tgtW, tgtH;
        float expandAmt; // 0 = pill, 0.5 = toast, 1 = full hover
        bool hovering;
        bool draggingSeek;
        double dragRatio;
        DateTime toastUntil = DateTime.MinValue;
        string customToast = "";
        DateTime customToastUntil = DateTime.MinValue;
        string lastTrack = "";
        Btn hoverBtn = Btn.None, downBtn = Btn.None;
        double phase;
        bool dirty = true;
        Bitmap backBuf;

        int MaxW { get { return (int)(388 * S); } }
        int MaxH { get { return (int)(142 * S); } }

        public DynamicIslandForm(MainForm m)
        {
            this.m = m; S = m.S;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(MaxW, MaxH);

            curW = tgtW = 196 * S;
            curH = tgtH = 34 * S;

            anim = new Timer { Interval = 24 };
            anim.Tick += (s, e) => TickAnim();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000; // WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                return cp;
            }
        }

        public void SetEnabled(bool on)
        {
            if (on)
            {
                PlaceTopCenter();
                if (!Visible) Show();
                anim.Start();
                Render();
            }
            else
            {
                anim.Stop();
                if (Visible) Hide();
            }
        }

        void PlaceTopCenter()
        {
            var wa = Screen.PrimaryScreen.Bounds;
            Location = new Point(wa.X + (wa.Width - MaxW) / 2, wa.Y + (int)(6 * S));
        }

        public void ShowToast(string msg)
        {
            customToast = msg ?? "";
            customToastUntil = DateTime.UtcNow.AddSeconds(2.2);
            dirty = true;
            if (Visible) Render();
        }

        public void SetState(PlayerState s)
        {
            st = s;
            dirty = true;
            string key = (s.Title ?? "") + "|" + (s.Artist ?? "");
            if (!string.IsNullOrEmpty(s.Title) && key != lastTrack)
            {
                lastTrack = key;
                toastUntil = DateTime.UtcNow.AddSeconds(4.0);
            }
            if (Visible) Render();
        }

        void TickAnim()
        {
            if (!Visible) return;
            phase += 0.04;

            bool isCustom = DateTime.UtcNow < customToastUntil && !hovering && !draggingSeek;
            bool isToast = DateTime.UtcNow < toastUntil && !hovering && !draggingSeek && !isCustom;
            if (hovering || draggingSeek)
            {
                tgtW = 368 * S;
                tgtH = 128 * S;
            }
            else if (isCustom)
            {
                tgtW = 260 * S;
                tgtH = 38 * S;
            }
            else if (isToast)
            {
                tgtW = 330 * S;
                tgtH = 56 * S;
            }
            else
            {
                tgtW = (st.Playing ? 210 : 178) * S;
                tgtH = 34 * S;
            }

            float prevW = curW, prevH = curH, prevExp = expandAmt;
            float k = 0.22f;
            curW += (tgtW - curW) * k;
            curH += (tgtH - curH) * k;
            if (Math.Abs(tgtW - curW) < 0.5f) curW = tgtW;
            if (Math.Abs(tgtH - curH) < 0.5f) curH = tgtH;

            float targetExp = (hovering || draggingSeek) ? 1f : (isToast ? 0.45f : 0f);
            expandAmt += (targetExp - expandAmt) * 0.22f;
            if (Math.Abs(targetExp - expandAmt) < 0.01f) expandAmt = targetExp;

            // Check if cursor left the pill area
            var pt = PointToClient(Cursor.Position);
            var pill = PillRect;
            bool inside = RectangleF.Inflate(pill, 4 * S, 4 * S).Contains(pt);
            if (hovering && !inside && !draggingSeek) { hovering = false; hoverBtn = Btn.None; dirty = true; }

            bool animating = curW != prevW || curH != prevH || expandAmt != prevExp;
            if (dirty || animating || st.Playing || hovering || draggingSeek || isCustom || isToast)
            {
                dirty = false;
                Render();
            }
        }

        RectangleF PillRect { get { return new RectangleF((MaxW - curW) / 2f, 4 * S, curW, curH); } }

        RectangleF SeekTrackRect
        {
            get
            {
                var pr = PillRect;
                return new RectangleF(pr.X + 48 * S, pr.Y + 70 * S, pr.Width - 96 * S, 4 * S);
            }
        }

        Rectangle SeekHitRect
        {
            get
            {
                var tr = SeekTrackRect;
                return Rectangle.Round(new RectangleF(tr.X - 6 * S, tr.Y - 9 * S, tr.Width + 12 * S, tr.Height + 18 * S));
            }
        }

        Rectangle BtnRect(Btn b)
        {
            var pr = PillRect;
            int cy = (int)(pr.Bottom - 25 * S);
            int cx = (int)(pr.X + pr.Width / 2f);
            int d = (int)(32 * S), sb = (int)(26 * S), gap = (int)(14 * S);
            switch (b)
            {
                case Btn.Play: return new Rectangle(cx - d / 2, cy - d / 2, d, d);
                case Btn.Prev: return new Rectangle(cx - d / 2 - gap - sb, cy - sb / 2, sb, sb);
                case Btn.Next: return new Rectangle(cx + d / 2 + gap, cy - sb / 2, sb, sb);
                case Btn.Like: return new Rectangle((int)(pr.Right - 42 * S), cy - sb / 2, sb, sb);
                case Btn.Open: return new Rectangle((int)(pr.Right - 34 * S), (int)(pr.Y + 12 * S), (int)(22 * S), (int)(22 * S));
                case Btn.Seek: return SeekHitRect;
            }
            return Rectangle.Empty;
        }

        Btn Hit(Point p)
        {
            if (expandAmt < 0.65f) return Btn.None;
            foreach (Btn b in new[] { Btn.Play, Btn.Prev, Btn.Next, Btn.Like, Btn.Open, Btn.Seek })
                if (BtnRect(b).Contains(p)) return b;
            return Btn.None;
        }

        void Render()
        {
            if (!IsHandleCreated) return;
            if (backBuf == null || backBuf.Width != MaxW || backBuf.Height != MaxH)
            {
                if (backBuf != null) backBuf.Dispose();
                backBuf = new Bitmap(MaxW, MaxH, PixelFormat.Format32bppPArgb);
            }
            var bmp = backBuf;
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    var pr = PillRect;
                    float rad = Math.Min(pr.Height / 2f, 24 * S);
                    Color accent = CoverCache.PrimaryColor;
                    float peak = st.Playing ? AudioEngine.PeakLevel : 0f;

                    // Soft outer glow when playing
                    if (st.Playing && peak > 0.05f)
                    {
                        var gr = RectangleF.Inflate(pr, 3 * S, 3 * S);
                        using (var gp = Theme.RR(gr, rad + 3 * S))
                        using (var pen = new Pen(Color.FromArgb(CoverCache.Clamp(45 + peak * 90), accent), 2.5f * S))
                            g.DrawPath(pen, gp);
                    }

                    // Capsule background
                    using (var path = Theme.RR(pr, rad))
                    {
                        using (var br = new SolidBrush(Color.FromArgb(244, 10, 10, 14)))
                            g.FillPath(br, path);
                        using (var pen = new Pen(Color.FromArgb(65, 255, 255, 255), 1f))
                            g.DrawPath(pen, path);

                        var clip = g.Save();
                        g.SetClip(path);

                        // Subtle accent wash on the left
                        using (var wash = new LinearGradientBrush(pr, Color.FromArgb(46, accent), Color.FromArgb(0, accent), 0f))
                            g.FillRectangle(wash, pr);

                        if (DateTime.UtcNow < customToastUntil && expandAmt < 0.25f)
                        {
                            using (var fn = new Font("Segoe UI Semibold", 9f))
                            using (var br = new SolidBrush(Color.White))
                            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                                g.DrawString(customToast, fn, br, pr, sf);
                        }
                        else if (expandAmt < 0.25f)
                        {
                            // ---- Collapsed pill
                            float cs = pr.Height - 10 * S;
                            var cr = new RectangleF(pr.X + 7 * S, pr.Y + 5 * S, cs, cs);
                            DrawCover(g, cr, cs / 2f);

                            // Mini title or SpotMini
                            string lbl = !string.IsNullOrEmpty(st.Title) ? st.Title : "SpotMini";
                            using (var fn = new Font("Segoe UI Semibold", 8.5f))
                            using (var br = new SolidBrush(Color.FromArgb(235, 235, 242)))
                            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                                g.DrawString(lbl, fn, br, new RectangleF(cr.Right + 8 * S, pr.Y, pr.Width - cs - 56 * S, pr.Height), sf);

                            // Live mini waveform on right
                            DrawWave(g, new RectangleF(pr.Right - 36 * S, pr.Y + 8 * S, 24 * S, pr.Height - 16 * S), accent, peak);
                        }
                        else if (expandAmt < 0.7f)
                        {
                            // ---- Toast (track changed)
                            float cs = pr.Height - 14 * S;
                            var cr = new RectangleF(pr.X + 10 * S, pr.Y + 7 * S, cs, cs);
                            DrawCover(g, cr, 8 * S);

                            float tx = cr.Right + 10 * S, tw = pr.Right - tx - 42 * S;
                            using (var ft = new Font("Segoe UI Semibold", 9.5f))
                            using (var fa = new Font("Segoe UI", 8f))
                            using (var br1 = new SolidBrush(Color.White))
                            using (var br2 = new SolidBrush(Color.FromArgb(180, 180, 195)))
                            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                            {
                                g.DrawString(st.Title ?? "SpotMini", ft, br1, new RectangleF(tx, pr.Y + 10 * S, tw, 18 * S), sf);
                                g.DrawString(st.Artist ?? "", fa, br2, new RectangleF(tx, pr.Y + 29 * S, tw, 16 * S), sf);
                            }
                            DrawWave(g, new RectangleF(pr.Right - 36 * S, pr.Y + 16 * S, 24 * S, 24 * S), accent, peak);
                        }
                        else
                        {
                            // ---- Full hover expanded
                            float cs = 44 * S;
                            var cr = new RectangleF(pr.X + 14 * S, pr.Y + 12 * S, cs, cs);
                            DrawCover(g, cr, 9 * S);

                            float tx = cr.Right + 12 * S, tw = pr.Right - tx - 46 * S;
                            using (var ft = new Font("Segoe UI Semibold", 10f))
                            using (var fa = new Font("Segoe UI", 8.5f))
                            using (var br1 = new SolidBrush(Color.White))
                            using (var br2 = new SolidBrush(Color.FromArgb(185, 185, 200)))
                            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                            {
                                g.DrawString(string.IsNullOrEmpty(st.Title) ? "Юу ч тоглоогүй" : st.Title, ft, br1, new RectangleF(tx, pr.Y + 13 * S, tw, 20 * S), sf);
                                g.DrawString(string.IsNullOrEmpty(st.Artist) ? "SpotMini" : st.Artist, fa, br2, new RectangleF(tx, pr.Y + 34 * S, tw, 18 * S), sf);
                            }

                            // Interactive Progress bar + timestamps
                            var tr = SeekTrackRect;
                            bool seekActive = hoverBtn == Btn.Seek || draggingSeek;
                            float bh = seekActive ? 6 * S : 4 * S;
                            float by = tr.Y + (tr.Height - bh) / 2f;
                            double ratio = draggingSeek ? dragRatio : st.Progress;

                            using (var pBg = Theme.RR(new RectangleF(tr.X, by, tr.Width, bh), bh / 2f))
                            using (var brBg = new SolidBrush(Color.FromArgb(52, 255, 255, 255)))
                                g.FillPath(brBg, pBg);
                            float pw = (float)(tr.Width * ratio);
                            if (pw > 1)
                                using (var pFg = Theme.RR(new RectangleF(tr.X, by, pw, bh), bh / 2f))
                                using (var brFg = new SolidBrush(seekActive ? Theme.Accent : accent))
                                    g.FillPath(brFg, pFg);

                            // Scrub knob on hover / drag
                            if (seekActive)
                            {
                                float kr = 5.5f * S;
                                float kx = tr.X + pw;
                                float ky = tr.Y + tr.Height / 2f;
                                using (var brK = new SolidBrush(Color.White))
                                    g.FillEllipse(brK, kx - kr, ky - kr, kr * 2, kr * 2);
                            }

                            // Timestamps on left & right of seek bar
                            string posTxt = draggingSeek ? FormatPreviewSec(st.Dur, dragRatio) : (st.Pos ?? "0:00");
                            string durTxt = string.IsNullOrEmpty(st.Dur) ? "0:00" : st.Dur;
                            using (var fTime = new Font("Segoe UI", 7.5f))
                            using (var brT = new SolidBrush(Color.FromArgb(175, 255, 255, 255)))
                            using (var sfL = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                            using (var sfR = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                            {
                                g.DrawString(posTxt, fTime, brT, new RectangleF(pr.X + 6 * S, tr.Y - 6 * S, 36 * S, 16 * S), sfL);
                                g.DrawString(durTxt, fTime, brT, new RectangleF(tr.Right + 6 * S, tr.Y - 6 * S, 36 * S, 16 * S), sfR);
                            }

                            // Buttons
                            DrawBtn(g, Btn.Prev, "\uE892", 9.5f, false);
                            DrawBtn(g, Btn.Play, st.Playing ? "\uE769" : "\uE768", 10.5f, true);
                            DrawBtn(g, Btn.Next, "\uE893", 9.5f, false);
                            DrawLikeBtn(g);
                            DrawBtn(g, Btn.Open, "\uE740", 7.5f, false);
                        }

                        g.Restore(clip);
                    }
                }
                LayeredUtil.ApplyBitmap(Handle, bmp, Location);
            }
        }

        void DrawCover(Graphics g, RectangleF r, float rad)
        {
            using (var p = Theme.RR(r, rad))
            {
                if (CoverCache.CurrentCover != null)
                {
                    var s0 = g.Save(); g.SetClip(p);
                    g.DrawImage(CoverCache.CurrentCover, r);
                    g.Restore(s0);
                }
                else
                {
                    Theme.DrawLogo(g, r, m.Bars);
                }
            }
        }

        void DrawWave(Graphics g, RectangleF r, Color accent, float peak)
        {
            int n = 4;
            float gap = 2.5f * S;
            float bw = (r.Width - gap * (n - 1)) / n;
            using (var br = new SolidBrush(st.Playing ? accent : Color.FromArgb(110, 110, 125)))
                for (int i = 0; i < n; i++)
                {
                    float hNorm = st.Playing
                        ? (0.22f + Math.Min(0.78f, (0.35f + peak * 0.9f) * (float)Math.Abs(Math.Sin(phase * (3.5 + i * 1.1) + i * 0.9))))
                        : 0.22f;
                    float h = Math.Max(bw, r.Height * hNorm);
                    float y = r.Y + (r.Height - h) / 2f;
                    using (var p = Theme.RR(new RectangleF(r.X + i * (bw + gap), y, bw, h), bw / 2f))
                        g.FillPath(br, p);
                }
        }

        void DrawBtn(Graphics g, Btn b, string glyph, float size, bool primary)
        {
            var r = BtnRect(b);
            if (primary)
            {
                using (var br = new SolidBrush(hoverBtn == b ? Color.White : Color.FromArgb(235, 235, 240)))
                    g.FillEllipse(br, r);
                DrawGlyphAA(g, glyph, size, r, Color.Black);
            }
            else
            {
                if (hoverBtn == b)
                    using (var br = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillEllipse(br, r);
                DrawGlyphAA(g, glyph, size, r, hoverBtn == b ? Color.White : Color.FromArgb(200, 200, 215));
            }
        }

        void DrawLikeBtn(Graphics g)
        {
            var r = BtnRect(Btn.Like);
            if (hoverBtn == Btn.Like)
                using (var br = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillEllipse(br, r);
            Color c = st.Liked ? Theme.Accent : (hoverBtn == Btn.Like ? Color.White : Color.FromArgb(185, 185, 200));
            DrawGlyphAA(g, st.Liked ? "\uEB52" : "\uEB51", 9.5f, r, c);
        }

        static void DrawGlyphAA(Graphics g, string glyph, float size, Rectangle r, Color c)
        {
            using (var f = new Font(Theme.IconFont, size))
            using (var br = new SolidBrush(c))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, f, br, r, sf);
        }

        static string FormatPreviewSec(string dur, double ratio)
        {
            if (string.IsNullOrEmpty(dur)) return "0:00";
            double total = 0;
            foreach (var part in dur.Trim().TrimStart('-').Split(':'))
            {
                int v; if (!int.TryParse(part, out v)) return "0:00";
                total = total * 60 + v;
            }
            int sec = (int)Math.Round(total * Math.Max(0, Math.Min(1, ratio)));
            return string.Format("{0}:{1:D2}", sec / 60, sec % 60);
        }

        double RatioFromX(int x)
        {
            var tr = SeekTrackRect;
            if (tr.Width <= 0) return 0;
            return Math.Max(0, Math.Min(1, (x - tr.X) / tr.Width));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (draggingSeek)
            {
                dragRatio = RatioFromX(e.X);
                Render();
                base.OnMouseMove(e);
                return;
            }
            if (PillRect.Contains(e.Location)) hovering = true;
            var h = Hit(e.Location);
            if (h != hoverBtn) { hoverBtn = h; Cursor = h == Btn.None ? Cursors.Default : Cursors.Hand; }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                downBtn = Hit(e.Location);
                if (downBtn == Btn.Seek)
                {
                    draggingSeek = true;
                    dragRatio = RatioFromX(e.X);
                    Capture = true;
                    Render();
                }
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
                m.Seek(dragRatio);
                downBtn = Btn.None;
                Render();
                base.OnMouseUp(e);
                return;
            }
            var h = Hit(e.Location);
            if (e.Button == MouseButtons.Left && h == downBtn && h != Btn.None)
            {
                switch (h)
                {
                    case Btn.Play: m.Cmd("play"); break;
                    case Btn.Next: m.Cmd("next"); break;
                    case Btn.Prev: m.Cmd("prev"); break;
                    case Btn.Like: m.Cmd("like"); st.Liked = !st.Liked; Render(); break;
                    case Btn.Open: m.ShowMain(); break;
                }
            }
            else if (e.Button == MouseButtons.Left && h == Btn.None && PillRect.Contains(e.Location) && e.Clicks == 2)
            {
                m.ShowMain();
            }
            downBtn = Btn.None;
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            m.Cmd(e.Delta > 0 ? "volup" : "voldown");
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && backBuf != null) { backBuf.Dispose(); backBuf = null; }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------ 5. Screen Edge Ambilight (click-through)
    class AmbilightForm : Form
    {
        readonly MainForm m;
        readonly float S;
        readonly Timer anim;
        Color smooth1 = Theme.Accent, smooth2 = Theme.Accent2;
        float smoothPeak;
        double phase;
        Bitmap backBuf;
        bool idleRendered;

        public AmbilightForm(MainForm m)
        {
            this.m = m; S = m.S;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;

            anim = new Timer { Interval = 45 };
            anim.Tick += (s, e) => Render();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TRANSPARENT (click-through!) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        public void SetEnabled(bool on)
        {
            if (on)
            {
                var scr = Screen.PrimaryScreen.Bounds;
                int h = (int)(16 * S);
                Size = new Size(scr.Width, h);
                Location = new Point(scr.X, scr.Bottom - h);
                if (!Visible) Show();
                anim.Start();
                Render();
            }
            else
            {
                anim.Stop();
                if (Visible) Hide();
            }
        }

        void Render()
        {
            if (!Visible || !IsHandleCreated) return;
            bool playing = m.State.Playing;
            float tgtPeak = playing ? Math.Max(0.18f, AudioEngine.PeakLevel) : 0.05f;
            if (!playing && Math.Abs(smoothPeak - tgtPeak) < 0.004f && idleRendered) return;

            phase += 0.035;
            smooth1 = CoverCache.Mix(smooth1, CoverCache.PrimaryColor, 0.08);
            smooth2 = CoverCache.Mix(smooth2, CoverCache.SecondaryColor, 0.08);
            smoothPeak += (tgtPeak - smoothPeak) * 0.2f;
            idleRendered = !playing && Math.Abs(smoothPeak - tgtPeak) < 0.004f;

            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            if (backBuf == null || backBuf.Width != w || backBuf.Height != h)
            {
                if (backBuf != null) backBuf.Dispose();
                backBuf = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            var bmp = backBuf;
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    // Horizontal flowing dual-color gradient
                    float shift = (float)(0.5 + 0.35 * Math.Sin(phase));
                    int alpha = CoverCache.Clamp(42 + smoothPeak * 155);
                    Color c1 = Color.FromArgb(alpha, smooth1);
                    Color c2 = Color.FromArgb(alpha, smooth2);
                    Color c0 = Color.FromArgb(0, smooth1);

                    // Draw vertical alpha-faded glow at bottom edge
                    for (int y = 0; y < h; y++)
                    {
                        float t = (float)y / (h - 1); // 0 at top -> 1 at bottom edge
                        float falloff = t * t * t;    // super soft exponential glow
                        int a = CoverCache.Clamp(alpha * falloff);
                        if (a < 2) continue;
                        using (var br = new LinearGradientBrush(new Rectangle(0, y, w, 1), Color.FromArgb(a, smooth1), Color.FromArgb(a, smooth2), 0f))
                        {
                            br.InterpolationColors = new ColorBlend
                            {
                                Colors = new[] { Color.FromArgb(a / 3, smooth2), Color.FromArgb(a, smooth1), Color.FromArgb(a, smooth2), Color.FromArgb(a / 3, smooth1) },
                                Positions = new[] { 0f, Math.Max(0.1f, shift - 0.25f), Math.Min(0.9f, shift + 0.25f), 1f }
                            };
                            g.FillRectangle(br, 0, y, w, 1);
                        }
                    }
                }
                LayeredUtil.ApplyBitmap(Handle, bmp, Location);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && backBuf != null) { backBuf.Dispose(); backBuf = null; }
            base.Dispose(disposing);
        }
    }
}
