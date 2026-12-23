# SpotMini

A tiny, native Windows desktop shell for the Spotify Web Player — built with C# (.NET Framework 4.8), WinForms and Microsoft Edge WebView2. Frameless window, no Electron, one ~400 KB executable.

> [Монгол хэлээр доор уншина уу ↓](#монгол-хэлээр)

## Download

Prebuilt Windows x64 binaries are attached to the [latest release](https://github.com/snul-l/SpotMini/releases/latest):

1. Download `SpotMini-v1.1.0-win-x64.zip` and extract it anywhere.
2. Run `SpotMini.exe` (requires the Microsoft Edge WebView2 Runtime — already present on Windows 11 and most Windows 10 machines).
3. Sign in to Spotify in the window that opens.

## Features

- **Ad blocker** — two layers: network requests to ad/tracker hosts and Spotify's ad config/manifest endpoints are refused, and in-page audio ad breaks are muted and skipped while ad slots are hidden.
- **Offline capture & player** — download the track that is currently playing into `WebM/Opus` (192 kbps) with its cover art, then play it back from a built-in offline library without a network connection. The library has live search (title + artist, multi-term), five sort modes, shuffle, repeat all/one/off, reveal-in-folder, rewind, seek and delete. Sort, shuffle/repeat, volume and the last played track are remembered across restarts.
- **Zen Lyrics** — full-screen lyrics view with time-synced lines fetched from [LRCLIB](https://lrclib.net), album art and a palette taken from the cover.
- **Mini Wrapped** — local listening statistics computed from your own play history (top tracks, artists, listening time) with no account or server.
- **Mini Player** — compact card player and a spinning **Vinyl / Turntable** mode.
- **Dynamic Island** — animated notch-style overlay for track changes, volume and notices.
- **Screen Ambilight** — desktop-edge glow sampled from the current cover art's dominant colours.
- **Vibing Cat** — a small vector cat that bobs to the beat and sleeps when playback pauses.
- **Smart Auto-Ducking** — lowers SpotMini's volume automatically when YouTube, Discord or another app starts playing audio, then restores it (WASAPI loopback detection).
- **Sleep timer** — 15/30/45/60 minutes or "end of current track".
- **Tray icon, global hotkeys, custom title bar** with play/pause, next/prev, like, volume, mini player, lyrics, download and offline library buttons.

## Hotkeys

| Keys | Action |
| --- | --- |
| `Ctrl+D` | Download the current track / cancel capture |
| `Ctrl+O` | Open the offline library |
| `Ctrl+M` | Mini Player |
| `Ctrl+L` | Zen Lyrics |
| `Ctrl+W` | Mini Wrapped |
| `Ctrl+R` / `F5` | Reload the player |
| `Ctrl+Alt+Space` | Play / pause (global) |
| `Ctrl+Alt+Right` / `Left` | Next / previous track (global) |
| `Ctrl+Alt+Up` / `Down` | Volume up / down (global) |
| `Ctrl+Alt+M` | Toggle Mini Player (global) |
| `Ctrl+Alt+L` | Toggle Zen Lyrics (global) |
| `Ctrl+Alt+H` | Like the current track (global) |
| `Ctrl+Alt+D` | Download the current track (global) |
| `Ctrl+Alt+O` | Open the offline library (global) |

### Offline player

These work inside the «SpotMini — Offline» window when no text field is focused.

| Keys | Action |
| --- | --- |
| `Space` | Play / pause |
| `Ctrl+←` / `Ctrl+→` | Previous / next track |
| `←` / `→` | Seek −5 s / +5 s |
| `Shift+←` / `Shift+→` | Seek −15 s / +15 s |
| `↑` / `↓` | Volume +5% / −5% |
| `M` | Mute / unmute |
| `S` | Shuffle on / off |
| `R` | Cycle repeat: all → one → off |
| `/` or `Ctrl+F` | Focus search |
| `Esc` | Clear search, then leave the field |
| `Enter` (in search) | Play the first matching track |

## How it works

| File | Role |
| --- | --- |
| `src/SpotMini.cs` | Main frameless window, tray icon, hotkeys, WebView2 setup and the injected page bridge (`window.__sm`). |
| `src/Offline.cs` | Offline store (`%LOCALAPPDATA%\SpotMini\Offline`), capture state machine and the injected capture script. Audio is tapped with `createMediaElementSource` → `MediaStreamAudioDestinationNode` → `MediaRecorder`; chunks are streamed to C# over `postMessage`. |
| `src/OfflinePlayer.cs` | Frameless offline library/player window hosted on the `spotmini.offline` WebView2 virtual host. |
| `src/AdBlock.cs` | Network request filter + in-page ad-break muting/skipping. |
| `src/AudioEngine.cs` | WASAPI loopback peak meter and smart auto-ducking. |
| `src/Overlays.cs` | Dynamic Island, Screen Ambilight and layered-window helpers. |
| `src/MiniPlayer.cs` | Mini Player card and spinning vinyl modes. |
| `src/ZenAndWrapped.cs` | Zen Lyrics (LRCLIB client + overlay) and Mini Wrapped statistics. |
| `src/SharedServices.cs` | Cover art cache, palette extraction, Vibing Cat renderer, listening stats tracker. |
| `build.ps1` | Restores the WebView2 SDK NuGet package and compiles `bin\SpotMini.exe` with Roslyn `csc.exe` (two passes: build, render icon, rebuild). |

## Building

Requirements:

- Windows 10/11 x64
- .NET Framework 4.8 (ships with Windows 10/11)
- Roslyn `csc.exe` from Visual Studio Build Tools (the "MSBuild" / .NET desktop build tools component)
- Microsoft Edge WebView2 Runtime (already present on Windows 11; install the Evergreen Runtime on Windows 10 if needed)

```powershell
git clone https://github.com/snul-l/SpotMini.git
cd SpotMini
.\build.ps1
```

The first run downloads `Microsoft.Web.WebView2` 1.0.4370.26 from NuGet into `lib\wv2` and caches it; the script then builds and embeds the app icon. The result is `bin\SpotMini.exe`.

## Data locations

| Path | Contents |
| --- | --- |
| `%LOCALAPPDATA%\SpotMini\settings.ini` | Window position, feature toggles, WebView2 flags. |
| `%LOCALAPPDATA%\SpotMini\Offline\` | Captured tracks (`*.webm`), covers (`*.jpg`) and `library.json`. |
| `%LOCALAPPDATA%\SpotMini\WebView\` | WebView2 user data (cookies, cache, login session). |

## Notes

- SpotMini is an unofficial wrapper around the Spotify Web Player and is not affiliated with or endorsed by Spotify AB. A Spotify account is required to sign in.
- The offline feature records the audio stream of a track while it plays from start to finish; recordings are saved only on the local machine and are not uploaded anywhere.
- Cover art and lyric metadata come from Spotify's CDN and `lrclib.net`; they belong to their respective owners.

## License

[MIT](LICENSE)

---

## Монгол хэлээр

**SpotMini** нь Spotify Web Player-ийг Windows дээр жижиг, хурдан, натив апп мэт ажиллуулах C# WinForms + WebView2 программа юм.

**Татах:** [Releases](https://github.com/snul-l/SpotMini/releases/latest) хуудаснаас `SpotMini-v1.1.0-win-x64.zip`-ийг татаж задлаад `SpotMini.exe`-г ажиллуулна (WebView2 Runtime шаардлагатай; Windows 11 дээр бэлэн байдаг).

- **Зар блоклогч** — зар, tracker хост болон Spotify-ийн зарын config/манифест хүсэлтийг сүлжээний түвшинд хааж, хуудас доторх зарын дууг mute хийж алгасна.
- **Офлайн татах / сан** — одоо тоглож буй дууг эхнээс нь дуустал `WebM/Opus` (192 kbps) болгож, cover-ийн хамт `%LOCALAPPDATA%\SpotMini\Offline` руу хадгална. «SpotMini — Offline» цонхноос интернэтгүйгээр тоглуулах, seek хийх, дуу устгах боломжтой. Сан дотор нэр/дуучнаар шууд хайх, 5 төрлөөр эрэмбэлэх (шинэ, хуучин, нэр, дуучин, хугацаа), shuffle, давталт (бүгд / нэг дуу / унтраалттай), хавтаснаас нээх товч байгаа бөгөөд сүүлийн тоглосон дуу, эрэмбэ, shuffle/давталт, дууны түвшин дараагийн удаад хадгалагдана.
- **Zen Lyrics (`Ctrl+L`)** — LRCLIB-ээс синхронтой үг татаж, бүтэн дэлгэцийн үг + cover + палитр харуулна.
- **Mini Wrapped (`Ctrl+W`)** — таны сонссон дууны локал статистик (топ дуу, artist, нийт цаг).
- **Mini Player (`Ctrl+M`)** — карт болон эргэлдэх пянз (Vinyl / Turntable) горим.
- **Dynamic Island, Screen Ambilight, Vibing Cat** — дууны хэмнэлдээ амьсгалсан overlay эффектүүд.
- **Smart Auto-Ducking** — YouTube, Discord зэрэг өөр апп дуугарвал SpotMini-ийн дууг өөрөө багасгаж, дараа нь буцааж өргөнө.
- **Унтах цаг** — 15/30/45/60 минут эсвэл «энэ дуу дуусахаар».

**Global hotkey-ууд:** `Ctrl+Alt+Space` (play/pause), `Ctrl+Alt+←/→` (prev/next), `Ctrl+Alt+↑/↓` (volume), `Ctrl+Alt+M` (Mini Player), `Ctrl+Alt+L` (Zen Lyrics), `Ctrl+Alt+H` (like), `Ctrl+Alt+D` (татах), `Ctrl+Alt+O` (offline сан).

**Offline тоглуулагчийн товчлуурууд:** `Space` (play/pause), `Ctrl+←/→` (өмнөх/дараагийн дуу), `←/→` (±5 сек), `Shift+←/→` (±15 сек), `↑/↓` (дуу ±5%), `M` (mute), `S` (shuffle), `R` (давталт: бүгд → нэг → унтраалттай), `/` эсвэл `Ctrl+F` (хайх талбар), `Esc` (хайлт цэвэрлэх), `Enter` (эхний илэрцийг тоглуулах).

**Билд хийх:**

```powershell
git clone https://github.com/snul-l/SpotMini.git
cd SpotMini
.\build.ps1
```

Эхний удаад `Microsoft.Web.WebView2` 1.0.4370.26 NuGet багцыг `lib\wv2` руу татаж, дараа нь `bin\SpotMini.exe`-ийг гаргана. Шаардлага: Windows 10/11 x64, .NET Framework 4.8, Visual Studio Build Tools-ийн Roslyn `csc.exe`, Edge WebView2 Runtime.

SpotMini нь Spotify AB-тай холбоогүй, албан бус wrapper бөгөөд Spotify бүртгэл шаардана. Татсан дуунууд зөвхөн таны компьютер дээр хадгалагдана.

Лиценз: [MIT](LICENSE)
