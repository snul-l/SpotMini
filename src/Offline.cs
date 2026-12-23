// SpotMini Offline — download the currently playing Spotify track and keep it playable without a network.
//
// Audio path: the web player renders into a detached <video> backed by EME/MSE. HTMLMediaElement.captureStream()
// refuses EME, but a MediaElementAudioSourceNode on that same element taps the decoded PCM. The element is
// routed once through an AudioContext; a parallel MediaStreamAudioDestinationNode feeds MediaRecorder (WebM/Opus).
// Chunks arrive here over WebView2 postMessage and land in %LOCALAPPDATA%\SpotMini\Offline.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using System.Windows.Forms;

namespace SpotMini
{
    class OfflineTrack
    {
        public string Id = "";
        public string Title = "";
        public string Artist = "";
        public double Duration;
        public long Size;
        public long AddedAt;
    }

    static class OfflineStore
    {
        public const string HostName = "spotmini.offline";
        public static readonly string Dir = Path.Combine(Cfg.Dir, "Offline");
        static readonly string ManifestPath = Path.Combine(Dir, "library.json");
        static readonly Regex SafeId = new Regex("^[a-z0-9_]{6,48}$", RegexOptions.Compiled);
        public static readonly List<OfflineTrack> Tracks = new List<OfflineTrack>();
        static readonly object sync = new object();

        public static void Load()
        {
            lock (sync)
            {
                Tracks.Clear();
                try
                {
                    Directory.CreateDirectory(Dir);
                    foreach (var f in Directory.GetFiles(Dir, "*.part"))
                        try { File.Delete(f); } catch { }

                    if (!File.Exists(ManifestPath)) return;
                    var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                    var list = js.Deserialize<List<OfflineTrack>>(File.ReadAllText(ManifestPath));
                    if (list == null) return;
                    foreach (var t in list)
                    {
                        if (t == null || string.IsNullOrEmpty(t.Id) || !SafeId.IsMatch(t.Id)) continue;
                        string file = AudioPath(t.Id);
                        if (!File.Exists(file)) continue;
                        t.Title = string.IsNullOrWhiteSpace(t.Title) ? "Тодорхойгүй дуу" : t.Title.Trim();
                        t.Artist = (t.Artist ?? "").Trim();
                        t.Size = new FileInfo(file).Length;
                        if (t.AddedAt <= 0) t.AddedAt = DateTime.UtcNow.Ticks / 10000;
                        Tracks.Add(t);
                    }
                    Tracks.Sort((a, b) => b.AddedAt.CompareTo(a.AddedAt));
                }
                catch { }
            }
        }

        public static string AudioPath(string id) { return Path.Combine(Dir, id + ".webm"); }
        public static string CoverPath(string id) { return Path.Combine(Dir, id + ".jpg"); }

        public static List<OfflineTrack> Snapshot()
        {
            lock (sync) return new List<OfflineTrack>(Tracks.OrderByDescending(t => t.AddedAt));
        }

        public static OfflineTrack FindByKey(string title, string artist)
        {
            string k = Key(title, artist);
            lock (sync)
                return Tracks.FirstOrDefault(t => Key(t.Title, t.Artist) == k);
        }

        static string Key(string title, string artist)
        {
            return ((title ?? "").Trim() + "|" + (artist ?? "").Trim()).ToLowerInvariant();
        }

