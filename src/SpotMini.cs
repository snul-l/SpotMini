// SpotMini - a lightweight, creative desktop shell around the Spotify Web Player.
// Works with Free and Premium accounts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SpotMini
{
    static class Program
    {
        public static int ShowMsg;

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--make-icon") { Ico.Write(args[1]); return; }

            Native.SetProcessDPIAware();
            ShowMsg = Native.RegisterWindowMessage("SpotMini_ShowMain_v1");
            bool created;
            using (var mtx = new Mutex(true, "SpotMini_SingleInstance_v1", out created))
            {
                if (!created) { Native.PostMessage((IntPtr)0xFFFF, ShowMsg, IntPtr.Zero, IntPtr.Zero); return; }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }

    // ------------------------------------------------------------------ helpers
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        public const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2, HTTOP = 12, WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_NOREPEAT = 0x4000;

        public static void Dragging(IntPtr h, int ht)
        {
            ReleaseCapture();
            SendMessage(h, WM_NCLBUTTONDOWN, (IntPtr)ht, IntPtr.Zero);
        }

        public static void Style(IntPtr h, Color border)
        {
            try
            {
                int one = 1; DwmSetWindowAttribute(h, 20, ref one, 4);          // dark mode
                int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);      // rounded corners (Win11)
                SetBorder(h, border);
            }
            catch { }
        }

        public static void SetBorder(IntPtr h, Color border)
        {
            try
            {
                int c = border.R | (border.G << 8) | (border.B << 16);
                DwmSetWindowAttribute(h, 34, ref c, 4);
            }
            catch { }
        }
    }

    static class Theme
    {
        public static readonly Color Bg = Color.Black;
        public static readonly Color Text = Color.FromArgb(240, 240, 244);
        public static readonly Color Sub = Color.FromArgb(150, 150, 162);
        public static readonly Color Accent = Color.FromArgb(30, 215, 96);
        public static readonly Color Accent2 = Color.FromArgb(14, 150, 128);
        public static readonly Color Hover = Color.FromArgb(34, 34, 40);
        public static readonly Color Edge = Color.FromArgb(44, 44, 52);
        public static readonly string IconFont;

        static Theme()
        {
            using (var fc = new InstalledFontCollection())
                IconFont = fc.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        }

        public static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static readonly float[] RestBars = { 0.5f, 0.95f, 0.7f };

        public static void DrawLogo(Graphics g, RectangleF r, float[] bars)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RR(r, r.Width * 0.30f))
            using (var br = new LinearGradientBrush(r, Accent, Accent2, 50f))
                g.FillPath(br, path);
            using (var path = RR(new RectangleF(r.X, r.Y, r.Width, r.Height * 0.5f), r.Width * 0.30f))
            using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, r.Height * 0.5f + 1),
                   Color.FromArgb(55, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(br, path);

            float bw = r.Width * 0.14f, gap = r.Width * 0.085f, total = bw * 3 + gap * 2;
            float x0 = r.X + (r.Width - total) / 2, bottom = r.Bottom - r.Height * 0.24f, maxH = r.Height * 0.52f;
            using (var white = new SolidBrush(Color.White))
                for (int i = 0; i < 3; i++)
                {
                    float h = Math.Max(bw, maxH * bars[i]);
                    using (var p = RR(new RectangleF(x0 + i * (bw + gap), bottom - h, bw, h), bw / 2))
                        g.FillPath(white, p);
                }
        }

        public static void Glyph(Graphics g, string glyph, float size, Rectangle r, Color c)
        {
            using (var f = new Font(IconFont, size))
                TextRenderer.DrawText(g, glyph, f, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    static class Cfg
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotMini");
        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }
        static readonly Dictionary<string, string> D = new Dictionary<string, string>();

        public static void Load()
        {
            try { foreach (var l in File.ReadAllLines(FilePath)) { int i = l.IndexOf('='); if (i > 0) D[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } }
            catch { }
        }
        public static void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllLines(FilePath, D.Select(k => k.Key + "=" + k.Value)); } catch { }
        }
        public static int I(string k, int d) { string v; int r; return D.TryGetValue(k, out v) && int.TryParse(v, out r) ? r : d; }
        public static string S(string k, string d) { string v; return D.TryGetValue(k, out v) ? v : d; }
        public static void Set(string k, object v) { D[k] = Convert.ToString(v); }
    }

    class PlayerState
    {
        public string Title = "", Artist = "", Cover = "", Pos = "", Dur = "";
        public bool Playing, Liked;
        public double Progress { get { double d = Secs(Dur); return d > 0 ? Math.Min(1, Secs(Pos) / d) : 0; } }

        static double Secs(string t)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            double s = 0;
            foreach (var part in t.Trim().TrimStart('-').Split(':')) { int v; if (!int.TryParse(part, out v)) return 0; s = s * 60 + v; }
            return s;
        }
    }

    // ------------------------------------------------------------------ main window
    class MainForm : Form
    {
        const string DefaultArgs =
            "--renderer-process-limit=1 --process-per-site --enable-low-end-device-mode --disable-site-isolation-trials " +
            "--disable-gpu --disable-gpu-compositing --in-process-gpu --enable-features=NetworkServiceInProcess2 " +
            "--disable-features=Translate,msSmartScreenProtection,AutofillServerCommunication,MediaRouter," +
            "OptimizationHints,SpareRendererForSitePerProcess,msEdgeShoppingUI,msWebOOUI,msPdfOOUI,BackForwardCache," +
            "IsolateOrigins,site-per-process,AudioServiceOutOfProcess --autoplay-policy=no-user-gesture-required";

        public readonly float S;
        readonly int Pd;
        readonly WebView2 web;
        readonly TitleBar title;
        readonly Splash splash;
        readonly MiniPlayer mini;
        readonly DynamicIslandForm island;
        readonly AmbilightForm ambilight;
        readonly ZenLyricsForm zen;
        readonly WrappedForm wrapped;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer anim;
        readonly System.Windows.Forms.Timer statTimer;
        CoreWebView2Environment env;
        readonly TaskCompletionSource<CoreWebView2Environment> envTcs = new TaskCompletionSource<CoreWebView2Environment>();
        OfflinePlayerForm offline;

        public PlayerState State = new PlayerState();
        public readonly float[] Bars = (float[])Theme.RestBars.Clone();
        public static Icon AppIcon;
        public double Phase;
        public Task<CoreWebView2Environment> EnvReady { get { return envTcs.Task; } }
        public WebView2 Web { get { return web; } }
        public bool OfflineVisible { get { return offline != null && !offline.IsDisposed && offline.Visible; } }

        // Feature toggles & Sleep Timer
        public bool IslandEnabled { get; private set; }
        public bool AmbilightEnabled { get; private set; }
        public bool PetEnabled { get; private set; }
        public DateTime SleepUntil = DateTime.MinValue;
        public bool SleepEndOfTrack;
        string sleepTrackKey = "";

        public string SleepBadge
        {
            get
            {
                if (SleepEndOfTrack) return "🌙 End";
                if (SleepUntil > DateTime.UtcNow)
                {
                    var rem = SleepUntil - DateTime.UtcNow;
                    return string.Format("🌙 {0}:{1:D2}", (int)rem.TotalMinutes, rem.Seconds);
                }
                return "";
            }
        }

        bool firstLoad = true, trayTipShown;

        public MainForm()
        {
            Cfg.Load();
            StatsTracker.Load();
            OfflineManager.Load();

            IslandEnabled = Cfg.I("island", 1) == 1;
            AmbilightEnabled = Cfg.I("ambilight", 1) == 1;
            PetEnabled = Cfg.I("pet", 1) == 1;
            AudioEngine.DuckingEnabled = Cfg.I("ducking", 1) == 1;
            AdBlock.Enabled = Cfg.I("adblock", 1) == 1;

            using (var g = CreateGraphics()) S = g.DpiX / 96f;
            Pd = (int)Math.Round(4 * S);
            try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Text = "SpotMini";
            Icon = AppIcon;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            Padding = new Padding(Pd);
            MinimumSize = new Size((int)(560 * S), (int)(420 * S));
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;

            var b = new Rectangle(Cfg.I("x", -1), Cfg.I("y", -1), Cfg.I("w", (int)(1180 * S)), Cfg.I("h", (int)(760 * S)));
            if (b.X == -1 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(b)))
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                b.Width = Math.Min(b.Width, wa.Width - 40); b.Height = Math.Min(b.Height, wa.Height - 40);
                b.X = wa.X + (wa.Width - b.Width) / 2; b.Y = wa.Y + (wa.Height - b.Height) / 2;
            }
            Bounds = b;
            TopMost = Cfg.I("top", 0) == 1;

            splash = new Splash(this) { Dock = DockStyle.Fill };
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Bg };
            title = new TitleBar(this) { Dock = DockStyle.Top };
            Controls.Add(splash);
            Controls.Add(web);
            Controls.Add(title);

            mini = new MiniPlayer(this);
            island = new DynamicIslandForm(this);
            ambilight = new AmbilightForm(this);
            zen = new ZenLyricsForm(this);
            wrapped = new WrappedForm(this);
            offline = new OfflinePlayerForm(this);

            CoverCache.CoverUpdated += () =>
            {
                if (IsHandleCreated) Native.SetBorder(Handle, CoverCache.Mix(Theme.Edge, CoverCache.PrimaryColor, 0.55));
            };

            AdBlock.Changed += () => { if (Visible) title.Invalidate(); };
            AdBlock.OnAdBlocked += () => island.ShowToast("🛡 Зар блоклогдлоо");
            OfflineManager.Changed += () => { try { if (IsHandleCreated) title.Invalidate(); } catch { } };

            tray = new NotifyIcon { Icon = AppIcon ?? SystemIcons.Application, Text = "SpotMini", Visible = true, ContextMenuStrip = BuildMenu(true) };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (Visible && WindowState != FormWindowState.Minimized) Hide(); else ShowMain(); } };

            anim = new System.Windows.Forms.Timer { Interval = 65 };
            anim.Tick += (s, e) => AnimTick();
            anim.Start();

            statTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            statTimer.Tick += (s, e) =>
            {
                StatsTracker.RecordSecond(State);
                CheckSleepTimer();
            };
            statTimer.Start();

            Shown += (s, e) =>
            {
                if (Cfg.I("max", 0) == 1) ToggleMax();
                island.SetEnabled(IslandEnabled);
                ambilight.SetEnabled(AmbilightEnabled);
            };
            InitWeb();
        }

        public ContextMenuStrip BuildMenu(bool includeQuit)
        {
            var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), ForeColor = Theme.Text, ShowImageMargin = false };
            menu.Font = new Font("Segoe UI", 9.5f);

            Action<string, Action> add = (txt, fn) => { var it = menu.Items.Add(txt, null, (s, e) => fn()); it.ForeColor = Theme.Text; it.Padding = new Padding(4, 3, 12, 3); };
            Action<string, Func<bool>, Action> addToggle = (txt, get, fn) =>
            {
                var it = (ToolStripMenuItem)menu.Items.Add(txt);
                it.ForeColor = Theme.Text;
                it.Padding = new Padding(4, 3, 12, 3);
                it.Click += (s, e) => fn();
                menu.Opening += (s, e) => { it.Text = (get() ? "✓  " : "     ") + txt; };
            };

            if (includeQuit)
            {
                add("Нээх", ShowMain);
                add("Mini Player (Ctrl+M)", ShowMini);
                add("Zen Lyrics (Ctrl+L)", ShowZen);
                add("Mini Wrapped (Ctrl+W)", ShowWrapped);
                menu.Items.Add(new ToolStripSeparator());
            }

            addToggle("Dynamic Island", () => IslandEnabled, () => SetIsland(!IslandEnabled));
            addToggle("Vinyl / Пянз горим", () => mini.VinylMode, () => { mini.SetVinylMode(!mini.VinylMode); });
            addToggle("Smart Auto-Ducking", () => AudioEngine.DuckingEnabled, () => SetDucking(!AudioEngine.DuckingEnabled));
            addToggle("Screen Ambilight", () => AmbilightEnabled, () => SetAmbilight(!AmbilightEnabled));
            addToggle("Vibing Cat дүрс", () => PetEnabled, () => SetPet(!PetEnabled));
            addToggle("🛡 Зар блоклогч (Ad Blocker)", () => AdBlock.Enabled, () => SetAdBlock(!AdBlock.Enabled));
            menu.Items.Add(new ToolStripSeparator());
            add("⬇ Одоогийн дууг татах / цуцлах (Ctrl+D)", ToggleDownload);
            add("🎵 Offline сан (Ctrl+O)", ShowOffline);
            menu.Items.Add(new ToolStripSeparator());

            // Sleep Timer submenu
            var sleepSub = new ToolStripMenuItem("🌙  Унтах цаг (Sleep Timer)") { ForeColor = Theme.Text, Padding = new Padding(4, 3, 12, 3) };
            Action<string, Action> addSleep = (t, fn) => { var it = sleepSub.DropDownItems.Add(t, null, (s, e) => fn()); it.ForeColor = Theme.Text; };
            addSleep("15 минут", () => SetSleepMinutes(15));
            addSleep("30 минут", () => SetSleepMinutes(30));
            addSleep("45 минут", () => SetSleepMinutes(45));
            addSleep("60 минут", () => SetSleepMinutes(60));
            addSleep("Энэ дуу дуусахаар", SetSleepEndOfTrack);
            sleepSub.DropDownItems.Add(new ToolStripSeparator());
            addSleep("Цуцлах (Off)", CancelSleepTimer);
            menu.Items.Add(sleepSub);

            if (includeQuit)
            {
                menu.Items.Add(new ToolStripSeparator());
                add("Тоглуулах / Зогсоох", () => Cmd("play"));
                add("Дараагийн дуу", () => Cmd("next"));
                add("Өмнөх дуу", () => Cmd("prev"));
                menu.Items.Add(new ToolStripSeparator());
                add("Гарах", Quit);
            }
            return menu;
        }

        public void SetIsland(bool on) { IslandEnabled = on; Cfg.Set("island", on ? 1 : 0); island.SetEnabled(on); }
        public void SetAmbilight(bool on) { AmbilightEnabled = on; Cfg.Set("ambilight", on ? 1 : 0); ambilight.SetEnabled(on); }
        public void SetPet(bool on) { PetEnabled = on; Cfg.Set("pet", on ? 1 : 0); title.Invalidate(); mini.Invalidate(); }
        public void SetDucking(bool on) { AudioEngine.DuckingEnabled = on; Cfg.Set("ducking", on ? 1 : 0); title.Invalidate(); }

        public void SetAdBlock(bool on)
        {
            AdBlock.Enabled = on;
            Cfg.Set("adblock", on ? 1 : 0);
            AdBlock.Apply(web.CoreWebView2);
            title.Invalidate();
            island.ShowToast(on ? "🛡 Зар блоклогч асаалттай" : "🛡 Зар блоклогч унтарсан");
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x00020000; // WS_MINIMIZEBOX
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        public void SetSleepMinutes(int mins)
        {
            SleepEndOfTrack = false;
            SleepUntil = DateTime.UtcNow.AddMinutes(mins);
            title.Invalidate();
            island.ShowToast("🌙 " + mins + " минутын дараа зогсоно");
        }

        public void SetSleepEndOfTrack()
        {
            SleepUntil = DateTime.MinValue;
            SleepEndOfTrack = true;
            sleepTrackKey = (State.Title ?? "") + "|" + (State.Artist ?? "");
            title.Invalidate();
            island.ShowToast("🌙 Энэ дуу дуусахаар зогсоно");
        }

        public void CancelSleepTimer()
        {
            SleepUntil = DateTime.MinValue;
            SleepEndOfTrack = false;
            title.Invalidate();
            island.ShowToast("🌙 Унтах цаг цуцлагдлаа");
        }

        void CheckSleepTimer()
        {
            if (SleepUntil != DateTime.MinValue)
            {
                if (DateTime.UtcNow >= SleepUntil)
                {
                    SleepUntil = DateTime.MinValue;
                    if (State.Playing) Cmd("play");
                    island.ShowToast("🌙 Сайхан амраарай!");
                }
                if (Visible) title.Invalidate();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.Style(Handle, Theme.Edge);
            uint mod = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            Native.RegisterHotKey(Handle, 1, mod, (uint)Keys.Space);
            Native.RegisterHotKey(Handle, 2, mod, (uint)Keys.Right);
            Native.RegisterHotKey(Handle, 3, mod, (uint)Keys.Left);
            Native.RegisterHotKey(Handle, 4, mod, (uint)Keys.Up);
            Native.RegisterHotKey(Handle, 5, mod, (uint)Keys.Down);
            Native.RegisterHotKey(Handle, 6, mod, (uint)Keys.M);
            Native.RegisterHotKey(Handle, 7, mod, (uint)Keys.L);
            Native.RegisterHotKey(Handle, 8, mod, (uint)Keys.H);
            Native.RegisterHotKey(Handle, 9, mod, (uint)Keys.D);
            Native.RegisterHotKey(Handle, 10, mod, (uint)Keys.O);
        }

        // ---------------- WebView2
        async void InitWeb()
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                string args = Cfg.S("args", DefaultArgs);
                if (args.IndexOf("--autoplay-policy=", StringComparison.OrdinalIgnoreCase) < 0)
                    args += " --autoplay-policy=no-user-gesture-required";
                var opts = new CoreWebView2EnvironmentOptions(args);
                env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Cfg.Dir, "WebView"), opts);
                envTcs.TrySetResult(env);
                await web.EnsureCoreWebView2Async(env);
                var c = web.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled = false;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.AreDevToolsEnabled = Cfg.I("devtools", 0) == 1;
                c.Settings.IsGeneralAutofillEnabled = false;
                c.Settings.IsPasswordAutosaveEnabled = false;
                c.Settings.AreBrowserAcceleratorKeysEnabled = false;

                // 3-arg overload with SourceKinds.All: the deprecated 2-arg filter misses
                // requests issued through the page's service worker (Spotify registers one).
                foreach (var f in AdBlock.Filters)
                    c.AddWebResourceRequestedFilter(f, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                c.WebResourceRequested += OnWebResourceRequested;

                await c.AddScriptToExecuteOnDocumentCreatedAsync(Inject.Js);
                await c.AddScriptToExecuteOnDocumentCreatedAsync(AdBlock.Js);
                await c.AddScriptToExecuteOnDocumentCreatedAsync(OfflineManager.Js);
                AdBlock.Apply(c);
                c.WebMessageReceived += OnWebMessage;
                c.NavigationStarting += (s, e) => OfflineManager.AbortCapture(this, "Хуудас дахин ачаалагдлаа");
                c.NewWindowRequested += OnNewWindow;
                c.NavigationCompleted += (s, e) =>
                {
                    if (firstLoad) { firstLoad = false; splash.Visible = false; }
                    EnsureInjected();
                };
                c.DOMContentLoaded += (s, e) => EnsureInjected();
                c.ProcessFailed += (s, e) => { try { c.Reload(); } catch { } };
                web.KeyDown += (s, e) => HandleKey(e.KeyData);
                c.Navigate("https://open.spotify.com/");
            }
            catch (Exception ex)
            {
                envTcs.TrySetException(ex);
                splash.Error = "WebView2 эхлүүлж чадсангүй: " + ex.Message;
            }
        }

        void EnsureInjected()
        {
            try { web.CoreWebView2.ExecuteScriptAsync(Inject.Js); } catch { }
            AdBlock.Apply(web.CoreWebView2);
            try { web.CoreWebView2.ExecuteScriptAsync(OfflineManager.Js); } catch { }
        }

        // Network layer of the ad blocker. A refused request is indistinguishable from a
        // dead ad server, so the player simply has no ad to schedule.
        void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (!AdBlock.Enabled || env == null) return;
            if (!AdBlock.IsBlocked(e.Request.Uri)) return;
            try
            {
                e.Response = env.CreateWebResourceResponse(new MemoryStream(new byte[0]), 403, "Blocked", "Content-Type: text/plain");
                AdBlock.NoteNetwork();
            }
            catch { }
        }

        static bool IsAuth(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return url == "about:blank";
            string h = u.Host.ToLowerInvariant();
            string[] ok = { "spotify.com", "google.com", "facebook.com", "apple.com", "spotifycdn.com", "scdn.co" };
            return ok.Any(d => h == d || h.EndsWith("." + d));
        }

        async void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            string url = e.Uri;
            if (!IsAuth(url))
            {
                e.Handled = true;
                if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                return;
            }
            var def = e.GetDeferral();
            try
            {
                var pf = new Form
                {
                    Text = "SpotMini — нэвтрэх", Icon = AppIcon, BackColor = Theme.Bg, StartPosition = FormStartPosition.CenterParent,
                    Size = new Size((int)(520 * S), (int)(720 * S))
                };
                pf.HandleCreated += (s, a) => Native.Style(pf.Handle, Theme.Edge);
                var pw = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Bg };
                pf.Controls.Add(pw);
                pf.Show(this);
                await pw.EnsureCoreWebView2Async(env);
                pw.CoreWebView2.WindowCloseRequested += (s, a) => pf.Close();
                e.NewWindow = pw.CoreWebView2;
                e.Handled = true;
            }
            catch { }
            finally { def.Complete(); }
        }

        void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(e.TryGetWebMessageAsString());
                object type;
                if (d.TryGetValue("type", out type) && Convert.ToString(type) == "adblock")
                {
                    object br, ac;
                    int breaks = d.TryGetValue("breaks", out br) ? Convert.ToInt32(br) : 0;
                    bool active = d.TryGetValue("active", out ac) && Convert.ToString(ac) == "True";
                    AdBlock.SetStats(breaks, active);
                    return;
                }
                if (d.TryGetValue("type", out type) && Convert.ToString(type) == "offline")
                {
                    OfflineManager.HandlePageMessage(this, d);
                    return;
                }
                Func<string, string> g = k => { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; };
                bool wasPlaying = State.Playing;
                var st = new PlayerState
                {
                    Title = g("title"), Artist = g("artist"), Cover = g("cover"), Pos = g("pos"), Dur = g("dur"),
                    Playing = g("playing") == "True",
                    Liked = g("liked") == "True"
                };
                string newKey = (st.Title ?? "") + "|" + (st.Artist ?? "");
                if (SleepEndOfTrack && !string.IsNullOrEmpty(sleepTrackKey) && newKey != sleepTrackKey && !string.IsNullOrEmpty(st.Title))
                {
                    SleepEndOfTrack = false;
                    if (st.Playing) Cmd("play");
                    island.ShowToast("🌙 Сайхан амраарай!");
                }
                State = st;
                if (!wasPlaying && st.Playing && OfflineVisible) offline.PauseForMain();
                CoverCache.Load(st.Cover);

                string np = st.Title.Length > 0 ? st.Title + (st.Artist.Length > 0 ? "  ·  " + st.Artist : "") : "";
                Text = np.Length > 0 ? np + " — SpotMini" : "SpotMini";
                tray.Text = Trunc(np.Length > 0 ? np : "SpotMini", 63);
                title.NowPlaying = np;
                title.Invalidate();
                mini.SetState(st);
                island.SetState(st);
                zen.SetState(st);
            }
            catch { }
        }

        static string Trunc(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        void AnimTick()
        {
            Phase += 0.065;
            AudioEngine.Tick();
            float peak = AudioEngine.PeakLevel;

            if (State.Playing)
            {
                float boost = Math.Max(0.25f, peak * 1.35f);
                Bars[0] = Math.Min(1f, 0.25f + boost * (float)Math.Abs(Math.Sin(Phase * 5.3 + 0.2)));
                Bars[1] = Math.Min(1f, 0.25f + boost * (float)Math.Abs(Math.Sin(Phase * 3.7 + 1.3)));
                Bars[2] = Math.Min(1f, 0.25f + boost * (float)Math.Abs(Math.Sin(Phase * 4.6 + 2.1)));
            }
            else
            {
                Array.Copy(Theme.RestBars, Bars, 3);
            }

            if (Visible && WindowState != FormWindowState.Minimized && (State.Playing || PetEnabled))
                title.InvalidateAnimated();
            if (OfflineManager.ShouldAnimateTitle) title.Invalidate();
        }

        public void ToggleDownload() { OfflineManager.ToggleDownload(this); }

        public void ShowOffline()
        {
            try { if (offline != null && !offline.IsDisposed) offline.ShowLibrary(); } catch { }
        }

        public void PauseMainForOffline()
        {
            if (web.CoreWebView2 == null) return;
            try { web.CoreWebView2.ExecuteScriptAsync("window.__sm&&window.__sm.pause()"); } catch { }
        }

        public void BenchNotice(string text, bool error)
        {
            try { if (IslandEnabled) island.ShowToast(text); } catch { }
            try { if (IsHandleCreated) title.Invalidate(); } catch { }
        }

        public void InvalidateTitle()
        {
            try { if (title != null && title.IsHandleCreated) title.Invalidate(); } catch { }
        }

        public void AfterOfflineChanged()
        {
            try { if (offline != null && !offline.IsDisposed) offline.PushLibrary(); } catch { }
            InvalidateTitle();
        }

        public void Cmd(string c)
        {
            if (web.CoreWebView2 == null) return;
            try { web.CoreWebView2.ExecuteScriptAsync("window.__sm&&window.__sm.cmd('" + c + "')"); } catch { }
        }

        public void Seek(double ratio)
        {
            if (web.CoreWebView2 == null) return;
            ratio = Math.Max(0, Math.Min(1, ratio));
            try
            {
                string r = ratio.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);
                web.CoreWebView2.ExecuteScriptAsync("window.__sm&&window.__sm.seek(" + r + ")");
            }
            catch { }
        }

        bool HandleKey(Keys k)
        {
            if (k == (Keys.Control | Keys.M)) { ShowMini(); return true; }
            if (k == (Keys.Control | Keys.L)) { ShowZen(); return true; }
            if (k == (Keys.Control | Keys.W)) { ShowWrapped(); return true; }
            if (k == (Keys.Control | Keys.D)) { ToggleDownload(); return true; }
            if (k == (Keys.Control | Keys.O)) { ShowOffline(); return true; }
            if (k == (Keys.Control | Keys.R) || k == Keys.F5) { try { web.CoreWebView2.Reload(); } catch { } return true; }
            return false;
        }

        // ---------------- window management
        public bool IsMax { get { return WindowState == FormWindowState.Maximized; } }

        public void ToggleMax()
        {
            if (IsMax) { WindowState = FormWindowState.Normal; return; }
            var sc = Screen.FromHandle(Handle);
            MaximizedBounds = new Rectangle(sc.WorkingArea.X - sc.Bounds.X, sc.WorkingArea.Y - sc.Bounds.Y, sc.WorkingArea.Width, sc.WorkingArea.Height);
            WindowState = FormWindowState.Maximized;
        }

        public void TogglePin() { TopMost = !TopMost; Cfg.Set("top", TopMost ? 1 : 0); title.Invalidate(); }

        public void ShowMini()
        {
            mini.Place();
            mini.Show();
            Hide();
            SetMemory(true);
        }

        public void ShowZen()
        {
            zen.SetState(State);
            if (!zen.Visible) zen.Show();
            zen.Activate();
            Native.SetForegroundWindow(zen.Handle);
        }

        public void ShowWrapped()
        {
            if (!wrapped.Visible)
            {
                if (Visible) wrapped.Show(this);
                else
                {
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    wrapped.Location = new Point(wa.X + (wa.Width - wrapped.Width) / 2, wa.Y + (wa.Height - wrapped.Height) / 2);
                    wrapped.Show();
                }
            }
            wrapped.Invalidate();
            wrapped.Activate();
            Native.SetForegroundWindow(wrapped.Handle);
        }

        public void ShowMain()
        {
            mini.Hide();
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            Native.SetForegroundWindow(Handle);
            SetMemory(false);
        }

        public void HideToTray()
        {
            mini.Hide(); Hide(); SetMemory(true);
            if (!trayTipShown)
            {
                trayTipShown = true;
                tray.ShowBalloonTip(2500, "SpotMini", "Дуу үргэлжилж тоглож байна. Tray icon дээр дарж буцааж нээнэ үү.", ToolTipIcon.None);
            }
        }

        void SetMemory(bool low)
        {
            try
            {
                if (web.CoreWebView2 != null)
                    web.CoreWebView2.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            catch { }
        }

        public void Quit() { Close(); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Padding = IsMax ? new Padding(0) : new Padding(Pd);
            if (title != null) title.Invalidate();
            if (web != null && web.CoreWebView2 != null) SetMemory(WindowState == FormWindowState.Minimized);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { OfflineManager.Shutdown(this); } catch { }
            try { if (offline != null && !offline.IsDisposed) offline.CloseForExit(); } catch { }
            for (int i = 1; i <= 10; i++) try { Native.UnregisterHotKey(Handle, i); } catch { }
            AudioEngine.RestoreVolume();
            StatsTracker.Save();
            if (WindowState == FormWindowState.Normal && Visible)
            { Cfg.Set("x", Left); Cfg.Set("y", Top); Cfg.Set("w", Width); Cfg.Set("h", Height); }
            else if (IsMax) { var r = RestoreBounds; Cfg.Set("x", r.X); Cfg.Set("y", r.Y); Cfg.Set("w", r.Width); Cfg.Set("h", r.Height); }
            Cfg.Set("max", IsMax ? 1 : 0);
            Cfg.Save();
            island.SetEnabled(false);
            ambilight.SetEnabled(false);
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Program.ShowMsg && Program.ShowMsg != 0) { ShowMain(); return; }
            if (m.Msg == Native.WM_HOTKEY)
            {
                switch (m.WParam.ToInt32())
                {
                    case 1: Cmd("play"); island.ShowToast(State.Playing ? "⏸ Зогсоолоо" : "▶ Тоглуулж байна"); break;
                    case 2: Cmd("next"); break;
                    case 3: Cmd("prev"); break;
                    case 4: Cmd("volup"); island.ShowToast("🔊 Дуу чангаллаа"); break;
                    case 5: Cmd("voldown"); island.ShowToast("🔉 Дуу намсгалаа"); break;
                    case 6: if (mini.Visible) ShowMain(); else ShowMini(); break;
                    case 7: if (zen.Visible) zen.Hide(); else ShowZen(); break;
                    case 8: Cmd("like"); island.ShowToast(State.Liked ? "🤍 Хаслаа" : "💚 Таалагдлаа!"); break;
                    case 9: ToggleDownload(); break;
                    case 10: ShowOffline(); break;
                }
                return;
            }
            if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                long lp = m.LParam.ToInt64();
                var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                int g = Pd * 2;
                bool l = p.X < g, r = p.X >= ClientSize.Width - g, tp = p.Y < g, bt = p.Y >= ClientSize.Height - g;
                int ht = 0;
                if (tp && l) ht = 13; else if (tp && r) ht = 14; else if (bt && l) ht = 16; else if (bt && r) ht = 17;
                else if (l) ht = 10; else if (r) ht = 11; else if (tp) ht = 12; else if (bt) ht = 15;
                if (ht != 0) m.Result = (IntPtr)ht;
                return;
            }
            base.WndProc(ref m);
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        static readonly Color Bg = Color.FromArgb(24, 24, 28), Sel = Color.FromArgb(44, 44, 52);
        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color MenuBorder { get { return Sel; } }
        public override Color MenuItemBorder { get { return Sel; } }
        public override Color MenuItemSelected { get { return Sel; } }
        public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
        public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
        public override Color SeparatorDark { get { return Color.FromArgb(54, 54, 62); } }
        public override Color SeparatorLight { get { return Bg; } }
    }

    // ------------------------------------------------------------------ custom title bar
    class TitleBar : Control
    {
        enum B { None, More, Download, Library, Wrapped, Zen, Mini, Pin, Min, Max, Close }
        readonly MainForm f;
        readonly float S;
        readonly ToolTip tip = new ToolTip();
        ContextMenuStrip featMenu;
        public string NowPlaying = "";
        B hover = B.None, down = B.None;
        DateTime lastDown = DateTime.MinValue;
        static readonly B[] Order = { B.Close, B.Max, B.Min, B.Pin, B.Mini, B.Zen, B.Wrapped, B.Library, B.Download, B.More };

        public TitleBar(MainForm f)
        {
            this.f = f; S = f.S;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = (int)(42 * S);
            BackColor = Theme.Bg;
        }

        int BW { get { return (int)(40 * S); } }
        Rectangle R(B b) { int i = Array.IndexOf(Order, b); return new Rectangle(Width - BW * (i + 1), 0, BW, Height); }
        RectangleF LogoRect { get { float s = 22 * S; return new RectangleF(14 * S, (Height - s) / 2, s, s); } }
        RectangleF PetRect { get { float s = 24 * S; return new RectangleF(112 * S, (Height - s) / 2, s, s); } }

        public void InvalidateAnimated()
        {
            Invalidate(new Rectangle(0, 0, (int)(150 * S), Height));
        }

        B Hit(Point p) { foreach (var b in Order) if (R(b).Contains(p)) return b; return B.None; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Theme.DrawLogo(g, LogoRect, f.Bars);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int x = (int)(44 * S);
            int right = Width - BW * Order.Length - (int)(12 * S);
            using (var ft = new Font("Segoe UI Semibold", 10f))
            {
                var sz = TextRenderer.MeasureText(g, "SpotMini", ft, Size.Empty, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "SpotMini", ft, new Rectangle(x, 0, sz.Width + 4, Height), Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                x += sz.Width + (int)(10 * S);
            }

            // Vibing Pet in Title Bar
            if (f.PetEnabled)
            {
                var pr = new RectangleF(x, (Height - 24 * S) / 2f, 24 * S, 24 * S);
                VibingPet.Draw(g, pr, f.State.Playing, AudioEngine.PeakLevel, f.Phase, CoverCache.PrimaryColor);
                x += (int)(32 * S);
            }

            // Smart Ducking & Sleep Timer badges
            if (AudioEngine.IsDucked)
            {
                using (var fn = new Font("Segoe UI Semibold", 8f))
                {
                    var brR = new RectangleF(x, (Height - 20 * S) / 2f, 64 * S, 20 * S);
                    using (var p = Theme.RR(brR, 10 * S))
                    using (var br = new SolidBrush(Color.FromArgb(45, 255, 190, 60))) g.FillPath(br, p);
                    TextRenderer.DrawText(g, "Ducked", fn, Rectangle.Round(brR), Color.FromArgb(255, 210, 90),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    x += (int)(72 * S);
                }
            }
            string sb = f.SleepBadge;
            if (sb.Length > 0)
            {
                using (var fn = new Font("Segoe UI Semibold", 8f))
                {
                    var brR = new RectangleF(x, (Height - 20 * S) / 2f, 66 * S, 20 * S);
                    using (var p = Theme.RR(brR, 10 * S))
                    using (var br = new SolidBrush(Color.FromArgb(45, 140, 120, 255))) g.FillPath(br, p);
                    TextRenderer.DrawText(g, sb, fn, Rectangle.Round(brR), Color.FromArgb(200, 190, 255),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    x += (int)(74 * S);
                }
            }

            // Ad blocker counter: ad breaks killed + requests refused this session
            if (AdBlock.Enabled && AdBlock.Total > 0)
            {
                using (var fn = new Font("Segoe UI Semibold", 8f))
                {
                    string ab = "🛡 " + (AdBlock.Total > 999 ? "999+" : AdBlock.Total.ToString());
                    var brR = new RectangleF(x, (Height - 20 * S) / 2f, 54 * S, 20 * S);
                    using (var p = Theme.RR(brR, 10 * S))
                    using (var br = new SolidBrush(AdBlock.AdActive ? Color.FromArgb(60, 30, 215, 96) : Color.FromArgb(38, 30, 215, 96)))
                        g.FillPath(br, p);
                    TextRenderer.DrawText(g, ab, fn, Rectangle.Round(brR), Color.FromArgb(150, 240, 185),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    x += (int)(62 * S);
                }
            }

            // Offline download / library status pill
            string ob = OfflineManager.BadgeText;
            if (ob.Length > 0 && right - x > 54 * S)
            {
                using (var fn = new Font("Segoe UI Semibold", 8.5f))
                {
                    var bf = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                    int tw = TextRenderer.MeasureText(g, ob, fn, Size.Empty, bf).Width;
                    int pw = Math.Min(Math.Max(tw + (int)(20 * S), (int)(58 * S)), right - x - (int)(8 * S));
                    if (pw >= 48 * S)
                    {
                        var brR = new RectangleF(x, (Height - 22 * S) / 2f, pw, 22 * S);
                        bool err = OfflineManager.BadgeIsError && !OfflineManager.IsActive;
                        Color bg = OfflineManager.IsActive ? Color.FromArgb(58, 30, 215, 96)
                                 : err ? Color.FromArgb(62, 232, 60, 72) : Color.FromArgb(34, 30, 215, 96);
                        Color fg = err ? Color.FromArgb(255, 182, 188) : Color.FromArgb(168, 246, 194);
                        Color bd = err ? Color.FromArgb(110, 255, 100, 110) : Color.FromArgb(92, 30, 215, 96);
                        using (var p = Theme.RR(brR, 11 * S))
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(bd))
                        { g.FillPath(br, p); g.DrawPath(pen, p); }
                        TextRenderer.DrawText(g, ob, fn, Rectangle.Round(brR), fg,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        x += pw + (int)(8 * S);
                    }
                }
            }

            // Now playing pill
            if (NowPlaying.Length > 0 && right - x > 90 * S)
            {
                using (var fn = new Font("Segoe UI", 9f))
                {
                    var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                    var tsz = TextRenderer.MeasureText(g, NowPlaying, fn, Size.Empty, flags);
                    int maxW = right - x - (int)(34 * S);
                    int tw = Math.Min(tsz.Width, maxW);
                    int pw = tw + (int)(34 * S), ph = (int)(26 * S);
                    int px = x + (right - x - pw) / 2, py = (Height - ph) / 2;
                    using (var path = Theme.RR(new RectangleF(px, py, pw, ph), ph / 2f))
                    using (var br = new SolidBrush(Color.FromArgb(22, 22, 27)))
                    using (var pen = new Pen(Color.FromArgb(38, 38, 46)))
                    { g.FillPath(br, path); g.DrawPath(pen, path); }
                    using (var dot = new SolidBrush(f.State.Playing ? CoverCache.PrimaryColor : Theme.Sub))
                        g.FillEllipse(dot, px + 12 * S, py + ph / 2f - 3 * S, 6 * S, 6 * S);
                    TextRenderer.DrawText(g, NowPlaying, fn, new Rectangle(px + (int)(24 * S), py, tw + 2, ph), Color.FromArgb(205, 205, 214),
                        flags | TextFormatFlags.VerticalCenter);
                }
            }

            foreach (var b in Order)
            {
                var r = R(b);
                if (b == hover)
                    using (var br = new SolidBrush(b == B.Close ? Color.FromArgb(232, 17, 35) : Theme.Hover)) g.FillRectangle(br, r);
                Color c = b == hover ? Color.White : Theme.Sub;
                if (b == B.Pin && f.TopMost) c = Theme.Accent;
                if (b == B.Download && OfflineManager.IsActive) c = Color.FromArgb(95, 235, 150);
                if (b == B.Library && f.OfflineVisible) c = Theme.Accent;
                string glyph = b == B.Close ? "\uE8BB"
                             : b == B.Max ? (f.IsMax ? "\uE923" : "\uE922")
                             : b == B.Min ? "\uE921"
                             : b == B.Pin ? (f.TopMost ? "\uE841" : "\uE718")
                             : b == B.Mini ? "\uE73F"
                             : b == B.Zen ? "\uE8D2"
                             : b == B.Wrapped ? "\uE9D9"
                             : b == B.Library ? "\uE8F1"
                             : b == B.Download ? "\uE896"
                             : "\uE712";
                float sz = (b == B.Close || b == B.Max || b == B.Min) ? 8f : 10f;
                Theme.Glyph(g, glyph, sz, r, c);
            }
        }

        static string Tip(B b)
        {
            switch (b)
            {
                case B.More: return "Нэмэлт горимууд (Island, Vinyl, Ambilight, Ducking, Pet)";
                case B.Download: return OfflineManager.IsActive ? "Таталтыг цуцлах (Ctrl+D)" : "Тоглож буй дууг татах (Ctrl+D)";
                case B.Library: return "Offline сан (Ctrl+O)";
                case B.Wrapped: return "Mini Wrapped статистик (Ctrl+W)";
                case B.Zen: return "Zen Lyrics горим (Ctrl+L)";
                case B.Mini: return "Mini Player / Vinyl (Ctrl+M)";
                case B.Pin: return "Үргэлж дээр байлгах";
                case B.Min: return "Жижигрүүлэх";
                case B.Max: return "Томруулах";
                case B.Close: return "Хаах (tray-д үлдэнэ)";
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); tip.SetToolTip(this, Tip(h)); }
            Cursor = (h == B.None && e.Y < 4 * S && !f.IsMax) ? Cursors.SizeNS : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = B.None; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            down = Hit(e.Location);
            if (down != B.None) return;
            if (e.Y < 4 * S && !f.IsMax) { Native.Dragging(f.Handle, Native.HTTOP); return; }
            var now = DateTime.Now;
            if ((now - lastDown).TotalMilliseconds < SystemInformation.DoubleClickTime) { lastDown = DateTime.MinValue; f.ToggleMax(); return; }
            lastDown = now;
            Native.Dragging(f.Handle, Native.HTCAPTION);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var h = Hit(e.Location);
            if (e.Button == MouseButtons.Left && h == down)
            {
                switch (h)
                {
                    case B.Close: f.HideToTray(); break;
                    case B.Max: f.ToggleMax(); break;
                    case B.Min: f.WindowState = FormWindowState.Minimized; break;
                    case B.Pin: f.TogglePin(); break;
                    case B.Mini: f.ShowMini(); break;
                    case B.Zen: f.ShowZen(); break;
                    case B.Wrapped: f.ShowWrapped(); break;
                    case B.Download: f.ToggleDownload(); break;
                    case B.Library: f.ShowOffline(); break;
                    case B.More:
                        if (featMenu == null) featMenu = f.BuildMenu(false);
                        var br = R(B.More);
                        featMenu.Show(this, new Point(br.Left, br.Bottom));
                        break;
                }
            }
            down = B.None;
            hover = B.None; Invalidate();
        }
    }

    // ------------------------------------------------------------------ splash
    class Splash : Control
    {
        readonly MainForm f;
        readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 50 };
        readonly float[] bars = new float[3];
        double t;
        string error;
        public string Error { get { return error; } set { error = value; Invalidate(); } }

        public Splash(MainForm f)
        {
            this.f = f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            tm.Tick += (s, e) => { t += 0.05; Invalidate(); };
            tm.Start();
            VisibleChanged += (s, e) => { if (!Visible) tm.Stop(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            float S = f.S, size = 72 * S;
            float cx = Width / 2f, cy = Height / 2f - 30 * S;
            var glowR = new RectangleF(cx - size * 1.6f, cy - size * 1.6f, size * 3.2f, size * 3.2f);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(glowR);
                using (var pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(40, Theme.Accent), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } })
                    g.FillEllipse(pg, glowR);
            }
            for (int i = 0; i < 3; i++) bars[i] = 0.3f + 0.7f * (float)Math.Abs(Math.Sin(t * (3.2 + i * 0.9) + i));
            Theme.DrawLogo(g, new RectangleF(cx - size / 2, cy - size / 2, size, size), error == null ? bars : Theme.RestBars);

            using (var ft = new Font("Segoe UI Semibold", 18f))
                TextRenderer.DrawText(g, "SpotMini", ft, new Rectangle(0, (int)(cy + size / 2 + 18 * S), Width, (int)(40 * S)), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);
            using (var fs = new Font("Segoe UI", 9.5f))
                TextRenderer.DrawText(g, error ?? "Spotify ачаалж байна…", fs, new Rectangle((int)(20 * S), (int)(cy + size / 2 + 60 * S), Width - (int)(40 * S), (int)(60 * S)),
                    error == null ? Theme.Sub : Color.FromArgb(255, 120, 120), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
    }

    // ------------------------------------------------------------------ injected page script
    static class Inject
    {
        public const string Js = @"
(() => {
  if (window.__sm) return;
  const css = `
    ::-webkit-scrollbar { width: 12px; height: 12px; }
    ::-webkit-scrollbar-track { background: transparent; }
    ::-webkit-scrollbar-thumb { background-color: rgba(255,255,255,.13); border-radius: 12px; border: 3px solid transparent; background-clip: content-box; }
    ::-webkit-scrollbar-thumb:hover { background-color: rgba(255,255,255,.28); }
    html, body { background: #000 !important; -webkit-font-smoothing: antialiased; }
    a[href*='/download'] { display: none !important; }
    * { scrollbar-width: auto; }
  `;
  const addCss = () => {
    if (document.getElementById('__sm_css')) return;
    const s = document.createElement('style'); s.id = '__sm_css'; s.textContent = css;
    (document.head || document.documentElement).appendChild(s);
  };
  addCss(); document.addEventListener('DOMContentLoaded', addCss);

  const q = s => document.querySelector(s);
  const txt = s => { const e = q(s); return e ? e.textContent.trim() : ''; };
  let last = '';
  const read = () => {
    try {
      addCss();
      const w = q('[data-testid=""now-playing-widget-v2""]') || q('[data-testid=""now-playing-widget""]');
      const wq = s => w ? w.querySelector(s) : null;
      const wt = s => { const e = wq(s); return e ? e.textContent.trim() : ''; };
      let title = wt('[data-testid=""context-item-link""]') || wt('[data-testid=""context-item-info-title""]');
      if (!title) title = txt('[data-testid=""context-item-link""]') || txt('[data-testid=""context-item-info-title""]');
      let artist = wt('[data-testid=""now-playing-widget-v2-byline""]');
      if (!artist) {
        const links = document.querySelectorAll('[data-testid=""context-item-info-subtitles""] a, [data-testid=""context-item-info-artist""]');
        if (links.length) artist = Array.from(new Set(Array.from(links).map(x => x.textContent.trim()))).join(', ');
        else artist = txt('[data-testid=""context-item-info-subtitles""]');
      }
      const img = w ? w.querySelector('img') : null;
      let cover = img ? (img.currentSrc || img.src) : '';
      const ms = navigator.mediaSession;
      const md = ms && ms.metadata;
      if (md) {
        if (!title) title = md.title || '';
        if (!artist) artist = md.artist || '';
        if (md.artwork && md.artwork.length) cover = md.artwork[md.artwork.length - 1].src || cover;
      }
      const pp = q('[data-testid=""control-button-playpause""]');
      const label = pp ? (pp.getAttribute('aria-label') || '') : '';
      let playing = /pause|түр|зогс/i.test(label);
      if (ms && (ms.playbackState === 'playing' || ms.playbackState === 'paused')) playing = ms.playbackState === 'playing';
      const likeBtn = q('[data-testid=""now-playing-widget-v2""] button[aria-checked], [data-testid=""now-playing-widget""] button[aria-checked], [data-testid=""now-playing-widget""] [data-testid=""add-button""]');
      const liked = likeBtn ? likeBtn.getAttribute('aria-checked') === 'true' : false;
      const st = { title, artist, cover, playing, liked,
        pos: txt('[data-testid=""playback-position""]'), dur: txt('[data-testid=""playback-duration""]') };
      const j = JSON.stringify(st);
      if (j !== last) { last = j; window.chrome.webview.postMessage(j); }
    } catch (e) {}
  };
  setInterval(read, 1000);

  const click = id => { const b = q('[data-testid=""' + id + '""]'); if (b) b.click(); };
  const vol = d => {
    const r = q('[data-testid=""volume-bar""] input[type=range]');
    if (!r) return;
    const max = parseFloat(r.max || 1), step = max / 20;
    const v = Math.max(0, Math.min(max, parseFloat(r.value) + d * step));
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    setter.call(r, v); r.dispatchEvent(new Event('input', { bubbles: true })); r.dispatchEvent(new Event('change', { bubbles: true }));
  };
  const seek = ratio => {
    ratio = Math.max(0, Math.min(1, ratio));
    const r = q('[data-testid=""playback-progressbar""] input[type=range], [data-testid=""progress-bar""] input[type=range]');
    if (r) {
      const min = parseFloat(r.min || 0), max = parseFloat(r.max || 1);
      const v = min + (max - min) * ratio;
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
      setter.call(r, v);
      r.dispatchEvent(new Event('input', { bubbles: true }));
      r.dispatchEvent(new Event('change', { bubbles: true }));
    } else {
      const bar = q('[data-testid=""progress-bar""]') || q('[data-testid=""playback-progressbar""]');
      if (bar) {
        const rect = bar.getBoundingClientRect();
        if (rect.width > 0) {
          const cx = rect.left + rect.width * ratio;
          const cy = rect.top + rect.height / 2;
          ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click'].forEach(t => {
            bar.dispatchEvent(new MouseEvent(t, { bubbles: true, cancelable: true, clientX: cx, clientY: cy, view: window }));
          });
        }
      }
    }
    setTimeout(read, 150);
  };
  window.__sm = { cmd: c => {
    if (c === 'play') click('control-button-playpause');
    else if (c === 'next') click('control-button-skip-forward');
    else if (c === 'prev') click('control-button-skip-back');
    else if (c === 'like') { const lb = q('[data-testid=""now-playing-widget-v2""] button[aria-checked], [data-testid=""now-playing-widget""] button[aria-checked], [data-testid=""now-playing-widget""] [data-testid=""add-button""]'); if (lb) lb.click(); }
    else if (c === 'volup') vol(1);
    else if (c === 'voldown') vol(-1);
    setTimeout(read, 250);
  }, seek, pause: () => {
    const b = q('[data-testid=""control-button-playpause""]');
    const label = b ? (b.getAttribute('aria-label') || '') : '';
    let playing = /pause|түр|зогс/i.test(label) && !/play|тогл/i.test(label);
    const ms = navigator.mediaSession;
    if (ms && ms.playbackState === 'playing') playing = true;
    if (b && playing) b.click();
    setTimeout(read, 250);
  } };
})();";
    }

    // ------------------------------------------------------------------ icon generator
    static class Ico
    {
        public static void Write(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var pngs = new List<byte[]>();
            foreach (int s in sizes)
                using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        float pad = s <= 24 ? 0 : s * 0.04f;
                        Theme.DrawLogo(g, new RectangleF(pad, pad, s - pad * 2, s - pad * 2), Theme.RestBars);
                    }
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }
                }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset); offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
