using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SpotMini
{
    // Upgraded MiniPlayer supporting both Card Mode and spinning Vinyl / Turntable Mode + Vibing Pet
    class MiniPlayer : Form
    {
        enum B { None, Prev, Play, Next, Like, Mode, Zen, Expand, Close, VinylDisc, Seek }
        readonly MainForm m;
        readonly float S;
        readonly Timer vinylTimer;
        PlayerState st = new PlayerState();
        B hover = B.None, down = B.None;
        bool draggingSeek;
        double dragRatio;

        public bool VinylMode { get; private set; }

        // Vinyl physics
        float discAngle;
        float angularVel; // degrees per tick
        float armAngle;   // 0 = resting, 1 = on record
        double phase;

        public MiniPlayer(MainForm m)
        {
            this.m = m; S = m.S;
            VinylMode = Cfg.I("vinyl", 0) == 1;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ApplyModeSize();
            Text = "SpotMini";
            Icon = MainForm.AppIcon;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            LocationChanged += (s, e) => { if (Visible) { Cfg.Set("mx", Left); Cfg.Set("my", Top); } };

            vinylTimer = new Timer { Interval = 33 };
            vinylTimer.Tick += (s, e) => TickVinyl();

            CoverCache.CoverUpdated += () => { if (Visible) Invalidate(); };
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x00020000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Style(Handle, Theme.Edge); }

        void ApplyModeSize()
        {
            Size = VinylMode
                ? new Size((int)(276 * S), (int)(320 * S))
                : new Size((int)(430 * S), (int)(130 * S));
        }

        public void SetVinylMode(bool on)
        {
            if (VinylMode == on) return;
            VinylMode = on;
            Cfg.Set("vinyl", on ? 1 : 0);
            int right = Left + Width, bottom = Top + Height;
            ApplyModeSize();
            if (Visible)
            {
                Left = Math.Max(Screen.FromControl(this).WorkingArea.Left + 8, right - Width);
                Top = Math.Max(Screen.FromControl(this).WorkingArea.Top + 8, bottom - Height);
            }
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) vinylTimer.Start();
            else vinylTimer.Stop();
        }

        void TickVinyl()
        {
            if (!Visible) return;
            phase += 0.033;
            bool needRepaint = false;

            if (VinylMode)
            {
                float targetVel = st.Playing ? 2.4f : 0f;
                angularVel += (targetVel - angularVel) * (st.Playing ? 0.08f : 0.05f);
                if (Math.Abs(angularVel) < 0.01f && !st.Playing) angularVel = 0f;
                if (angularVel > 0.005f) { discAngle = (discAngle + angularVel) % 360f; needRepaint = true; }

                float targetArm = st.Playing ? 1f : 0f;
                if (Math.Abs(targetArm - armAngle) > 0.005f)
                {
                    armAngle += (targetArm - armAngle) * 0.10f;
                    needRepaint = true;
                }
            }

            if (m.PetEnabled || st.Playing) needRepaint = true;
            if (needRepaint) Invalidate();
        }

        public void Place()
        {
            var p = new Point(Cfg.I("mx", int.MinValue), Cfg.I("my", int.MinValue));
            var r = new Rectangle(p, Size);
            if (p.X == int.MinValue || !Screen.AllScreens.Any(s => s.WorkingArea.Contains(r)))
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                p = new Point(wa.Right - Width - (int)(24 * S), wa.Bottom - Height - (int)(24 * S));
            }
            Location = p;
        }

        public void SetState(PlayerState s)
        {
            st = s;
            if (Visible) Invalidate();
        }

        public void InvalidateEq() { if (Visible) Invalidate(); }

        // ---------------- layout
        float P { get { return 14 * S; } }
        RectangleF CardCoverR { get { return new RectangleF(P, P, Height - 2 * P, Height - 2 * P); } }
        RectangleF VinylDiscR
        {
            get
            {
                float d = 186 * S;
                return new RectangleF((Width - d) / 2f - 10 * S, 26 * S, d, d);
            }
        }

        Rectangle R(B b)
        {
            if (b == B.Seek) return new Rectangle(0, Height - (int)(12 * S), Width, (int)(12 * S));
            int ib = (int)(26 * S);
            if (b == B.Close) return new Rectangle(Width - (int)(8 * S) - ib, (int)(8 * S), ib, ib);
            if (b == B.Expand) return new Rectangle(Width - (int)(10 * S) - ib * 2, (int)(8 * S), ib, ib);
            if (b == B.Mode) return new Rectangle(Width - (int)(12 * S) - ib * 3, (int)(8 * S), ib, ib);
            if (b == B.Zen) return new Rectangle(Width - (int)(14 * S) - ib * 4, (int)(8 * S), ib, ib);

            if (VinylMode)
            {
                if (b == B.VinylDisc) return Rectangle.Round(VinylDiscR);
                int cx = Width / 2, cy = Height - (int)(32 * S), d = (int)(36 * S), sb = (int)(30 * S), gap = (int)(14 * S);
                if (b == B.Play) return new Rectangle(cx - d / 2, cy - d / 2, d, d);
                if (b == B.Prev) return new Rectangle(cx - d / 2 - gap - sb, cy - sb / 2, sb, sb);
                if (b == B.Next) return new Rectangle(cx + d / 2 + gap, cy - sb / 2, sb, sb);
                if (b == B.Like) return new Rectangle(Width - (int)(16 * S) - sb, cy - sb / 2, sb, sb);
            }
            else
            {
                int tx = (int)(CardCoverR.Right + 16 * S), tr = Width - (int)P;
                int cx = tx + (tr - tx) / 2, cy = (int)(Height - 40 * S), d = (int)(40 * S), sb = (int)(34 * S), gap = (int)(14 * S);
                if (b == B.Play) return new Rectangle(cx - d / 2, cy - d / 2, d, d);
                if (b == B.Prev) return new Rectangle(cx - d / 2 - gap - sb, cy - sb / 2, sb, sb);
                if (b == B.Next) return new Rectangle(cx + d / 2 + gap, cy - sb / 2, sb, sb);
                if (b == B.Like) return new Rectangle(Width - (int)(16 * S) - ib, (int)(40 * S), ib, ib);
            }
            return Rectangle.Empty;
        }

        B Hit(Point p)
        {
            foreach (B b in new[] { B.Seek, B.Play, B.Prev, B.Next, B.Like, B.Close, B.Expand, B.Mode, B.Zen })
                if (R(b).Contains(p)) return b;
            if (VinylMode)
            {
                var vr = VinylDiscR;
                float dx = p.X - (vr.X + vr.Width / 2f), dy = p.Y - (vr.Y + vr.Height / 2f);
                if (dx * dx + dy * dy <= (vr.Width / 2f) * (vr.Width / 2f)) return B.VinylDisc;
            }
            return B.None;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            var cr = ClientRectangle;
            var dark = Color.FromArgb(14, 14, 18);
            Color tint = CoverCache.PrimaryColor;
            using (var br = new LinearGradientBrush(cr, CoverCache.Mix(dark, tint, 0.56), dark, VinylMode ? 125f : 0f))
            {
                br.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { CoverCache.Mix(dark, tint, 0.60), CoverCache.Mix(dark, tint, 0.25), dark },
                    Positions = new[] { 0f, 0.45f, 1f }
                };
                g.FillRectangle(br, cr);
            }
            // top sheen
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, Width, Height / 2 + 1), Color.FromArgb(20, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillRectangle(br, 0, 0, Width, Height / 2);

            if (VinylMode) PaintVinyl(g);
            else PaintCard(g);

            // Top right utility icons
            DrawTopBtn(g, B.Zen, "\uE8D2", "Zen");
            DrawTopBtn(g, B.Mode, VinylMode ? "\uE8FD" : "\uE958", "Mode");
            DrawTopBtn(g, B.Expand, "\uE740", "Expand");
            DrawTopBtn(g, B.Close, "\uE8BB", "Close");

            // Like button
            var lr = R(B.Like);
            if (hover == B.Like) using (var br = new SolidBrush(Color.FromArgb(35, 255, 255, 255))) g.FillEllipse(br, lr);
            Theme.Glyph(g, st.Liked ? "\uEB52" : "\uEB51", 9.5f, lr, st.Liked ? Theme.Accent : (hover == B.Like ? Color.White : Color.FromArgb(180, 255, 255, 255)));

            // Interactive Progress bar along very bottom
            bool seekHot = hover == B.Seek || draggingSeek;
            float bh = seekHot ? 6 * S : 3.5f * S, by = Height - bh;
            double ratio = draggingSeek ? dragRatio : st.Progress;
            using (var br = new SolidBrush(Color.FromArgb(seekHot ? 55 : 30, 255, 255, 255))) g.FillRectangle(br, 0, by, Width, bh);
            float pw = (float)(Width * ratio);
            if (pw > 0)
                using (var br = new LinearGradientBrush(new RectangleF(0, by, Math.Max(1, pw), bh), Theme.Accent, CoverCache.Mix(Theme.Accent, Color.White, 0.25), 0f))
                    g.FillRectangle(br, 0, by, pw, bh);
            if (seekHot)
            {
                float kr = 4.5f * S;
                using (var br = new SolidBrush(Color.White))
                    g.FillEllipse(br, pw - kr, by + bh / 2f - kr, kr * 2, kr * 2);
            }
        }

        void DrawTopBtn(Graphics g, B b, string glyph, string tag)
        {
            var r = R(b);
            if (hover == b)
                using (var br = new SolidBrush(Color.FromArgb(38, 255, 255, 255))) g.FillEllipse(br, r);
            Theme.Glyph(g, glyph, 8f, r, hover == b ? Color.White : Color.FromArgb(175, 255, 255, 255));
        }

        void PaintCard(Graphics g)
        {
            var c = CardCoverR;
            using (var path = Theme.RR(c, 10 * S))
            {
                if (CoverCache.CurrentCover != null)
                {
                    var st0 = g.Save(); g.SetClip(path); g.DrawImage(CoverCache.CurrentCover, c); g.Restore(st0);
                    using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255))) g.DrawPath(pen, path);
                }
                else
                {
                    using (var br = new SolidBrush(Color.FromArgb(32, 32, 40))) g.FillPath(br, path);
                    float ls = c.Width * 0.46f;
                    Theme.DrawLogo(g, new RectangleF(c.X + (c.Width - ls) / 2, c.Y + (c.Height - ls) / 2, ls, ls), m.Bars);
                }
            }

            int tx = (int)(c.Right + 16 * S), tr = Width - (int)P;
            int textRight = R(B.Zen).Left - (int)(6 * S);

            // Vibing Pet on left of title if enabled
            int petW = 0;
            if (m.PetEnabled)
            {
                int ps = (int)(22 * S);
                petW = ps + (int)(6 * S);
                VibingPet.Draw(g, new RectangleF(tx, 16 * S, ps, ps), st.Playing, AudioEngine.PeakLevel, phase, CoverCache.PrimaryColor);
            }

            var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            string titleS = st.Title.Length > 0 ? st.Title : "Юу ч тоглоогүй байна";
            using (var ft = new Font("Segoe UI Semibold", 11f))
                TextRenderer.DrawText(g, titleS, ft, new Rectangle(tx + petW, (int)(16 * S), Math.Max(40, textRight - tx - petW), (int)(26 * S)), Color.White, flags | TextFormatFlags.VerticalCenter);
            using (var fa = new Font("Segoe UI", 9f))
                TextRenderer.DrawText(g, st.Artist.Length > 0 ? st.Artist : "Spotify", fa, new Rectangle(tx, (int)(42 * S), Math.Max(40, R(B.Like).Left - tx - (int)(6 * S)), (int)(20 * S)),
                    Color.FromArgb(200, 200, 210), flags | TextFormatFlags.VerticalCenter);

            DrawTransport(g, 11f, 12f);

            using (var fs = new Font("Segoe UI", 7.5f))
            {
                int ty = (int)(Height - 40 * S) - (int)(9 * S);
                TextRenderer.DrawText(g, st.Pos, fs, new Rectangle(tx, ty, (int)(40 * S), (int)(18 * S)), Color.FromArgb(160, 255, 255, 255), flags | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, st.Dur, fs, new Rectangle(tr - (int)(40 * S), ty, (int)(40 * S), (int)(18 * S)), Color.FromArgb(160, 255, 255, 255), flags | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            }
        }

        void PaintVinyl(Graphics g)
        {
            // Vibing Pet in top-left corner of turntable plinth
            if (m.PetEnabled)
                VibingPet.Draw(g, new RectangleF(10 * S, 8 * S, 26 * S, 26 * S), st.Playing, AudioEngine.PeakLevel, phase, CoverCache.PrimaryColor);

            var vr = VinylDiscR;
            float cx = vr.X + vr.Width / 2f, cy = vr.Y + vr.Height / 2f, r = vr.Width / 2f;

            // Soft drop shadow under vinyl
            using (var gp = new GraphicsPath())
            {
                var sr = RectangleF.Inflate(vr, 6 * S, 6 * S); sr.Offset(0, 4 * S);
                gp.AddEllipse(sr);
                using (var pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(150, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } })
                    g.FillEllipse(pg, sr);
            }

            // Spinning vinyl disc
            var state = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(discAngle);

            // Base black vinyl
            using (var br = new SolidBrush(Color.FromArgb(18, 18, 22)))
                g.FillEllipse(br, -r, -r, r * 2, r * 2);

            // Subtle concentric grooves
            using (var pen = new Pen(Color.FromArgb(24, 255, 255, 255), 0.9f))
                for (float gr = r * 0.44f; gr < r * 0.95f; gr += 4.5f * S)
                    g.DrawEllipse(pen, -gr, -gr, gr * 2, gr * 2);

            // Diagonal specular sheen (spins slightly with micro-texture)
            using (var sheen = new LinearGradientBrush(new RectangleF(-r, -r, r * 2, r * 2),
                Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 42f))
            {
                sheen.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(22, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                    Positions = new[] { 0f, 0.36f, 0.50f, 0.64f, 1f }
                };
                g.FillEllipse(sheen, -r, -r, r * 2, r * 2);
            }

            // Outer rim highlight
            using (var pen = new Pen(Color.FromArgb(hover == B.VinylDisc ? 85 : 42, 255, 255, 255), 1.2f))
                g.DrawEllipse(pen, -r + 0.5f, -r + 0.5f, r * 2 - 1, r * 2 - 1);

            // Center album art label
            float lr = r * 0.40f;
            var labR = new RectangleF(-lr, -lr, lr * 2, lr * 2);
            using (var cp = new GraphicsPath())
            {
                cp.AddEllipse(labR);
                if (CoverCache.CurrentCover != null)
                {
                    var sc = g.Save(); g.SetClip(cp);
                    g.DrawImage(CoverCache.CurrentCover, labR);
                    g.Restore(sc);
                }
                else
                {
                    using (var br = new SolidBrush(CoverCache.PrimaryColor)) g.FillPath(br, cp);
                }
                using (var pen = new Pen(Color.FromArgb(140, 0, 0, 0), 1.5f)) g.DrawEllipse(pen, labR);
            }

            // Center spindle hole
            float sp = 5.5f * S;
            using (var br = new SolidBrush(Color.FromArgb(20, 20, 24))) g.FillEllipse(br, -sp, -sp, sp * 2, sp * 2);
            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1f)) g.DrawEllipse(pen, -sp, -sp, sp * 2, sp * 2);

            g.Restore(state);

            // Animated Tonearm (pivots from top-right of turntable)
            float px = Width - 34 * S, py = 54 * S;
            float pivotDeg = -6f + armAngle * 25f; // -6 deg resting -> +19 deg on vinyl
            var armSt = g.Save();
            g.TranslateTransform(px, py);
            g.RotateTransform(pivotDeg);
            // Arm tube
            using (var armPen = new Pen(Color.FromArgb(210, 210, 220), 3.2f * S) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(armPen, 0, 0, 0, 82 * S);
                g.DrawLine(armPen, 0, 82 * S, -14 * S, 98 * S);
            }
            // Headshell / needle cartridge
            using (var br = new SolidBrush(Color.FromArgb(235, 235, 242)))
                g.FillRectangle(br, -19 * S, 94 * S, 9 * S, 13 * S);
            using (var br = new SolidBrush(Theme.Accent))
                g.FillEllipse(br, -16 * S, 105 * S, 3.5f * S, 3.5f * S);
            g.Restore(armSt);
            // Pivot base
            using (var br = new SolidBrush(Color.FromArgb(62, 62, 72))) g.FillEllipse(br, px - 10 * S, py - 10 * S, 20 * S, 20 * S);
            using (var br = new SolidBrush(Color.FromArgb(190, 190, 202))) g.FillEllipse(br, px - 5 * S, py - 5 * S, 10 * S, 10 * S);

            // Track Title & Artist
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
            string titleS = st.Title.Length > 0 ? st.Title : "Юу ч тоглоогүй";
            using (var ft = new Font("Segoe UI Semibold", 10.5f))
                TextRenderer.DrawText(g, titleS, ft, new Rectangle((int)(14 * S), (int)(224 * S), Width - (int)(28 * S), (int)(22 * S)), Color.White, flags);
            using (var fa = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(g, st.Artist.Length > 0 ? st.Artist : "Пянз дээр дарж тоглуулна уу", fa, new Rectangle((int)(14 * S), (int)(246 * S), Width - (int)(28 * S), (int)(18 * S)), Color.FromArgb(190, 190, 205), flags);

            DrawTransport(g, 10f, 11f);
        }

        void DrawTransport(Graphics g, float smallSz, float playSz)
        {
            foreach (var b in new[] { B.Prev, B.Next })
            {
                var r = R(b);
                if (hover == b) using (var br = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillEllipse(br, r);
                Theme.Glyph(g, b == B.Prev ? "\uE892" : "\uE893", smallSz, r, hover == b ? Color.White : Color.FromArgb(215, 215, 225));
            }
            var pr = R(B.Play);
            if (hover == B.Play) pr.Inflate((int)(1.5 * S), (int)(1.5 * S));
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, pr);
            var gr = pr; if (!st.Playing) gr.Offset((int)(1 * S), 0);
            Theme.Glyph(g, st.Playing ? "\uE769" : "\uE768", playSz, gr, Color.Black);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (draggingSeek)
            {
                dragRatio = Math.Max(0, Math.Min(1, (double)e.X / Math.Max(1, Width)));
                Invalidate();
                base.OnMouseMove(e);
                return;
            }
            var h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h == B.None ? Cursors.Default : Cursors.Hand;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = B.None; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            down = Hit(e.Location);
            if (down == B.Seek)
            {
                draggingSeek = true;
                dragRatio = Math.Max(0, Math.Min(1, (double)e.X / Math.Max(1, Width)));
                Capture = true;
                Invalidate();
                return;
            }
            if (down == B.None)
            {
                if (e.Clicks == 2) { m.ShowMain(); return; }
                Native.Dragging(Handle, Native.HTCAPTION);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (draggingSeek)
            {
                draggingSeek = false;
                Capture = false;
                dragRatio = Math.Max(0, Math.Min(1, (double)e.X / Math.Max(1, Width)));
                m.Seek(dragRatio);
                down = B.None;
                Invalidate();
                return;
            }
            var h = Hit(e.Location);
            if (e.Button == MouseButtons.Left && h == down)
            {
                switch (h)
                {
                    case B.Play:
                    case B.VinylDisc: m.Cmd("play"); st.Playing = !st.Playing; Invalidate(); break;
                    case B.Next: m.Cmd("next"); break;
                    case B.Prev: m.Cmd("prev"); break;
                    case B.Like: m.Cmd("like"); st.Liked = !st.Liked; Invalidate(); break;
                    case B.Mode: SetVinylMode(!VinylMode); break;
                    case B.Zen: m.ShowZen(); break;
                    case B.Expand: m.ShowMain(); break;
                    case B.Close: m.HideToTray(); break;
                }
            }
            down = B.None;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; m.HideToTray(); return; }
            base.OnFormClosing(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            m.Cmd(e.Delta > 0 ? "volup" : "voldown");
        }
    }
}
