using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SpotMini
{
    // Frameless offline library + player. The page is self-contained (embedded HTML/CSS/JS) and is served from the
    // offline folder over a WebView2 virtual host so <audio> and cover images need no network.
    class OfflinePlayerForm : Form
    {
        readonly MainForm main;
        readonly float S;
        readonly WebView2 web;
        bool loaded, loading, allowClose;

        public OfflinePlayerForm(MainForm main)
        {
            this.main = main;
            S = main.S;
            Text = "SpotMini — Offline";
            Icon = MainForm.AppIcon;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ClientSize = new Size((int)(492 * S), (int)(712 * S));
            DoubleBuffered = true;
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Bg };
            Controls.Add(web);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x00020000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Style(Handle, Theme.Edge); }

        public async void ShowLibrary()
        {
            if (!Visible)
            {
                if (Location.IsEmpty) PlaceWindow();
                Show();
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            Native.SetForegroundWindow(Handle);
            await EnsureLoaded();
            if (loaded) PushLibrary();
        }

        void PlaceWindow()
        {
            Rectangle area = main.Visible ? Screen.FromControl(main).WorkingArea : Screen.PrimaryScreen.WorkingArea;
            int w = Width, h = Height, gap = (int)(12 * S);
            int x = area.Right - w - (int)(24 * S);
            int y = area.Bottom - h - (int)(24 * S);
            if (main.Visible)
            {
                int mx = main.Right + gap;
                if (mx + w <= area.Right - 8) { x = mx; y = main.Top; }
                else
                {
                    int lx = main.Left - w - gap;
                    if (lx >= area.Left + 8) { x = lx; y = main.Top; }
                }
            }
            x = Math.Max(area.Left + 8, Math.Min(x, area.Right - w - 8));
            y = Math.Max(area.Top + 8, Math.Min(y, area.Bottom - h - 8));
            Location = new Point(x, y);
        }

        async System.Threading.Tasks.Task EnsureLoaded()
        {
            if (loaded || loading) return;
            loading = true;
            try
            {
                var env = await main.EnvReady;
                if (IsDisposed) return;
                OfflineStore.EnsureDir();
                string page = Path.Combine(OfflineStore.Dir, "player.html");
                File.WriteAllText(page, Html, new UTF8Encoding(false));

                await web.EnsureCoreWebView2Async(env);
                var c = web.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled = false;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.AreDevToolsEnabled = false;
                c.Settings.IsGeneralAutofillEnabled = false;
                c.Settings.IsPasswordAutosaveEnabled = false;
                c.Settings.AreBrowserAcceleratorKeysEnabled = false;
                c.SetVirtualHostNameToFolderMapping(OfflineStore.HostName, OfflineStore.Dir, CoreWebView2HostResourceAccessKind.Allow);
                c.WebMessageReceived += OnWebMessage;
                c.NavigationCompleted += (s, e) =>
                {
                    if (e.IsSuccess) { loaded = true; loading = false; PushLibrary(); }
                    else
                    {
                        loading = false;
                        OfflineManager.Notify(main, "⚠ Offline цонхыг ачаалж чадсангүй", true);
                    }
                };
                c.Navigate("https://" + OfflineStore.HostName + "/player.html");
            }
            catch (Exception ex)
            {
                loading = false;
                OfflineManager.Notify(main, "⚠ " + ex.Message, true);
            }
        }

        public void PushLibrary()
        {
            if (!loaded || web.CoreWebView2 == null) return;
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                string payload = js.Serialize(OfflineStore.ForPlayer());
                web.CoreWebView2.ExecuteScriptAsync("window.__setLibrary(" + payload + ");");
            }
            catch { }
        }

        public void PauseForMain()
        {
            try { if (web.CoreWebView2 != null) web.CoreWebView2.ExecuteScriptAsync("window.__pauseForMain&&window.__pauseForMain()"); } catch { }
        }

        public void CloseForExit()
        {
            allowClose = true;
            try { PauseForMain(); } catch { }
            try { Close(); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                PauseForMain();
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(e.TryGetWebMessageAsString());
                if (d == null) return;
                string type = G(d, "type"), ev = G(d, "event");
                if (type != "offlinePlayer") return;
                if (ev == "ready") PushLibrary();
                else if (ev == "drag") Native.Dragging(Handle, Native.HTCAPTION);
                else if (ev == "minimize") WindowState = FormWindowState.Minimized;
                else if (ev == "close") { PauseForMain(); Hide(); }
                else if (ev == "play") main.PauseMainForOffline();
                else if (ev == "delete")
                {
                    string id = G(d, "id");
                    OfflineStore.Delete(id);
                    PushLibrary();
                }
                else if (ev == "reveal")
                {
                    if (!OfflineStore.RevealInExplorer(G(d, "id")))
                        OfflineManager.Notify(main, "⚠ Файл олдсонгүй", true);
                }
            }
            catch { }
        }

        static string G(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        public const string Html = """
<!doctype html>
<html lang="mn">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>SpotMini Offline</title>
<style>
  :root {
    --bg:#09090c; --panel:rgba(18,18,23,.66); --edge:rgba(255,255,255,.075); --text:#f3f3f7;
    --sub:#9a9aa9; --dim:#747483; --accent:#1ed760; --accent2:#13b98a; --mint:#8ff0b4;
  }
  * { box-sizing:border-box; margin:0; padding:0; }
  html, body { width:100%; height:100%; overflow:hidden; background:var(--bg); color:var(--text);
    font-family:"Segoe UI Variable Display","Segoe UI",system-ui,-apple-system,sans-serif;
    -webkit-font-smoothing:antialiased; user-select:none; -webkit-user-select:none; }
  button { font:inherit; color:inherit; background:none; border:0; cursor:pointer; }
  #bg { position:fixed; inset:-22%; z-index:0; background:#0c0d11 center/cover no-repeat;
    filter:blur(58px) saturate(1.45) brightness(.62); opacity:.52; transform:scale(1.08); transition:background-image .45s ease; }
  body::before { content:""; position:fixed; inset:0; z-index:1; pointer-events:none;
    background:
      radial-gradient(52% 40% at 10% 8%, rgba(30,215,96,.17), transparent 72%),
      radial-gradient(42% 38% at 94% 3%, rgba(70,96,220,.20), transparent 70%),
      linear-gradient(180deg, rgba(8,8,12,.20) 0%, rgba(8,8,12,.64) 36%, rgba(8,8,12,.93) 61%, #08080b 100%); }
  #app { position:relative; z-index:2; height:100%; display:flex; flex-direction:column; }
  header { flex:none; height:46px; display:flex; align-items:center; justify-content:space-between; padding:0 10px 0 18px; }
  .brand { display:flex; align-items:center; gap:9px; pointer-events:none; }
  .logo { width:20px; height:20px; border-radius:6px; background:linear-gradient(135deg,var(--accent),var(--accent2));
    display:flex; align-items:flex-end; justify-content:center; gap:2px; padding-bottom:4px; box-shadow:0 4px 16px rgba(30,215,96,.28); }
  .logo i { display:block; width:2.5px; border-radius:2px; background:#fff; height:6px; }
  .logo i:nth-child(2) { height:10px; } .logo i:nth-child(3) { height:7px; }
  .brandName { font-size:13.5px; font-weight:650; letter-spacing:.1px; }
  .tag { font-size:8.5px; font-weight:700; letter-spacing:1.5px; padding:3px 7px; border-radius:20px; background:rgba(30,215,96,.13);
    color:var(--mint); border:1px solid rgba(30,215,96,.24); }
  .winbtns { display:flex; gap:4px; }
  .winbtns button { width:30px; height:28px; border-radius:8px; display:grid; place-items:center; color:#a9a9b7;
    font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:10px; transition:background .12s,color .12s; }
  .winbtns button:hover { background:rgba(255,255,255,.09); color:#fff; }
  #closeBtn:hover { background:#e81123; color:#fff; }
  main { flex:1; min-height:0; display:flex; flex-direction:column; padding:6px 18px 0; }
  .hero { flex:none; display:grid; grid-template-columns:164px 1fr; gap:18px; align-items:center; padding:4px 4px 18px; }
  .cover { width:164px; height:164px; border-radius:16px; overflow:hidden; position:relative; background:linear-gradient(135deg,#222932,#111318);
    box-shadow:0 20px 44px rgba(0,0,0,.55), 0 0 0 1px rgba(255,255,255,.08) inset; }
  .cover img { width:100%; height:100%; object-fit:cover; display:none; }
  .cover.hasImg img { display:block; } .cover.hasImg .fallback { display:none; }
  .cover .fallback { position:absolute; inset:0; display:flex; align-items:center; justify-content:center;
    background:radial-gradient(circle at 28% 22%, #2d6a54, #13191f 69%); color:rgba(255,255,255,.72); font-size:48px; line-height:1; }
  .now { min-width:0; display:flex; flex-direction:column; }
  .eyebrow { font-size:9px; font-weight:700; letter-spacing:1.5px; color:var(--mint); opacity:.86; margin-bottom:6px; }
  #npTitle { font-size:20px; line-height:1.2; font-weight:680; letter-spacing:-.3px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
  #npArtist { font-size:12.5px; color:#a8a8b7; margin-top:3px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; min-height:17px; }
  .seekRow { display:flex; align-items:center; gap:8px; margin-top:14px; font-size:10.5px; color:#9898a8; font-variant-numeric:tabular-nums; }
  #curTime, #durTime { width:29px; flex:none; } #durTime { text-align:right; }
  .seek { position:relative; flex:1; height:18px; cursor:pointer; touch-action:none; }
  .seek::before { content:""; position:absolute; left:0; right:0; top:7.5px; height:3px; border-radius:3px; background:rgba(255,255,255,.15); }
  .seekFill { position:absolute; left:0; top:7.5px; height:3px; width:0%; border-radius:3px; background:linear-gradient(90deg,var(--accent),#88f5b6); pointer-events:none; }
  .seekThumb { position:absolute; top:4.5px; left:0%; width:9px; height:9px; margin-left:-4.5px; border-radius:50%; background:#fff; opacity:0;
    transition:opacity .12s; box-shadow:0 1px 5px rgba(0,0,0,.55); pointer-events:none; }
  .seek:hover .seekThumb, .seek.drag .seekThumb { opacity:1; }
  .controls { display:flex; align-items:center; gap:5px; margin-top:12px; }
  .ctl { width:32px; height:32px; border-radius:50%; display:grid; place-items:center; color:#d7d7e2;
    font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:12px; transition:background .12s,transform .08s,color .12s,opacity .12s; flex:none; }
  .ctl:hover { background:rgba(255,255,255,.10); color:#fff; } .ctl:active { transform:scale(.93); }
  .ctl.big { font-size:14px; }
  .ctl.modeBtn { width:30px; height:30px; }
  .ctl.on { color:var(--mint); background:rgba(30,215,96,.13); }
  .ctl.on:hover { background:rgba(30,215,96,.20); color:#c7ffd9; }
  .ctl.off { opacity:.38; }
  .playBtn { width:44px; height:44px; border-radius:50%; background:#fff; color:#09090c; display:grid; place-items:center;
    font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:16px; flex:none; transition:transform .08s,box-shadow .15s,opacity .15s;
    box-shadow:0 9px 22px rgba(0,0,0,.42); }
  .playBtn:hover:not(:disabled) { transform:scale(1.045); } .playBtn:active:not(:disabled) { transform:scale(.96); }
  .playBtn:disabled { opacity:.28; cursor:default; box-shadow:none; }
  .spacer { flex:1; min-width:2px; }
  .vol { display:flex; align-items:center; gap:2px; }
  .vol .ctl { width:26px; height:26px; font-size:11px; color:#9898aa; }
  #vol { width:46px; height:16px; accent-color:var(--accent); cursor:pointer; }
  .lib { flex:1; min-height:0; display:flex; flex-direction:column; background:var(--panel); border:1px solid var(--edge); border-radius:16px;
    overflow:hidden; box-shadow:0 14px 44px rgba(0,0,0,.26); backdrop-filter:blur(18px) saturate(1.15); }
  .libHead { flex:none; display:flex; align-items:center; justify-content:space-between; padding:12px 14px 8px; font-size:12px; font-weight:650; color:#e9e9f2; }
  .count { font-size:10px; font-weight:700; color:var(--mint); background:rgba(30,215,96,.12); border:1px solid rgba(30,215,96,.16);
    padding:2px 8px; border-radius:20px; min-width:24px; text-align:center; }
  .tools { flex:none; display:flex; align-items:center; gap:7px; padding:0 10px 9px; }
  .search { flex:1; min-width:0; display:flex; align-items:center; gap:6px; height:30px; padding:0 7px 0 9px; border-radius:9px;
    background:rgba(255,255,255,.055); border:1px solid rgba(255,255,255,.07); transition:border-color .12s,background .12s; }
  .search:focus-within { border-color:rgba(30,215,96,.45); background:rgba(255,255,255,.08); }
  .searchIcon { font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:11px; color:#8d8d9e; pointer-events:none; }
  #search { flex:1; min-width:0; background:none; border:0; outline:0; color:#f1f1f6; font:inherit; font-size:11.5px;
    user-select:text; -webkit-user-select:text; }
  #search::placeholder { color:#7c7c8d; }
  #searchClear { width:20px; height:20px; border-radius:50%; display:none; place-items:center; flex:none; color:#a5a5b5;
    font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:8px; transition:background .12s,color .12s; }
  #searchClear:hover { background:rgba(255,255,255,.12); color:#fff; }
  #searchClear.on { display:grid; }
  #sort { flex:none; height:30px; border-radius:9px; background:#18181f; border:1px solid rgba(255,255,255,.08); color:#c9c9d6;
    font:inherit; font-size:10.5px; padding:0 6px; outline:none; cursor:pointer; transition:border-color .12s,color .12s; }
  #sort:hover, #sort:focus { border-color:rgba(255,255,255,.18); color:#f1f1f6; }
  #sort option { background:#18181f; color:#e9e9f2; }
  .list { flex:1; min-height:0; overflow-y:auto; padding:0 8px 8px; scrollbar-width:thin; scrollbar-color:rgba(255,255,255,.18) transparent; }
  .list::-webkit-scrollbar { width:8px; } .list::-webkit-scrollbar-thumb { background:rgba(255,255,255,.16); border-radius:8px; border:2px solid transparent; background-clip:content-box; }
  .row { display:grid; grid-template-columns:42px minmax(0,1fr) auto auto auto; align-items:center; gap:8px; padding:7px 8px; border-radius:11px;
    cursor:pointer; transition:background .12s; margin-bottom:2px; }
  .row:hover { background:rgba(255,255,255,.055); }
  .row.active { background:linear-gradient(90deg, rgba(30,215,96,.18), rgba(30,215,96,.045)); box-shadow:inset 0 0 0 1px rgba(30,215,96,.16); }
  .rowCover { width:42px; height:42px; border-radius:9px; overflow:hidden; background:linear-gradient(135deg,#29322f,#14161b);
    display:flex; align-items:center; justify-content:center; flex:none; }
  .rowCover img { width:100%; height:100%; object-fit:cover; display:block; }
  .rowCover span { font-size:17px; color:rgba(255,255,255,.52); }
  .row.playing .rowCover { box-shadow:0 0 0 2px rgba(30,215,96,.72); }
  .rowInfo { min-width:0; display:flex; flex-direction:column; gap:2px; }
  .rowTitle { font-size:12.5px; font-weight:600; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; color:#f2f2f7; }
  .row.active .rowTitle { color:#b5f7cd; }
  .rowArtist { font-size:10.5px; color:#9494a5; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
  .rowDur { font-size:10.5px; color:#8d8d9e; font-variant-numeric:tabular-nums; padding-left:2px; }
  .delBtn { width:28px; height:28px; border-radius:8px; display:grid; place-items:center; color:#8c8c9c;
    font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-size:11px; opacity:.38; transition:opacity .12s,background .12s,color .12s; }
  .row:hover .delBtn { opacity:.85; } .delBtn:hover { background:rgba(255,80,90,.17); color:#ff8a93; opacity:1; }
  .folderBtn:hover { background:rgba(30,215,96,.16); color:var(--mint); opacity:1; }
  .empty { flex:1; display:flex; flex-direction:column; align-items:center; justify-content:center; text-align:center; padding:16px 20px 26px; gap:7px; }
  .emptyIcon { width:54px; height:54px; border-radius:50%; display:grid; place-items:center; font-family:"Segoe Fluent Icons","Segoe MDL2 Assets";
    font-size:20px; color:var(--mint); background:rgba(30,215,96,.10); border:1px solid rgba(30,215,96,.21); margin-bottom:5px; }
  .emptyTitle { font-size:14px; font-weight:650; color:#ececf4; }
  .emptyHint { font-size:11.5px; line-height:1.6; color:#8e8e9f; }
  .emptyHint b { color:var(--mint); font-weight:700; }
  .foot { flex:none; height:28px; display:flex; align-items:center; justify-content:space-between; padding:0 20px; font-size:10px; color:#666677; }
  .hidden { display:none !important; }
  #toast { position:absolute; left:50%; bottom:36px; transform:translate(-50%,10px); z-index:6; max-width:88%; white-space:nowrap; overflow:hidden; text-overflow:ellipsis;
    background:#1d1d26; color:#f4f4f7; font-size:11.5px; padding:8px 15px; border-radius:20px; border:1px solid rgba(255,255,255,.10);
    box-shadow:0 10px 30px rgba(0,0,0,.55); opacity:0; pointer-events:none; transition:opacity .18s,transform .18s; }
  #toast.show { opacity:1; transform:translate(-50%,0); }
</style>
</head>
<body>
<div id="bg"></div>
<div id="app">
  <header id="top">
    <div class="brand">
      <div class="logo"><i></i><i></i><i></i></div>
      <span class="brandName">SpotMini</span>
      <span class="tag">OFFLINE</span>
    </div>
    <div class="winbtns">
      <button id="minBtn" title="Жижигрүүлэх">&#xE921;</button>
      <button id="closeBtn" title="Хаах">&#xE8BB;</button>
    </div>
  </header>
  <main>
    <section class="hero">
      <div id="cover" class="cover"><div class="fallback">♪</div><img id="coverImg" alt="" draggable="false"></div>
      <div class="now">
        <div class="eyebrow">OFFLINE ТОГЛУУЛАГЧ</div>
        <div id="npTitle">Дуу сонгоно уу</div>
        <div id="npArtist">Татагдсан дуунууд</div>
        <div class="seekRow">
          <span id="curTime">0:00</span>
          <div id="seek" class="seek"><div id="seekFill" class="seekFill"></div><div id="seekThumb" class="seekThumb"></div></div>
          <span id="durTime">0:00</span>
        </div>
        <div class="controls">
          <button id="prevBtn" class="ctl big" title="Өмнөх дуу (Ctrl+←)">&#xE892;</button>
          <button id="playBtn" class="playBtn" title="Тоглуулах (Space)" disabled>&#xE768;</button>
          <button id="nextBtn" class="ctl big" title="Дараагийн дуу (Ctrl+→)">&#xE893;</button>
          <button id="shufBtn" class="ctl modeBtn" title="Холих (S)">&#xE8B1;</button>
          <button id="repBtn" class="ctl modeBtn" title="Давтах (R)">&#xE8EE;</button>
          <div class="spacer"></div>
          <div class="vol">
            <button id="muteBtn" class="ctl" title="Дуу хаах / асаах (M)">&#xE767;</button>
            <input id="vol" type="range" min="0" max="1" step="0.01" value="1" title="Дууны түвшин (↑ ↓)">
          </div>
        </div>
      </div>
    </section>
    <section class="lib">
      <div class="libHead"><span>Татагдсан дуунууд</span><span id="count" class="count">0</span></div>
      <div class="tools">
        <div class="search">
          <span class="searchIcon">&#xE721;</span>
          <input id="search" type="text" placeholder="Хайх… ( / )" autocomplete="off" spellcheck="false" aria-label="Сангаас хайх">
          <button id="searchClear" title="Хайлт цэвэрлэх (Esc)">&#xE711;</button>
        </div>
        <select id="sort" title="Эрэмбэлэх" aria-label="Эрэмбэлэх">
          <option value="new">Шинэ</option>
          <option value="old">Хуучин</option>
          <option value="title">Нэр A–Z</option>
          <option value="artist">Дуучин A–Z</option>
          <option value="dur">Хугацаа</option>
        </select>
      </div>
      <div id="list" class="list hidden"></div>
      <div id="noRes" class="empty hidden">
        <div class="emptyIcon">&#xE721;</div>
        <div class="emptyTitle">Хайлтад тохирох дуу олдсонгүй</div>
        <div class="emptyHint">Өөр түлхүүр үгээр хайгаарай.<br>Хайлтыг <b>Esc</b> товчоор цэвэрлэнэ.</div>
      </div>
      <div id="empty" class="empty">
        <div class="emptyIcon">&#xE896;</div>
        <div class="emptyTitle">Offline сан хоосон байна</div>
        <div class="emptyHint">SpotMini-ийн дээд хэсэг дэх <b>⬇</b> товчоор<br>тоглож буй дууг шууд татаарай.</div>
      </div>
    </section>
  </main>
  <footer class="foot"><span>Зөвхөн SpotMini дотор · Интернетгүйгээр тоглоно</span><span id="storage"></span></footer>
</div>
<div id="toast"></div>
<audio id="audio" preload="auto"></audio>
<script>
(() => {
  'use strict';
  const SRC = 'https://spotmini.offline/';
  const $ = s => document.querySelector(s);
  const audio = $('#audio');
  const audioEls = {
    title: $('#npTitle'), artist: $('#npArtist'), cover: $('#cover'), coverImg: $('#coverImg'), bg: $('#bg'),
    cur: $('#curTime'), dur: $('#durTime'), fill: $('#seekFill'), thumb: $('#seekThumb'), seek: $('#seek'),
    play: $('#playBtn'), prev: $('#prevBtn'), next: $('#nextBtn'), vol: $('#vol'), mute: $('#muteBtn'),
    shuffle: $('#shufBtn'), repeat: $('#repBtn'),
    list: $('#list'), empty: $('#empty'), noRes: $('#noRes'), count: $('#count'), storage: $('#storage'), toast: $('#toast'),
    search: $('#search'), searchClear: $('#searchClear'), sort: $('#sort')
  };
  const SORTS = ['new', 'old', 'title', 'artist', 'dur'];
  const REPEATS = ['all', 'one', 'off'];
  const store = {
    get(k, d) { try { const v = localStorage.getItem('sm.offline.' + k); return v == null ? d : v; } catch (e) { return d; } },
    set(k, v) { try { localStorage.setItem('sm.offline.' + k, String(v)); } catch (e) {} }
  };
  let lib = [], currentId = null, draggingSeek = false, seekRatio = 0, toastTimer = 0;
  let query = '', history = [];
  let sortMode = store.get('sort', 'new'); if (SORTS.indexOf(sortMode) < 0) sortMode = 'new';
  let repeat = store.get('repeat', 'all'); if (REPEATS.indexOf(repeat) < 0) repeat = 'all';
  let shuffle = store.get('shuffle', '0') === '1';
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
  const post = obj => { try { window.chrome.webview.postMessage(JSON.stringify(Object.assign({ type: 'offlinePlayer' }, obj))); } catch (e) {} };
  const cur = () => lib.find(t => t.id === currentId) || null;
  const fmt = s => {
    if (!isFinite(s) || s < 0) s = 0;
    s = Math.floor(s);
    const m = Math.floor(s / 60), ss = s % 60;
    return m + ':' + (ss < 10 ? '0' : '') + ss;
  };
  const audioDur = () => {
    const t = cur();
    if (isFinite(audio.duration) && audio.duration > 0.2) return audio.duration;
    return t && t.duration > 0 ? t.duration : 0;
  };
  const say = msg => {
    audioEls.toast.textContent = msg || '';
    audioEls.toast.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => audioEls.toast.classList.remove('show'), 2300);
  };
  const paintSeek = r => {
    r = Math.max(0, Math.min(1, r));
    audioEls.fill.style.width = (r * 100).toFixed(2) + '%';
    audioEls.thumb.style.left = (r * 100).toFixed(2) + '%';
    audioEls.cur.textContent = fmt(r * audioDur());
  };
  const syncCover = t => {
    if (t && t.cover) {
      const u = SRC + t.cover;
      if (audioEls.coverImg.getAttribute('src') !== u) audioEls.coverImg.src = u;
      audioEls.cover.classList.add('hasImg');
      audioEls.bg.style.backgroundImage = 'url("' + u + '")';
    } else {
      audioEls.cover.classList.remove('hasImg');
      audioEls.coverImg.removeAttribute('src');
      audioEls.bg.style.backgroundImage = '';
    }
  };
  audioEls.coverImg.addEventListener('error', () => {
    audioEls.cover.classList.remove('hasImg');
    audioEls.bg.style.backgroundImage = '';
  });
  const syncHero = () => {
    const t = cur();
    audioEls.title.textContent = t ? t.title : 'Дуу сонгоно уу';
    audioEls.artist.textContent = t ? (t.artist || 'Spotify') : 'Татагдсан дуунууд';
    audioEls.play.disabled = !t;
    if (!t) { audioEls.dur.textContent = '0:00'; paintSeek(0); syncCover(null); return; }
    audioEls.dur.textContent = fmt(audioDur() || t.duration);
    if (audio.paused) { const r = audioDur() ? audio.currentTime / audioDur() : 0; paintSeek(r); }
    syncCover(t);
  };
  const syncPlayBtn = () => {
    const playing = !audio.paused && !audio.ended && !!cur();
    audioEls.play.textContent = playing ? '\uE769' : '\uE768';
    audioEls.play.title = (playing ? 'Зогсоох' : 'Тоглуулах') + ' (Space)';
    for (const row of audioEls.list.children) {
      const on = row.dataset.id === currentId;
      row.classList.toggle('active', on);
      row.classList.toggle('playing', on && playing);
    }
  };
  const syncModes = () => {
    audioEls.shuffle.classList.toggle('on', shuffle);
    audioEls.shuffle.title = (shuffle ? 'Холих: асаалттай' : 'Холих: унтраалттай') + ' (S)';
    audioEls.repeat.classList.toggle('on', repeat !== 'off');
    audioEls.repeat.classList.toggle('off', repeat === 'off');
    audioEls.repeat.textContent = repeat === 'one' ? '\uE8ED' : '\uE8EE';
    audioEls.repeat.title = (repeat === 'one' ? 'Давтах: нэг дуу' : repeat === 'all' ? 'Давтах: бүгд' : 'Давтах: унтраалттай') + ' (R)';
  };
  const syncVol = () => {
    const on = !audio.muted && audio.volume > 0.001;
    audioEls.mute.textContent = on ? '\uE767' : '\uE74F';
    audioEls.mute.title = (on ? 'Дуу хаах' : 'Дуу асаах') + ' (M)';
    const v = audio.muted ? 0 : audio.volume;
    if (Math.abs((parseFloat(audioEls.vol.value) || 0) - v) > 0.001) audioEls.vol.value = String(v);
  };
  const applyVol = (v, unmute) => {
    v = clamp(isFinite(v) ? v : 1, 0, 1);
    audio.volume = v;
    if (unmute) audio.muted = false;
    if (v > 0) store.set('vol', Math.round(v * 100) / 100);
    syncVol();
  };
  const cmp = (a, b) => String(a || '').localeCompare(String(b || ''), undefined, { sensitivity: 'base', numeric: true });
  const orderedLib = () => {
    const arr = lib.slice();
    if (sortMode === 'old') arr.sort((a, b) => (a.addedAt || 0) - (b.addedAt || 0));
    else if (sortMode === 'title') arr.sort((a, b) => cmp(a.title, b.title));
    else if (sortMode === 'artist') arr.sort((a, b) => cmp(a.artist, b.artist) || cmp(a.title, b.title));
    else if (sortMode === 'dur') arr.sort((a, b) => (b.duration || 0) - (a.duration || 0));
    else arr.sort((a, b) => (b.addedAt || 0) - (a.addedAt || 0));
    return arr;
  };
  const viewLib = () => {
    const arr = orderedLib();
    const q = query.trim().toLowerCase();
    if (!q) return arr;
    const terms = q.split(/\s+/).filter(Boolean);
    return arr.filter(t => {
      const hay = (String(t.title || '') + ' ' + String(t.artist || '')).toLowerCase();
      return terms.every(w => hay.indexOf(w) >= 0);
    });
  };
  const setQuery = v => {
    query = String(v || '');
    if (audioEls.search.value !== query) audioEls.search.value = query;
    audioEls.searchClear.classList.toggle('on', !!query);
    renderList();
  };
  const renderList = () => {
    audioEls.list.textContent = '';
    const view = viewLib();
    const hasAny = lib.length > 0;
    audioEls.count.textContent = query.trim() ? view.length + '/' + lib.length : String(lib.length);
    audioEls.empty.classList.toggle('hidden', hasAny);
    audioEls.list.classList.toggle('hidden', !hasAny || view.length === 0);
    audioEls.noRes.classList.toggle('hidden', !hasAny || view.length > 0);
    let total = 0;
    for (const t of lib) total += t.size || 0;
    for (const t of view) {
      const row = document.createElement('div');
      row.className = 'row';
      row.dataset.id = t.id;
      const rc = document.createElement('div'); rc.className = 'rowCover';
      if (t.cover) {
        const im = document.createElement('img'); im.alt = ''; im.draggable = false; im.src = SRC + t.cover;
        im.addEventListener('error', () => { im.remove(); const sp = document.createElement('span'); sp.textContent = '♪'; rc.appendChild(sp); });
        rc.appendChild(im);
      } else { const sp = document.createElement('span'); sp.textContent = '♪'; rc.appendChild(sp); }
      const info = document.createElement('div'); info.className = 'rowInfo';
      const tt = document.createElement('div'); tt.className = 'rowTitle'; tt.textContent = t.title;
      const ar = document.createElement('div'); ar.className = 'rowArtist'; ar.textContent = t.artist || 'Spotify';
      info.appendChild(tt); info.appendChild(ar);
      const du = document.createElement('div'); du.className = 'rowDur'; du.textContent = fmt(t.duration);
      const rv = document.createElement('button'); rv.className = 'delBtn folderBtn'; rv.title = 'Хавтаснаас нээх'; rv.textContent = '\uE838';
      rv.addEventListener('click', e => { e.stopPropagation(); post({ event: 'reveal', id: t.id }); });
      const del = document.createElement('button'); del.className = 'delBtn'; del.title = 'Устгах'; del.textContent = '\uE74D';
      del.addEventListener('click', e => { e.stopPropagation(); deleteTrack(t.id); });
      row.appendChild(rc); row.appendChild(info); row.appendChild(du); row.appendChild(rv); row.appendChild(del);
      row.addEventListener('click', () => select(t.id, true));
      audioEls.list.appendChild(row);
    }
    audioEls.storage.textContent = hasAny ? (total / 1048576).toFixed(1) + ' MB' : '';
    syncPlayBtn();
  };
  const loadTrack = id => {
    const t = lib.find(x => x.id === id);
    if (!t) return;
    currentId = id;
    store.set('last', id);
    audio.dataset.trackId = id;
    audio.src = SRC + t.file;
    try { audio.load(); } catch (e) {}
    audioEls.cur.textContent = '0:00';
    paintSeek(0);
    syncHero();
  };
  const select = (id, play) => {
    const t = lib.find(x => x.id === id);
    if (!t) return;
    if (currentId !== id) loadTrack(id);
    else syncHero();
    syncPlayBtn();
    if (play) playAudio();
  };
  const playAudio = async () => {
    const t = cur();
    if (!t) return;
    if (audio.dataset.trackId !== t.id || !audio.getAttribute('src')) loadTrack(t.id);
    if (audio.ended) { try { audio.currentTime = 0; } catch (e) {} }
    post({ event: 'play', id: t.id });
    try {
      await audio.play();
    } catch (e) {
      say('Тоглуулж чадсангүй. Файл гэмтсэн байж магадгүй');
    }
    syncPlayBtn();
  };
  const togglePlay = () => {
    if (!cur()) return;
    if (audio.paused) playAudio(); else audio.pause();
  };
  const stopAudio = () => {
    try { audio.pause(); } catch (e) {}
    audio.removeAttribute('src');
    audio.dataset.trackId = '';
    try { audio.load(); } catch (e) {}
  };
  const nextTrack = play => {
    const arr = orderedLib();
    if (!arr.length) return false;
    if (shuffle && arr.length > 1) {
      if (currentId) { history.push(currentId); if (history.length > 50) history.shift(); }
      const others = arr.filter(t => t.id !== currentId);
      const pick = others[Math.floor(Math.random() * others.length)] || arr[0];
      select(pick.id, play);
      return true;
    }
    let i = arr.findIndex(t => t.id === currentId);
    if (i < 0) { select(arr[0].id, play); return true; }
    i += 1;
    if (i >= arr.length) {
      if (repeat === 'off') return false;
      i = 0;
    }
    select(arr[i].id, play);
    return true;
  };
  const prevTrack = () => {
    const arr = orderedLib();
    if (!arr.length) return;
    if (audio.currentTime > 3) { try { audio.currentTime = 0; } catch (e) {} paintSeek(0); return; }
    if (shuffle && arr.length > 1) {
      let id = null;
      while (history.length && !id) {
        const h = history.pop();
        if (h !== currentId && arr.some(t => t.id === h)) id = h;
      }
      if (!id) {
        const others = arr.filter(t => t.id !== currentId);
        id = (others[Math.floor(Math.random() * others.length)] || arr[0]).id;
      }
      select(id, true);
      return;
    }
    let i = arr.findIndex(t => t.id === currentId);
    if (i < 0) i = 0;
    else { i -= 1; if (i < 0) i = arr.length - 1; }
    select(arr[i].id, true);
  };
  const seekBy = d => {
    const dur = audioDur(); if (!dur) return;
    try { audio.currentTime = clamp(audio.currentTime + d, 0, Math.max(0, dur - 0.05)); } catch (e) {}
  };
  const toggleShuffle = () => {
    shuffle = !shuffle;
    store.set('shuffle', shuffle ? '1' : '0');
    history = [];
    syncModes();
    say(shuffle ? 'Холих асаалттай' : 'Холих унтраалттай');
  };
  const cycleRepeat = () => {
    repeat = repeat === 'all' ? 'one' : repeat === 'one' ? 'off' : 'all';
    store.set('repeat', repeat);
    syncModes();
    say(repeat === 'one' ? 'Нэг дууг давтана' : repeat === 'all' ? 'Бүх дууг давтана' : 'Давталт унтраалттай');
  };
  const deleteTrack = id => {
    const i = lib.findIndex(t => t.id === id);
    if (i < 0) return;
    const arrBefore = orderedLib();
    const wasCurrent = id === currentId;
    const wasPlaying = !audio.paused;
    lib.splice(i, 1);
    history = history.filter(x => x !== id);
    if (wasCurrent) {
      stopAudio();
      currentId = null;
      if (lib.length) {
        const pos = arrBefore.findIndex(t => t.id === id);
        let nextId = null;
        for (let k = 1; k <= arrBefore.length && !nextId; k++) {
          const cand = arrBefore[(pos + k + arrBefore.length) % arrBefore.length];
          if (cand && cand.id !== id && lib.some(t => t.id === cand.id)) nextId = cand.id;
        }
        if (!nextId) nextId = orderedLib()[0].id;
        loadTrack(nextId);
        if (wasPlaying) playAudio();
      } else { syncHero(); }
    }
    renderList();
    syncHero();
    syncPlayBtn();
    post({ event: 'delete', id: id });
    say('Дуу устгагдлаа');
  };

  window.__setLibrary = arr => {
    lib = Array.isArray(arr) ? arr.filter(t => t && t.id && t.file) : [];
    const existing = cur();
    if (!existing) {
      const wasPlaying = !audio.paused;
      if (currentId || wasPlaying) stopAudio();
      currentId = null;
      if (lib.length) {
        const lastId = store.get('last', '');
        const pick = lib.find(t => t.id === lastId) || lib[0];
        loadTrack(pick.id);
      } else { syncHero(); }
    } else {
      syncHero();
    }
    renderList();
    syncHero();
    syncPlayBtn();
  };
  window.__pauseForMain = () => { if (!audio.paused) audio.pause(); };
  window.__stopPlayback = window.__pauseForMain;

  audio.addEventListener('timeupdate', () => {
    if (draggingSeek) return;
    const d = audioDur();
    if (d > 0) paintSeek(audio.currentTime / d);
  });
  const onMeta = () => { const t = cur(); if (t) audioEls.dur.textContent = fmt(audioDur() || t.duration); if (!audio.paused) syncPlayBtn(); };
  audio.addEventListener('loadedmetadata', onMeta);
  audio.addEventListener('durationchange', onMeta);
  audio.addEventListener('play', syncPlayBtn);
  audio.addEventListener('pause', syncPlayBtn);
  audio.addEventListener('ended', () => {
    if (repeat === 'one' && cur()) {
      try { audio.currentTime = 0; } catch (e) {}
      playAudio();
      return;
    }
    if (nextTrack(true)) return;
    syncPlayBtn();
    const d = audioDur(); if (d) paintSeek(1);
  });
  audio.addEventListener('error', () => {
    if (!audio.getAttribute('src')) return;
    say('Аудио файлыг уншиж чадсангүй');
    syncPlayBtn();
  });
  audio.addEventListener('volumechange', syncVol);

  audioEls.play.addEventListener('click', togglePlay);
  audioEls.next.addEventListener('click', () => nextTrack(true));
  audioEls.prev.addEventListener('click', prevTrack);
  audioEls.shuffle.addEventListener('click', toggleShuffle);
  audioEls.repeat.addEventListener('click', cycleRepeat);
  audioEls.mute.addEventListener('click', () => { audio.muted = !audio.muted; syncVol(); });
  audioEls.vol.addEventListener('input', () => {
    applyVol(parseFloat(audioEls.vol.value) || 0, true);
  });
  audioEls.search.addEventListener('input', e => setQuery(e.target.value));
  audioEls.search.addEventListener('keydown', e => {
    if (e.key === 'Enter') {
      e.preventDefault();
      const v = viewLib();
      if (v.length) select(v[0].id, true);
    } else if (e.key === 'Escape') {
      e.preventDefault();
      if (query) setQuery(''); else audioEls.search.blur();
    }
  });
  audioEls.searchClear.addEventListener('click', () => { setQuery(''); audioEls.search.focus(); });
  audioEls.sort.addEventListener('change', () => {
    const v = audioEls.sort.value;
    sortMode = SORTS.indexOf(v) >= 0 ? v : 'new';
    store.set('sort', sortMode);
    renderList();
  });

  const ratioAt = e => {
    const r = audioEls.seek.getBoundingClientRect();
    return Math.max(0, Math.min(1, (e.clientX - r.left) / Math.max(1, r.width)));
  };
  audioEls.seek.addEventListener('pointerdown', e => {
    if (!cur() || e.button !== 0) return;
    draggingSeek = true; seekRatio = ratioAt(e);
    audioEls.seek.classList.add('drag');
    try { audioEls.seek.setPointerCapture(e.pointerId); } catch (err) {}
    paintSeek(seekRatio);
  });
  audioEls.seek.addEventListener('pointermove', e => {
    if (!draggingSeek) return;
    seekRatio = ratioAt(e); paintSeek(seekRatio);
  });
  const endSeek = e => {
    if (!draggingSeek) return;
    draggingSeek = false; audioEls.seek.classList.remove('drag');
    const d = audioDur();
    if (d > 0) { try { audio.currentTime = seekRatio * d; } catch (err) {} }
  };
  audioEls.seek.addEventListener('pointerup', endSeek);
  audioEls.seek.addEventListener('pointercancel', endSeek);

  $('#top').addEventListener('pointerdown', e => {
    if (e.button !== 0) return;
    if (e.target && e.target.closest && e.target.closest('button')) return;
    post({ event: 'drag' });
  });
  $('#minBtn').addEventListener('click', () => post({ event: 'minimize' }));
  $('#closeBtn').addEventListener('click', () => { if (!audio.paused) audio.pause(); post({ event: 'close' }); });

  window.addEventListener('keydown', e => {
    const tag = e.target && e.target.tagName ? e.target.tagName : '';
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    const k = e.key;
    const mod = e.ctrlKey || e.metaKey;
    if (e.code === 'Space') { e.preventDefault(); togglePlay(); }
    else if (mod && e.code === 'ArrowRight') { e.preventDefault(); nextTrack(true); }
    else if (mod && e.code === 'ArrowLeft') { e.preventDefault(); prevTrack(); }
    else if (e.code === 'ArrowRight') { e.preventDefault(); seekBy(e.shiftKey ? 15 : 5); }
    else if (e.code === 'ArrowLeft') { e.preventDefault(); seekBy(e.shiftKey ? -15 : -5); }
    else if (e.code === 'ArrowUp') { e.preventDefault(); applyVol(audio.volume + 0.05, true); }
    else if (e.code === 'ArrowDown') { e.preventDefault(); applyVol(audio.volume - 0.05, true); }
    else if (k === 'm' || k === 'M') { e.preventDefault(); audio.muted = !audio.muted; syncVol(); }
    else if (k === 's' || k === 'S') { e.preventDefault(); toggleShuffle(); }
    else if (k === 'r' || k === 'R') { e.preventDefault(); cycleRepeat(); }
    else if (k === '/' || (mod && (k === 'f' || k === 'F'))) { e.preventDefault(); audioEls.search.focus(); audioEls.search.select(); }
    else if (k === 'Escape' && query) { e.preventDefault(); setQuery(''); }
  });

  const initVol = parseFloat(store.get('vol', '1'));
  audio.volume = clamp(isFinite(initVol) ? initVol : 1, 0, 1);
  audioEls.vol.value = String(audio.volume);
  audioEls.sort.value = sortMode;
  syncModes();
  syncVol();
  post({ event: 'ready' });
})();
</script>
</body>
</html>
""";
    }
}