        public static OfflineTrack AddCompleted(string tempPath, string title, string artist, double durationSec, out string error)
        {
            error = null;
            try
            {
                title = string.IsNullOrWhiteSpace(title) ? "Тодорхойгүй дуу" : title.Trim();
                artist = (artist ?? "").Trim();
                var fi = new FileInfo(tempPath);
                if (!fi.Exists) { error = "Бичлэгийн файл олдсонгүй"; return null; }
                if (fi.Length < 4096) { error = "Бичлэг хэт богино байна"; return null; }

                // WebM/EBML magic: 0x1A 0x45 0xDF 0xA3. Reject anything that is not a real recorder output.
                byte[] head = new byte[4];
                using (var fs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Read(head, 0, 4) < 4 || head[0] != 0x1A || head[1] != 0x45 || head[2] != 0xDF || head[3] != 0xA3)
                    {
                        error = "Бичлэг гэмтсэн байна";
                        return null;
                    }
                }

                string id = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                string dst = AudioPath(id);
                Directory.CreateDirectory(Dir);
                try { File.Move(tempPath, dst); }
                catch (IOException)
                {
                    File.Copy(tempPath, dst, true);
                    try { File.Delete(tempPath); } catch { }
                }

                OfflineTrack old = null;
                lock (sync)
                {
                    old = Tracks.FirstOrDefault(t => Key(t.Title, t.Artist) == Key(title, artist));
                    if (old != null) Tracks.Remove(old);
                    var entry = new OfflineTrack
                    {
                        Id = id, Title = title, Artist = artist,
                        Duration = double.IsNaN(durationSec) || double.IsInfinity(durationSec) || durationSec < 0 ? 0 : durationSec,
                        Size = new FileInfo(dst).Length,
                        AddedAt = DateTime.UtcNow.Ticks / 10000
                    };
                    Tracks.Insert(0, entry);
                    SaveUnlocked();
                    if (old != null) DeleteFiles(old.Id);
                    return entry;
                }
            }
            catch (Exception ex)
            {
                error = "Хадгалж чадсангүй: " + ex.Message;
                return null;
            }
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !SafeId.IsMatch(id)) return false;
            lock (sync)
            {
                var t = Tracks.FirstOrDefault(x => x.Id == id);
                if (t == null) return false;
                Tracks.Remove(t);
                DeleteFiles(id);
                SaveUnlocked();
                return true;
            }
        }

        static void DeleteFiles(string id)
        {
            foreach (var p in new[] { AudioPath(id), CoverPath(id) })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
        }

        // Opens Explorer with the captured audio selected. IDs are validated against the same pattern used on load.
        public static bool RevealInExplorer(string id)
        {
            if (string.IsNullOrEmpty(id) || !SafeId.IsMatch(id)) return false;
            string path = AudioPath(id);
            try
            {
                if (!File.Exists(path)) return false;
                var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"");
                psi.UseShellExecute = true;
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        public static void Save()
        {
            lock (sync) SaveUnlocked();
        }

        static void SaveUnlocked()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                string tmp = ManifestPath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(Tracks));
                File.Copy(tmp, ManifestPath, true);
                try { File.Delete(tmp); } catch { }
            }
            catch { }
        }

        // DTO pushed into the offline player page. File names are derived from validated ids only.
        public static List<Dictionary<string, object>> ForPlayer()
        {
            var outp = new List<Dictionary<string, object>>();
            lock (sync)
            {
                foreach (var t in Tracks.OrderByDescending(x => x.AddedAt))
                {
                    outp.Add(new Dictionary<string, object>
                    {
                        { "id", t.Id }, { "title", t.Title }, { "artist", t.Artist },
                        { "file", t.Id + ".webm" },
                        { "cover", File.Exists(CoverPath(t.Id)) ? t.Id + ".jpg" : "" },
                        { "duration", t.Duration }, { "size", t.Size }, { "addedAt", t.AddedAt }
                    });
                }
            }
            return outp;
        }

        public static bool DownloadCover(string url, string id)
        {
            try
            {
                if (string.IsNullOrEmpty(url) || !SafeId.IsMatch(id)) return false;
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return false;

                var req = (HttpWebRequest)WebRequest.Create(u);
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.AllowAutoRedirect = true;
                req.UserAgent = "Mozilla/5.0 SpotMini";
                byte[] data;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    if (s == null) return false;
                    var buf = new byte[32768];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (ms.Length + n > 4 * 1024 * 1024) return false;
                        ms.Write(buf, 0, n);
                    }
                    data = ms.ToArray();
                }
                if (data.Length < 64) return false;
                using (var srcMs = new MemoryStream(data))
                using (var img = Image.FromStream(srcMs))
                using (var bmp = new Bitmap(img))
                {
                    int max = 640;
                    int w = bmp.Width, h = bmp.Height;
                    if (w > max || h > max)
                    {
                        double k = Math.Min((double)max / w, (double)max / h);
                        w = Math.Max(1, (int)Math.Round(w * k));
                        h = Math.Max(1, (int)Math.Round(h * k));
                    }
                    using (var scaled = new Bitmap(w, h))
                    {
                        using (var g = Graphics.FromImage(scaled))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.DrawImage(bmp, 0, 0, w, h);
                        }
                        string tmp = Path.Combine(Dir, id + ".cover.tmp");
                        scaled.Save(tmp, ImageFormat.Jpeg);
                        string final = CoverPath(id);
                        try { if (File.Exists(final)) File.Delete(final); File.Move(tmp, final); }
                        catch { try { File.Delete(tmp); } catch { } return false; }
                    }
                }
                return File.Exists(CoverPath(id));
            }
            catch { return false; }
        }

        public static void EnsureDir()
        {
            try { Directory.CreateDirectory(Dir); } catch { }
        }
    }

    // Owns the active capture, receives page messages, and feeds the title-bar badge.
    static class OfflineManager
    {
        class Capture
        {
            public string Token = "", TempPath = "";
            public string Title = "", Artist = "", CoverUrl = "";
            public double DurationSec;
            public FileStream Fs;
            public long Bytes;
            public double Ratio;
            public DateTime StartedUtc;
        }

        static Capture cap;
        static string notice = "";
        static bool noticeError;
        static DateTime noticeUntil = DateTime.MinValue;
        static readonly object sync = new object();
        public static event Action Changed;

        public static bool IsActive { get { lock (sync) return cap != null; } }
        public static double Progress { get { lock (sync) return cap == null ? 0 : Math.Max(0, Math.Min(1, cap.Ratio)); } }
        public static bool ShouldAnimateTitle { get { lock (sync) return cap != null || DateTime.UtcNow < noticeUntil; } }
        public static string BadgeText
        {
            get
            {
                lock (sync)
                {
                    if (cap != null) return "⬇ " + ((int)Math.Round(Progress * 100)) + "%";
                    if (notice.Length > 0 && DateTime.UtcNow < noticeUntil) return notice;
                    return "";
                }
            }
        }
        public static bool BadgeIsError { get { lock (sync) return noticeError; } }

        public static void Load() { OfflineStore.Load(); }

        static void FireChanged()
        {
            try { if (Changed != null) Changed(); } catch { }
        }

        static void SetNotice(string text, bool error)
        {
            lock (sync) { notice = text ?? ""; noticeError = error; noticeUntil = DateTime.UtcNow.AddSeconds(4.5); }
            FireChanged();
        }

        public static void Notify(MainForm f, string text, bool error)
        {
            SetNotice(text, error);
            try { if (f != null) f.BenchNotice(text, error); } catch { }
            if (f != null) { try { f.InvalidateTitle(); } catch { } }
        }

        public static string Status()
        {
            lock (sync)
            {
                if (cap == null) return "idle";
                return "capturing " + (int)Math.Round(cap.Ratio * 100) + "%";
            }
        }

        // Title-bar download button / Ctrl+D / tray item.
        public static void ToggleDownload(MainForm f)
        {
            if (f == null || f.Web == null || f.Web.CoreWebView2 == null)
            {
                Notify(f, "⚠ Хуудас ачаалагдаагүй байна", true);
                return;
            }
            try
            {
                if (IsActive)
                {
                    f.Web.CoreWebView2.ExecuteScriptAsync("window.__offline&&window.__offline.cancel()");
                }
                else
                {
                    f.Web.CoreWebView2.ExecuteScriptAsync("window.__offline&&window.__offline.start()");
                }
            }
            catch (Exception ex) { Notify(f, "⚠ " + ex.Message, true); }
        }

        public static void AbortCapture(MainForm f, string message, bool showNotice)
        {
            Capture old;
            lock (sync)
            {
                old = cap;
                cap = null;
                if (old != null)
                {
                    try { if (old.Fs != null) old.Fs.Dispose(); } catch { }
                    try { if (File.Exists(old.TempPath)) File.Delete(old.TempPath); } catch { }
                }
            }
            if (old != null)
            {
                if (showNotice) Notify(f, "⚠ " + message, true);
                else FireChanged();
            }
        }

        public static void AbortCapture(MainForm f, string message) { AbortCapture(f, message, true); }

        public static void Shutdown(MainForm f) { AbortCapture(f, "", false); }

        public static void HandlePageMessage(MainForm f, Dictionary<string, object> d)
        {
            string ev = S(d, "event");
            string token = S(d, "token");
            try
            {
                switch (ev)
                {
                    case "begin": OnBegin(f, d, token); break;
                    case "chunk": OnChunk(f, token, S(d, "b64")); break;
                    case "progress": OnProgress(f, token, D(d, "ratio")); break;
                    case "finish": OnFinish(f, token, D(d, "durationSec")); break;
                    case "cancel": OnCancel(f, token, S(d, "message")); break;
                    case "error": OnPageError(f, token, S(d, "message")); break;
                }
            }
            catch (Exception ex)
            {
                AbortCapture(f, "Алдаа: " + ex.Message, true);
                try { if (f != null && f.Web != null && f.Web.CoreWebView2 != null) f.Web.CoreWebView2.ExecuteScriptAsync("window.__offline&&window.__offline.cancel()"); } catch { }
            }
        }

        static void OnBegin(MainForm f, Dictionary<string, object> d, string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 80) return;
            AbortCapture(f, "", false);
            try { OfflineStore.EnsureDir(); } catch { }
            string temp = Path.Combine(OfflineStore.Dir, "cap_" + Guid.NewGuid().ToString("N") + ".part");
            FileStream fs = null;
            try
            {
                fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            }
            catch
            {
                Notify(f, "⚠ Файл үүсгэж чадсангүй", true);
                try { if (f != null && f.Web != null && f.Web.CoreWebView2 != null) f.Web.CoreWebView2.ExecuteScriptAsync("window.__offline&&window.__offline.cancel()"); } catch { }
                return;
            }
            var c = new Capture
            {
                Token = token, TempPath = temp, Fs = fs,
                Title = S(d, "title"), Artist = S(d, "artist"), CoverUrl = S(d, "cover"),
                DurationSec = D(d, "durationSec"), Ratio = 0, StartedUtc = DateTime.UtcNow
            };
            if (string.IsNullOrWhiteSpace(c.Title)) c.Title = "Тодорхойгүй дуу";
            if (double.IsNaN(c.DurationSec) || double.IsInfinity(c.DurationSec) || c.DurationSec <= 0) c.DurationSec = 0;
            lock (sync) { cap = c; notice = "⬇ Татаж байна…"; noticeError = false; noticeUntil = DateTime.MinValue; }
            FireChanged();
            try { if (f != null) f.InvalidateTitle(); } catch { }
        }

        static Capture Match(string token)
        {
            lock (sync) return (cap != null && cap.Token == token) ? cap : null;
        }

        static void OnChunk(MainForm f, string token, string b64)
        {
            var c = Match(token);
            if (c == null || string.IsNullOrEmpty(b64)) return;
            byte[] data;
            try { data = Convert.FromBase64String(b64); }
            catch { AbortPageCapture(f, c, "Бичлэгийн өгөгдөл гэмтсэн"); return; }
            try
            {
                c.Fs.Write(data, 0, data.Length);
                c.Bytes += data.Length;
            }
            catch (Exception ex) { AbortPageCapture(f, c, "Файл бичих алдаа: " + ex.Message); }
        }

        static void OnProgress(MainForm f, string token, double ratio)
        {
            var c = Match(token);
            if (c == null) return;
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) return;
            c.Ratio = Math.Max(0, Math.Min(1, ratio));
            FireChanged();
        }

        static void OnFinish(MainForm f, string token, double durationSec)
        {
            Capture c = Match(token);
            if (c == null) return;
            try { c.Fs.Flush(); } catch { }
            try { c.Fs.Dispose(); } catch { }
            c.Fs = null;
            lock (sync) { cap = null; }

            string error;
            var entry = OfflineStore.AddCompleted(c.TempPath, c.Title, c.Artist, c.DurationSec > 0 ? c.DurationSec : durationSec, out error);
            if (entry == null)
            {
                try { if (File.Exists(c.TempPath)) File.Delete(c.TempPath); } catch { }
                Notify(f, "⚠ " + (error ?? "Хадгалж чадсангүй"), true);
                return;
            }

            string cleanTitle = entry.Title.Length > 26 ? entry.Title.Substring(0, 25) + "…" : entry.Title;
            Notify(f, "✓ " + cleanTitle + " татагдлаа", false);
            try { if (f != null) f.AfterOfflineChanged(); } catch { }

            // Cover art is fetched off the UI thread; refresh the offline window once it lands.
            string coverUrl = c.CoverUrl;
            string id = entry.Id;
            if (!string.IsNullOrEmpty(coverUrl))
            {
                Task.Run(() =>
                {
                    bool ok = OfflineStore.DownloadCover(coverUrl, id);
                    if (!ok) return;
                    try
                    {
                        if (f != null && !f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke(new Action(() => { try { f.AfterOfflineChanged(); } catch { } }));
                    }
                    catch { }
                });
            }
        }

        static void OnCancel(MainForm f, string token, string message)
        {
            Capture c = Match(token);
            if (c == null) return;
            try { if (c.Fs != null) c.Fs.Dispose(); } catch { }
            c.Fs = null;
            try { if (File.Exists(c.TempPath)) File.Delete(c.TempPath); } catch { }
            lock (sync) { cap = null; }
            if (!string.IsNullOrEmpty(message))
                Notify(f, "⚠ " + message, true);
            else
                Notify(f, "⚠ Татгалт цуцлагдлаа", true);
            try { if (f != null) f.InvalidateTitle(); } catch { }
        }

        static void OnPageError(MainForm f, string token, string message)
        {
            var c = Match(token);
            if (c != null) { AbortPageCapture(f, c, string.IsNullOrEmpty(message) ? "Алдаа гарлаа" : message); return; }
            if (!string.IsNullOrEmpty(message)) Notify(f, "⚠ " + message, true);
        }

        static void AbortPageCapture(MainForm f, Capture c, string message)
        {
            try { if (c.Fs != null) c.Fs.Dispose(); } catch { }
            c.Fs = null;
            try { if (File.Exists(c.TempPath)) File.Delete(c.TempPath); } catch { }
            lock (sync) { if (cap == c) cap = null; }
            Notify(f, "⚠ " + message, true);
            try { if (f != null && f.Web != null && f.Web.CoreWebView2 != null) f.Web.CoreWebView2.ExecuteScriptAsync("window.__offline&&window.__offline.cancel()"); } catch { }
        }

        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
        static double D(Dictionary<string, object> d, string k)
        {
            object v; double r;
            if (d.TryGetValue(k, out v) && v != null && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out r)) return r;
            return 0;
        }

        // Injected at document creation. Tracks the detached media element, and on demand rewinds, attaches the
        // Web Audio tap, records WebM/Opus, and streams chunks to C#. Idempotent: window.__offline guards re-entry.
        public const string Js = """
(() => {
  if (window.top !== window.self) return;
  if (window.__offline) return;

  const media = [];
  const track = m => {
    if (!m || !(m instanceof HTMLMediaElement)) return m;
    const i = media.indexOf(m);
    if (i >= 0) media.splice(i, 1);
    media.push(m);
    while (media.length > 24) media.shift();
    return m;
  };
  const MP = HTMLMediaElement.prototype;
  const origPlay = MP.play;
  MP.play = function() { track(this); return origPlay.apply(this, arguments); };
  try {
    const origCreate = document.createElement.bind(document);
    document.createElement = function(tag) {
      const el = origCreate.apply(document, arguments);
      if (/^(audio|video)$/i.test(String(tag))) track(el);
      return el;
    };
    const origCreateNS = document.createElementNS.bind(document);
    document.createElementNS = function(ns, tag) {
      const el = origCreateNS.apply(document, arguments);
      if (/^(audio|video)$/i.test(String(tag))) track(el);
      return el;
    };
    const OA = window.Audio;
    if (OA) {
      const WA = function() { const el = new OA(...arguments); track(el); return el; };
      WA.prototype = OA.prototype;
      Object.setPrototypeOf(WA, OA);
      window.Audio = WA;
    }
  } catch (e) {}

  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const q = s => { try { return document.querySelector(s); } catch (e) { return null; } };
  const txt = s => { const e = q(s); return e ? (e.textContent || '').trim() : ''; };
  const playBtn = () => q('[data-testid="control-button-playpause"]');
  const btnPaused = () => {
    const b = playBtn();
    const l = b ? (b.getAttribute('aria-label') || '') : '';
    return /play|тогл/i.test(l) && !/pause|түр|зогс/i.test(l);
  };
  const parseSecs = t => {
    if (!t) return 0;
    let s = 0;
    String(t).trim().split(':').forEach(p => { const n = parseInt(p, 10); if (!isNaN(n)) s = s * 60 + n; });
    return s;
  };
  const activeVideo = any => {
    let best = null, bestScore = -1;
    for (let i = media.length - 1; i >= 0; i--) {
      const m = media[i];
      if (!m || m.tagName !== 'VIDEO') continue;
      if (!(m.readyState >= 1) || !(m.duration > 1) || !isFinite(m.duration)) continue;
      let score = 0;
      if (!m.paused && !m.ended) score += 10000;
      score += Math.min(500, m.currentTime) + (m.readyState >= 2 ? 500 : 0);
      if (score > bestScore) { bestScore = score; best = m; }
    }
    if (!best && any) {
      for (let i = media.length - 1; i >= 0; i--) if (media[i] && media[i].tagName === 'VIDEO') return media[i];
    }
    return best;
  };
  const isAd = () => {
    try {
      const bar = q('[data-testid="now-playing-bar"]');
      if (bar && bar.getAttribute('data-testadtype') === 'ad-type-ad') return true;
      if (window.__ab && window.__ab.stats && window.__ab.stats().active) return true;
    } catch (e) {}
    return false;
  };
  const readMeta = () => {
    const w = q('[data-testid="now-playing-widget-v2"]') || q('[data-testid="now-playing-widget"]');
    let title = txt('[data-testid="context-item-link"]') || txt('[data-testid="context-item-info-title"]');
    let artist = txt('[data-testid="now-playing-widget-v2-byline"]');
    if (!artist) {
      const links = document.querySelectorAll('[data-testid="context-item-info-subtitles"] a, [data-testid="context-item-info-artist"]');
      if (links.length) artist = Array.from(new Set(Array.from(links).map(x => x.textContent.trim()).filter(Boolean))).join(', ');
      else artist = txt('[data-testid="context-item-info-subtitles"]');
    }
    let cover = '';
    const ms = navigator.mediaSession;
    const md = ms && ms.metadata;
    if (md) {
      if (!title) title = md.title || '';
      if (!artist) artist = md.artist || '';
      if (md.artwork && md.artwork.length) {
        let bestArt = null, bestArea = -1;
        for (const a of md.artwork) {
          const m = /(\d+)x(\d+)/.exec(a.sizes || '');
          const area = m ? parseInt(m[1], 10) * parseInt(m[2], 10) : 0;
          if (area >= bestArea) { bestArt = a; bestArea = area; }
        }
        if (bestArt && bestArt.src) cover = bestArt.src;
      }
    }
    if (!cover) {
      const img = (w && w.querySelector('img')) || q('[data-testid="cover-art-image"]');
      if (img) cover = img.currentSrc || img.src || '';
    }
    const v = activeVideo(true);
    const durTxt = txt('[data-testid="playback-duration"]');
    let durationSec = 0;
    if (v && isFinite(v.duration) && v.duration > 1) durationSec = v.duration;
    else durationSec = parseSecs(durTxt);
    return { title: (title || '').trim(), artist: (artist || '').trim(), cover: (cover || '').trim(), durationSec };
  };
  const domKey = () => {
    const t = txt('[data-testid="context-item-link"]') || txt('[data-testid="context-item-info-title"]');
    const a = txt('[data-testid="now-playing-widget-v2-byline"]') || txt('[data-testid="context-item-info-subtitles"]');
    return t + '|' + a;
  };

  const postEv = (event, data) => {
    try {
      window.chrome.webview.postMessage(JSON.stringify(Object.assign({ type: 'offline', event: event }, data || {})));
    } catch (e) {}
  };
  const toB64 = buf => {
    const bytes = new Uint8Array(buf);
    let bin = '';
    const CH = 0x8000;
    for (let i = 0; i < bytes.length; i += CH) bin += String.fromCharCode.apply(null, bytes.subarray(i, i + CH));
    return btoa(bin);
  };

  let tap = null;
  const closeTap = () => {
    if (!tap) return;
    try { tap.ac.close(); } catch (e) {}
    tap = null;
  };
  const ensureTap = async v => {
    if (tap && tap.video === v) {
      if (tap.ac.state === 'suspended') { try { await tap.ac.resume(); } catch (e) {} }
      if (tap.ac.state !== 'running') throw new Error('Аудио систем ажиллахгүй байна');
      return tap;
    }
    closeTap();
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) throw new Error('AudioContext байхгүй');
    const ac = new AC();
    if (ac.state === 'suspended') {
      try { await Promise.race([ac.resume(), sleep(900)]); } catch (e) {}
    }
    if (ac.state !== 'running') {
      try { ac.close(); } catch (e) {}
      throw new Error('Аудио систем ажиллахгүй байна. Spotify дээр нэг удаа дарж тоглуулна уу');
    }
    const src = ac.createMediaElementSource(v);
    // Monitor path: preserve the user's current element volume exactly.
    src.connect(ac.destination);
    const capGain = ac.createGain();
    capGain.gain.value = 1 / Math.max(0.05, v.volume || 1);
    src.connect(capGain);
    tap = { video: v, ac: ac, src: src, capGain: capGain };
    return tap;
  };

  let cap = null;
  let starting = false;
  const cleanupState = state => {
    if (state.timer) { clearInterval(state.timer); state.timer = 0; }
    try { if (state.video && state.onEnded) state.video.removeEventListener('ended', state.onEnded); } catch (e) {}
    if (tap && state.dest) { try { tap.capGain.disconnect(state.dest); } catch (e) {} }
    if (state.dest) { try { state.dest.stream.getTracks().forEach(t => t.stop()); } catch (e) {} }
  };
  const stopRecorder = (state, kind, reason, message) => {
    if (!state || state.stopping || state.done) return;
    state.stopping = true;
    state.kind = kind;
    state.reason = reason || '';
    state.errMessage = message || '';
    const finishNow = () => {
      if (state.done) return;
      state.done = true;
      cleanupState(state);
      if (cap === state) cap = null;
      if (state.kind === 'finish') {
        postEv('finish', { token: state.token, durationSec: state.totalSec || state.meta.durationSec || 0 });
      } else {
        postEv('cancel', { token: state.token, reason: state.reason, message: state.errMessage || '' });
      }
    };
    state.onStopFinal = finishNow;
    try {
      if (state.rec.state !== 'inactive') state.rec.stop();
      else finishNow();
    } catch (e) { finishNow(); }
  };
  const cancelActive = reason => {
    starting = false;
    if (cap) stopRecorder(cap, 'cancel', reason || 'user', '');
  };
  const finishActive = (state, reason) => stopRecorder(state, 'finish', reason || 'complete', '');
  const failActive = (state, reason, message) => stopRecorder(state, 'cancel', reason || 'error', message || 'Алдаа гарлаа');

  const tick = state => {
    if (!state || cap !== state || state.stopping) return;
    const v = state.video;
    const now = performance.now();
    try {
      if (tap && tap.video === v) tap.capGain.gain.value = 1 / Math.max(0.05, v.volume || 1);
    } catch (e) {}
    if (!state.started) {
      if (v.paused) {
        if (now - state.resumeAt > 2800) failActive(state, 'not-playing', 'Тоглуулж эхлэхэд алдаа гарлаа');
        return;
      }
      state.started = true;
      state.startedAt = now;
    }
    if (v.paused && !v.ended) {
      // The web player drops to paused for a beat on stream handoff; only a sustained pause is the user stopping it.
      if (!state.pauseAt) state.pauseAt = now;
      if (now - state.pauseAt >= 1100) { failActive(state, 'paused', 'Тоглуулалт зогссон тул татгалт цуцлагдлаа'); return; }
      return;
    }
    state.pauseAt = 0;
    if (isAd()) { failActive(state, 'ad', 'Зар эхэлсэн тул татгалт цуцлагдлаа'); return; }
    const total = (isFinite(v.duration) && v.duration > 1) ? v.duration : (state.totalSec || 0);
    if (total > 0) {
      const remain = total - v.currentTime;
      if (v.ended || remain <= 0.3) { finishActive(state, 'complete'); return; }
      const ratio = Math.max(0, Math.min(1, v.currentTime / total));
      if (ratio - state.lastRatio >= 0.005 || ratio < state.lastRatio) {
        state.lastRatio = ratio;
        postEv('progress', { token: state.token, ratio: ratio, sec: v.currentTime });
      }
    }
    if (now - state.lastKeyAt > 350) {
      state.lastKeyAt = now;
      const k = domKey();
      if (k && k !== '|' && state.key && k !== state.key && v.currentTime > 1.2) {
        failActive(state, 'track-changed', 'Дуу солигдсон тул татгалт цуцлагдлаа');
        return;
      }
    }
  };

  const startDownload = async () => {
    if (cap) { cancelActive('user'); return { ok: true, canceled: true }; }
    if (starting) return { ok: false, busy: true };
    starting = true;
    try {
      if (isAd()) throw new Error('Зар тоглож байна. Түр хүлээгээд дахин оролдоно уу');
      let v = activeVideo(false);
      if (!v) {
        // Nothing loaded yet: try starting whatever is queued, then wait for the real media element.
        const b = playBtn();
        if (b) { try { b.click(); } catch (e) {} }
        for (let i = 0; i < 40 && starting && !v; i++) { await sleep(100); v = activeVideo(false); }
      }
      if (!starting) return { ok: false, canceled: true };
      if (!v) throw new Error('Тоглож буй дуу олдсонгүй. Spotify дээрээс дуу сонгоод тоглуулна уу');

      let meta = readMeta();
      if (!meta.title) throw new Error('Дууны мэдээлэл олдсонгүй');

      // Pause through the player's own control so React state stays in sync.
      if (!v.paused) {
        const b = playBtn();
        if (b && !btnPaused()) b.click(); else { try { v.pause(); } catch (e) {} }
        for (let i = 0; i < 30 && !v.paused; i++) await sleep(60);
        if (!v.paused) { try { v.pause(); } catch (e) {} await sleep(120); }
      }
      if (!starting) return { ok: false, canceled: true };

      // Rewind to the top through the injected app helper (the input range works even while paused).
      if (window.__sm && typeof window.__sm.seek === 'function') window.__sm.seek(0);
      for (let i = 0; i < 28; i++) { await sleep(60); if (v.currentTime <= 0.6) break; }
      if (v.currentTime > 1.6) { try { v.currentTime = 0; } catch (e) {} await sleep(180); }
      if (!starting) return { ok: false, canceled: true };
      if (v.currentTime > 2.2) throw new Error('Дууг эхнээс нь эргүүлж чадсангүй');

      meta = readMeta();
      if (!meta.title) throw new Error('Дууны мэдээлэл олдсонгүй');
      if (isAd()) throw new Error('Зар тоглож байна. Түр хүлээгээд дахин оролдоно уу');

      const t = await ensureTap(v);
      if (!starting) return { ok: false, canceled: true };

      if (!window.MediaRecorder) throw new Error('MediaRecorder дэмжигдэхгүй');
      const mime = ['audio/webm;codecs=opus', 'audio/webm'].find(m => MediaRecorder.isTypeSupported(m)) || '';
      if (!mime) throw new Error('WebM/Opus бичлэг дэмжигдэхгүй');

      const dest = t.ac.createMediaStreamDestination();
      t.capGain.connect(dest);
      let rec;
      try {
        rec = new MediaRecorder(dest.stream, { mimeType: mime, audioBitsPerSecond: 192000 });
      } catch (e) {
        try { t.capGain.disconnect(dest); } catch (x) {}
        try { dest.stream.getTracks().forEach(tr => tr.stop()); } catch (x) {}
        throw new Error('Бичлэг эхлүүлж чадсангүй');
      }

      const token = Date.now().toString(36) + Math.random().toString(36).slice(2, 8);
      const totalSec = (isFinite(v.duration) && v.duration > 1) ? v.duration : meta.durationSec;
      const state = {
        token: token, video: v, rec: rec, dest: dest, meta: meta,
        key: meta.title + '|' + meta.artist,
        totalSec: totalSec, started: false, startedAt: 0, resumeAt: performance.now(), pauseAt: 0,
        lastRatio: -1, lastKeyAt: 0, pending: [], stopping: false, done: false,
        kind: '', reason: '', errMessage: '', timer: 0, onEnded: null, onStopFinal: null, chunkError: false
      };
      rec.ondataavailable = ev => {
        if (!ev.data || !ev.data.size) return;
        const p = ev.data.arrayBuffer().then(buf => {
          postEv('chunk', { token: token, b64: toB64(buf) });
        }).catch(() => { state.chunkError = true; });
        state.pending.push(p);
      };
      rec.onerror = () => { failActive(state, 'recorder', 'Бичлэгийн алдаа гарлаа'); };
      rec.onstop = async () => {
        if (state.timer) { clearInterval(state.timer); state.timer = 0; }
        try { await Promise.all(state.pending); } catch (e) {}
        if (state.chunkError && state.kind === 'finish') { state.kind = 'cancel'; state.errMessage = 'Бичлэгийн өгөгдөл гэмтсэн'; }
        if (state.onStopFinal) state.onStopFinal();
      };
      cap = state;
      starting = false;
      try { rec.start(500); }
      catch (e) {
        cap = null;
        try { t.capGain.disconnect(dest); } catch (x) {}
        try { dest.stream.getTracks().forEach(tr => tr.stop()); } catch (x) {}
        throw new Error('Бичлэг эхлүүлж чадсангүй');
      }
      postEv('begin', {
        token: token, title: meta.title, artist: meta.artist, cover: meta.cover,
        durationSec: totalSec > 0 ? totalSec : 0
      });
      state.onEnded = () => { if (cap === state && state.started) finishActive(state, 'complete'); };
      v.addEventListener('ended', state.onEnded);
      // Only click when the element is actually paused: a rewind can leave playback already running, and a blind
      // click on the toggle would pause it again. If the button label disagrees with the element, drive play() directly.
      if (v.paused) {
        const rb = playBtn();
        if (rb && btnPaused()) { try { rb.click(); } catch (e) {} }
        else { try { const pr = v.play(); if (pr && pr.catch) pr.catch(() => {}); } catch (e) {} }
      }
      state.resumeAt = performance.now();
      state.timer = setInterval(() => tick(state), 100);
      tick(state);
      return { ok: true, token: token };
    } catch (e) {
      starting = false;
      const msg = (e && e.message) ? e.message : String(e);
      postEv('error', { message: msg });
      return { ok: false, error: msg };
    }
  };

  window.__offline = {
    start: startDownload,
    cancel: () => {
      if (starting) { starting = false; postEv('cancel', { token: '', reason: 'user', message: '' }); return 'stopping'; }
      if (cap) { cancelActive('user'); return 'canceling'; }
      return 'idle';
    },
    status: () => ({
      active: !!cap, starting: starting,
      ratio: cap && cap.totalSec ? (cap.video.currentTime / cap.totalSec) : 0,
      title: cap ? cap.meta.title : '',
      media: media.length, hasTap: !!tap
    })
  };
})();
""";
    }
}
