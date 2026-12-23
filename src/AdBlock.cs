using System;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;

namespace SpotMini
{
    // Ad blocking for the Spotify web player in two layers:
    //   1) network - WebResourceRequested refuses ad/tracker hosts and Spotify's ad config/manifest
    //      paths, which stops an ad break from ever being scheduled for a free account
    //   2) page    - an injected script mutes and skips audio ad breaks and hides ad slots
    static class AdBlock
    {
        public static bool Enabled = true;
        public static int NetBlocked;   // requests refused at the network layer
        public static int AdBreaks;     // audio ad breaks caught and killed in the page
        public static bool AdActive;    // an ad break is being muted right now
        public static event Action Changed;

        public static int Total { get { return NetBlocked + AdBreaks; } }

        // Third-party ad networks. Suffix match, so subdomains come along for free.
        static readonly string[] Hosts =
        {
            "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com",
            "adnxs.com", "adsrvr.org", "amazon-adsystem.com", "criteo.com", "criteo.net",
            "taboola.com", "outbrain.com", "pubmatic.com", "rubiconproject.com", "openx.net",
            "smartadserver.com", "adform.net", "casalemedia.com", "33across.com", "moatads.com",
            "adsafeprotected.com", "imrworldwide.com", "quantserve.com", "scorecardresearch.com",
            "zedo.com", "adcolony.com", "applovin.com", "inmobi.com", "unityads.unity3d.com",
            "advertising.com", "yieldmo.com", "sharethrough.com", "teads.tv", "spotxchange.com",
            "tremorhub.com", "3lift.com", "indexww.com", "loopme.me", "smaato.net", "mgid.com"
        };

        // Spotify serves ad config and ad manifests from spclient.wg.spotify.com and its regional
        // twins (gae2-spclient, ...). Live web player calls /ads/v2/config; the rest are the older
        // and manifest surfaces. Refusing them leaves the player with no ad to schedule.
        static readonly string[] AdPaths =
        {
            "/ads/", "/ad-logic", "/ad-manifest", "/ads-flags", "/ad-event", "/ad_manifest"
        };

        public static IEnumerable<string> Filters
        {
            get
            {
                foreach (var h in Hosts) { yield return "*://*." + h + "/*"; yield return "*://" + h + "/*"; }
                foreach (var p in AdPaths) { yield return "*://*.spotify.com" + p + "*"; yield return "*://spotify.com" + p + "*"; }
            }
        }

        public static bool IsBlocked(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            string h = u.Host.ToLowerInvariant();
            foreach (var d in Hosts)
                if (h == d || h.EndsWith("." + d, StringComparison.Ordinal)) return true;
            if (h == "spotify.com" || h.EndsWith(".spotify.com", StringComparison.Ordinal))
            {
                string p = u.AbsolutePath.ToLowerInvariant();
                foreach (var a in AdPaths) if (p.Contains(a)) return true;
            }
            return false;
        }

        public static void NoteNetwork()
        {
            NetBlocked++;
            if (Changed != null) Changed();
        }

        // Called from the page script: cumulative ad breaks caught, plus live ad state.
        public static void SetStats(int breaks, bool active)
        {
            bool fresh = breaks > AdBreaks;
            AdBreaks = breaks;
            AdActive = active;
            if (Changed != null) Changed();
            if (fresh && OnAdBlocked != null) OnAdBlocked();
        }

        public static event Action OnAdBlocked;

        public static void Apply(CoreWebView2 c)
        {
            if (c == null) return;
            try { c.ExecuteScriptAsync(Js); } catch { }
            try { c.ExecuteScriptAsync("window.__ab&&window.__ab.set(" + (Enabled ? "true" : "false") + ")"); } catch { }
        }

        // Page side. Runs in the top frame only; the player lives there.
        public const string Js = @"
(() => {
  if (window.top !== window.self) return;
  if (window.__ab) return;
  let enabled = true, ad = false, breaks = 0, lastSkip = 0, skipTries = 0;
  const MAX_TRACKED = 24;

  const css = `
    [data-testid=""ad-billboard""], [data-testid=""ad-container""], [data-testid=""ad-slot""],
    [data-testid=""ad-slot-container""], [data-testid=""ad-banner""], [data-testid=""ad-card""],
    [data-testid=""advertiser-name""], [data-testid=""home-ads-container""], [data-testid=""ad-companion-card""],
    .ad-billboard { display: none !important; }
  `;
  const addCss = () => {
    if (!enabled || document.getElementById('__ab_css')) return;
    const s = document.createElement('style'); s.id = '__ab_css'; s.textContent = css;
    (document.head || document.documentElement).appendChild(s);
  };
  addCss(); document.addEventListener('DOMContentLoaded', addCss);

  const q = s => document.querySelector(s);
  const AD_TEXT = /^(advertisement|advertising|advert|реклама|зар|annonce|werbung|anuncio|pubblicit[àa]|publicidad|reklam|广告|広告|광고)$/i;

  // Audio ad detection: the web player stamps data-testadtype on the playbar
  // (ad-type-ad while an audio ad is playing). Legacy selectors stay as fallbacks.
  const audioAd = () => {
    try {
      const bar = q('[data-testid=""now-playing-bar""]');
      if (bar && bar.getAttribute('data-testadtype') === 'ad-type-ad') return true;
      const t = q('[data-testid=""context-item-info-title""]');
      if (t && AD_TEXT.test((t.textContent || '').trim())) return true;
      const link = q('[data-testid=""context-item-link""]');
      if (link) {
        const h = link.getAttribute('href') || '';
        if (/spotify:ad|\/ad\/|\/ads\//i.test(h)) return true;
      }
      const ms = navigator.mediaSession;
      if (ms && ms.metadata && AD_TEXT.test((ms.metadata.title || '').trim())) return true;
      if (q('[data-testid=""now-playing-widget""] [data-testid=""ad-indicator""]')) return true;
    } catch (e) {}
    return false;
  };

  // The player renders its audio into a detached <video> never added to the DOM, so
  // querySelectorAll('audio,video') is blind to it. Capture every media element the
  // page creates or plays via the prototype and factory hooks, bounded to MAX_TRACKED.
  const MP = HTMLMediaElement.prototype;
  const dMuted = Object.getOwnPropertyDescriptor(MP, 'muted');
  const dVol = Object.getOwnPropertyDescriptor(MP, 'volume');
  const tracked = [];
  const saved = new WeakMap();
  const forced = new Set();

  const track = m => {
    if (!m || !(m instanceof HTMLMediaElement)) return m;
    const i = tracked.indexOf(m);
    if (i >= 0) tracked.splice(i, 1);
    tracked.push(m);
    while (tracked.length > MAX_TRACKED) {
      const old = tracked.shift();
      if (!forced.has(old)) saved.delete(old);
    }
    return m;
  };

  // The player writes muted/volume on its own schedule, so a polled mute leaks audio
  // between ticks. Hook the accessors: while a break is live any write is swallowed,
  // and the pre-ad values come back the moment the break ends.
  const forceMute = m => {
    if (!dMuted || !dVol) return;
    if (!saved.has(m)) { saved.set(m, { muted: dMuted.get.call(m), vol: dVol.get.call(m) }); forced.add(m); }
    dMuted.set.call(m, true);
    dVol.set.call(m, 0);
  };
  const restoreAudio = m => {
    const s = saved.get(m); if (!s) return;
    saved.delete(m); forced.delete(m);
    try { if (dMuted) dMuted.set.call(m, s.muted); if (dVol) dVol.set.call(m, s.vol); } catch (e) {}
  };
  if (dMuted && dVol) {
    Object.defineProperty(MP, 'muted', { configurable: true, enumerable: dMuted.enumerable,
      get() { return dMuted.get.call(this); },
      set(v) { dMuted.set.call(this, (ad && enabled) ? true : v); } });
    Object.defineProperty(MP, 'volume', { configurable: true, enumerable: dVol.enumerable,
      get() { return dVol.get.call(this); },
      set(v) { dVol.set.call(this, (ad && enabled) ? 0 : v); } });
  }

  const origPlay = MP.play;
  MP.play = function() {
    track(this);
    if (ad && enabled) { try { forceMute(this); } catch (e) {} }
    return origPlay.apply(this, arguments);
  };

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
  } catch (e) {}
  try {
    const OA = window.Audio;
    if (OA) {
      const WA = function() {
        const el = new OA(...arguments);
        track(el);
        return el;
      };
      WA.prototype = OA.prototype;
      Object.setPrototypeOf(WA, OA);
      window.Audio = WA;
    }
  } catch (e) {}

  const scan = () => {
    const els = document.querySelectorAll('audio, video');
    for (let i = 0; i < els.length; i++) track(els[i]);
  };

  const muteAll = () => {
    scan();
    for (let i = 0; i < tracked.length; i++) { try { forceMute(tracked[i]); } catch (e) {} }
  };
  const unmuteAll = () => {
    for (const m of Array.from(forced)) { try { restoreAudio(m); } catch (e) {} }
  };

  const skip = () => {
    const b = q('[data-testid=""control-button-skip-forward""]');
    if (!b || b.disabled || b.getAttribute('aria-disabled') === 'true') return false;
    b.click();
    return true;
  };

  const post = () => {
    try {
      if (window.chrome && window.chrome.webview)
        window.chrome.webview.postMessage(JSON.stringify({ type: 'adblock', breaks: breaks, active: ad }));
    } catch (e) {}
  };

  const tick = () => {
    try {
      const a = audioAd();
      if (a && !ad) { ad = true; if (enabled) { breaks++; post(); } lastSkip = 0; skipTries = 0; }
      else if (!a && ad) { ad = false; skipTries = 0; if (enabled) post(); }
      if (ad && enabled) {
        muteAll();
        const now = Date.now();
        if (skipTries < 3 && now - lastSkip > 1200) { lastSkip = now; if (skip()) skipTries++; }
      } else {
        unmuteAll();
        if (enabled) scan();
      }
    } catch (e) {}
  };

  // React swaps the bar's attribute on ad transitions; observe it for an instant mute,
  // and keep a slow poll as a fallback for remounts and media created between ticks.
  const observe = () => {
    try {
      const bar = q('[data-testid=""now-playing-bar""]');
      if (!bar || bar.__abObs) return;
      bar.__abObs = true;
      new MutationObserver(tick).observe(bar, { attributes: true, attributeFilter: ['data-testadtype'] });
    } catch (e) {}
  };
  setInterval(() => { observe(); tick(); }, 150);
  observe(); tick();

  window.__ab = {
    on: enabled,
    set: v => {
      enabled = !!v;
      window.__ab.on = enabled;
      if (!enabled) {
        unmuteAll();
        const s = document.getElementById('__ab_css');
        if (s) s.remove();
      } else addCss();
      observe(); tick(); post();
    },
    stats: () => ({ breaks: breaks, active: ad }),
    debug: () => ({
      tracked: tracked.length, forced: forced.size, enabled: enabled, ad: ad,
      media: tracked.map(m => { try { return { tag: m.tagName, attached: m.isConnected, paused: m.paused,
        muted: dMuted ? dMuted.get.call(m) : null, vol: dVol ? dVol.get.call(m) : null,
        ct: Math.round(m.currentTime), dur: m.duration, src: (m.currentSrc || '').slice(0, 48) }; } catch (e) { return null; } })
    })
  };
})();";
    }
}
