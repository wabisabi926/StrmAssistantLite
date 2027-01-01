# Emby StrmAssistant Lite

![logo](StrmAssistant/Properties/thumb.png "logo")

A trimmed fork of the community edition of StrmAssistant, cut down from StrmAssistantPlus 4.0.1.11 and targeting Emby 4.11.0.28 or later only. The goal is "small and focused": keep the core enhancement paths, drop the branches that are expensive to maintain or risky to get wrong.

[中文](README.md)

## Docs

- **Changelog**: [CHANGELOG.md](CHANGELOG.md)
- **Contributing**: [CONTRIBUTING.md](CONTRIBUTING.md)
- **Public API (ratings / ProviderIds)**: [API.md](API.md)
- **Config migration**: [MIGRATIONS.md](MIGRATIONS.md)
- **Install & usage**: [Wiki](https://github.com/sjtuross/StrmAssistant/wiki)

## Version Info

| Item | Value |
|---|---|
| Plugin Version | **1.0.0.9** |
| Minimum Emby Version | **4.11.0.28** (refuses to load below this) |
| Target Framework | .NET 6.0 |
| Architecture | x64 (tested on a real server) / ARM64 (NAS basic deployment passed) |
| Assembly name | `StrmAssistantLite` |
| Config prefix | `StrmAssistantLite*.json` |

> Different PluginId, assembly name and config file names than StrmAssistantPlus, so both can coexist on the same server without overwriting each other. The Chinese search index marker prefix is also `StrmAssistantLite_`, so the two index states never collide.

## Differences from StrmAssistantPlus

Lite removes the following branches from Plus 4.0.1.11, along with their settings, scheduled tasks and frontend entries:

- **Image capture**: screenshots, preview thumbnails, backdrops and the "exclusive extraction mode" that takes over Emby's native ffprobe and image capture.
- **Metadata cache**: the two-layer `override/` + `cache/` structure, its TTL and the cleanup task.
- **Deep delete**: removing files behind strm / symlinks when an item is deleted, plus delete-notification takeover.
- **Media check**: the declaration-level report that cross-checks filenames against extracted media info.
- **Config export/import and the common-task shortcut group**: two redundant entry points removed from the settings page.
- **Legacy version tiers**: no 4.9 / 4.10 adaptation paths; a single 4.11.0.28 baseline.

## What's new in 1.0.0.9

📝 Docs & Build

- Build script gains `-p:StrmAssistantDeploy=false` to explicitly disable auto-deploying local builds into Emby's plugins folder (an empty `-p:StrmAssistantPluginOutputDir=` still fell back to the default local folder)
- Docs: README / README.en gain an "Intro & Credits" feature section, the 6th settings tab and the "Scrape Intro & Credits Markers" task; MIGRATIONS records the intro/credits config and default source-order normalization; CONTRIBUTING fixes the build command and adds the scheduled-task naming convention

## Features

### Startup Speed & Media Info

- **Pre-extract media info**: probes before/after library import so playback starts without waiting for ffprobe
- **ISO and disc folders**: raw ISOs and unwrapped BDMV / VIDEO_TS folders are sampled from the disc title, with MPLS playlist language and chapter parsing; in-process UDF reads on Linux/Docker need no mount or libudfread
- **Media info persistence**: writes `*-mediainfo.json`, with export, restore and clear-then-re-extract support
- **HDR tagging**: detects CUVA dynamic metadata and shows `HDR Vivid`, tags dual-layer Dolby Vision as Profile 7, and can write MaxCLL / MaxFALL and mastering display
- **Exclusion rules**: skip extraction by path keywords or container suffix
- **Automatic catch-up**: fills missing items after each scan and queues failures for retry (3 attempts by default)
- **On-demand extraction**: enqueues items missing streams when the detail page opens, and preloads the next episode during playback
- **Music metadata snapshot**: off by default; when on, song title, album, artists, genres and the primary image can be restored from JSON
- **External tools**: custom ffprobe / ffmpeg paths, including rffmpeg for distributed extraction
- **Item actions**: right-click menus on items and libraries for batch extract / clear media info and clear chapter images

### Multi-Version

- **Automatic merging**: movies merge by folder and series by library by default; cross-library merging requires Global Scope. Strict naming rules are not required
- **Display enhancement**: labels show resolution tier, codec, bitrate and size (e.g. `4K HEVC 46.1Mbps 168.4MB`)
- **Server-side labels**: the same label is written into `MediaSourceInfo.Name`, visible in Kodi, Apple TV and mobile apps
- **Sorting and splitting**: sort by quality, size or path; preview which files would be removed before deleting a whole-season version

### Metadata Enhancement

- **Chinese metadata**: custom TMDb / TVDB fallback languages and priority order, optional blocking of non-fallback overviews, traditional-Chinese preference, and TMDb as the default fetcher for new libraries
- **Community rating**: unified into `CommunityRating` from TMDb or IMDb (mutually exclusive), with a minimum-vote threshold and clear-when-missing. Douban ratings never feed the community rating; they are used only for the badge and ProviderIds output
- **Douban**: badge rating, Kodi ProviderIds output, overview and genres, Chinese cast names and poster fallback are independent options; on-demand refresh is rate-limited, and season matching validates titles with a mapping cache
- **ProviderIds multi-rating output**: writes Douban and MdbList ratings (IMDb / Metacritic / Trakt / Rotten Tomatoes / Letterboxd, etc.) to `ProviderIds` for Kodi skins, skin helpers or third-party tools, without touching the community rating. MdbList switches stay visible but disabled when the API key is empty. See [API.md](API.md) and "ProviderIds multi-rating output" below
- **Episode group scraping**: TMDb episode groups, local episode group JSON and season overview extension
- **Scraping optimization**: season-level episode metadata fetch, optional skip of per-episode fallback and episode images
- **Person enhancement**: season cast import and people refresh
- **Poster & sorting**: original-language poster priority, Pinyin initial sorting, NFO enhancement import, tagline clearing
- **Episode refresh**: refresh by scope, lookback days and library scope, on a trigger or via catch-up mode

#### ProviderIds multi-rating output

`ProviderIds` is a generic Emby key-value store, not a Kodi-only field. Once written, Kodi skins, skin helpers, third-party tools and scripts can read it through the Emby API. The default selection is **IMDb, Metacritic and Trakt**; other sources can be enabled in settings.

| Source | ProviderIds | Kodi type | Notes |
|---|---|---|---|
| Douban | `DoubanRating` | `douban` | existing |
| IMDb | `ImdbRating` | `imdb` | shared with the community-rating snapshot |
| Metacritic | `MetacriticRating` | `metacritic` | 0–100 → /10 |
| Metacritic User | `MetacriticUserRating` | `metacriticuser` | 0–100 → /10 |
| Rotten Tomatoes | `TomatoesRating` | `tomatometerallcritics` | same source as `CriticRating` |
| RT Audience | `PopcornRating` | `tomatometerallaudience` | 0–100 → /10 |
| Trakt | `TraktRating` | `trakt` | 0–100 → /10 |
| Letterboxd | `LetterboxdRating` | `letterboxd` | uses `score/10` |
| RogerEbert | `RogerEbertRating` | `rogerebert` | skipped when `score` is empty |
| MyAnimeList | `MyAnimeListRating` | `myanimelist` | skipped without a score |

Reading paths:

- **Kodi + E4K fork**: `core/common.py:get_Ratings()` maps ProviderIds into Kodi's `rating` table; skins read `ListItem.Rating(metacritic)`, etc. Official E4K only knows `default` and `tomatometerallcritics`.
- **Kodi + skin helper**: query `GET /StrmAssistant/Ratings?Ids=...` (or `Keys=tt...`) or Emby `Fields=ProviderIds`, then write a window property for the detail page.
- **Other tools/scripts**: read `GET /Users/{uid}/Items/{id}?Fields=ProviderIds`, or use `/StrmAssistant/Ratings`.

Kodi limits:

- Kodi 22 list/card items only carry the default rating; non-default `Rating(douban)` / `Rating(metacritic)` are empty. Kodi 23+ fills typed ratings in lists/widgets.
- Kodi drops ratings of 0 and >10, so percentages must be divided by 10 first.
- E4K does not write votes; `ListItem.Votes(...)` is empty.

### UI & Sorting

- **Item display**: media info on detail pages, media info in search results, hide people without images, missing-episode beautification and TMDb missing episodes, total-episode count, collections from seasons
- **Library & sorting**: item count badges on library cards, block BoxSet auto-creation, natural sorting, enforced library order and its user-preference scope
- **Search & logs**: hide the recommendations section on the search page, newest-first server logs

### Intro & Credits

- **STRM detection**: lets Emby's native intro/credits detection handle `.strm` items (default on; detection and scheduling still run through Emby's native tasks)
- **Online scraping**: fills missing intro/credits markers (`#DB`) from TheOtherDB (TODB) / IntroDB / TheIntroDB via TMDb / IMDb / TVDB; default order `IntroDb,Todb,Tidb` (movies always try TheIntroDB first), the first source with both intro and credits is used whole; optional TODB playback key
- **Playback skip**: skips intro/credits during playback based on markers (`#SA`); restores existing markers after metadata refresh
- **Clear markers**: "Clear intro/credits markers" in settings or from the item context menu

### Playback & Safety

- **Track language normalization**: fixes `und` tags on external audio / subtitles so Emby's own simplified/traditional preference actually applies (includes the "Normalize Track Language" task)
- **Dry run**: destructive operations are logged instead of executed, for verification before going live

### Search & Network

- **Chinese search enhancement**: SQLite FTS5 + libsimple tokenizer for Chinese fuzzy search, Pinyin search and mixed simplified/traditional matching; optional numeric-as-TMDb-ID search and original-title exclusion
- **Proxy & direct link**: HTTP proxy (global or scraping whitelist only), local server discovery, STRM and LiveTV direct-link redirection, client blacklists
- **TMDb replacement**: replace the TMDb API / image endpoints and key

### Plugin Updates

- Checks this repository's Releases on a fixed schedule; when a newer version is available, downloads, verifies and replaces the plugin DLL automatically (keeping one old backup), effective after an Emby restart. Only a notification is sent if the new version requires a newer Emby. Defaults to weekly

## Settings Page

The plugin settings are organized into 6 tabs, with a **master switch** at the top (when off, patches are not loaded, events are not subscribed and queues are not initialized; restart required after changing):

| Tab | Contents |
|---|---|
| Basic | Runtime overview strip, brand and version, master switch, catch-up mode and task concurrency, Chinese search, memory, diagnostics and maintenance (incl. About) |
| Advanced Features | Multiple Versions (merge / display), Playback & Cleanup, Safety (dry run), Item Display, Library & Sorting, Search & Logs |
| Media Info | Extraction Scope, Extraction Policy (auto catch-up / on demand), Persistence, ISO & HDR |
| Metadata | Chinese metadata, community rating, Douban, poster & people, episode scraping & grouping, episode metadata refresh |
| Intro & Credits | Intro/credits detection (STRM unlock), online scraping (TheOtherDB / IntroDB / TheIntroDB), playback detection, clear markers |
| Network & API | Network & direct link, TMDb endpoint |

## Scheduled Tasks

| Task | Description |
|---|---|
| Extract Media Info | Batch probe media info (no screenshots) |
| Export Media Info | Export or refresh JSON for existing items; does not probe or copy media files |
| Restore Media Info | Restore media info from JSON backups |
| Merge Multiple Versions | Scan and merge multiple versions of the same title |
| Sync Rating Data | Whole-library sync of Douban IDs, cache, badge / ProviderIds ratings, overview, cast, poster and critic ratings |
| Unify Community Rating | Align `CommunityRating` across the library for the selected source |
| Refresh Episode Metadata | Refresh episode metadata by scope and lookback days |
| Refresh People | Refresh people metadata and images |
| Scrape Intro & Credits Markers | Fill missing intro/credits markers from TheOtherDB / IntroDB / TheIntroDB |
| Normalize Track Language | Fix `und` language tags on external audio / subtitles |
| Check Plugin Updates | Weekly check of this repository's Releases; downloads, verifies and replaces the plugin automatically (one old backup kept) |

Post-scan tasks that run automatically: `auto media-info catch-up` and `populate Douban IDs after scan`.

## Install

1. Download `StrmAssistantLite_v<version>.dll` from Releases, rename it to `StrmAssistantLite.dll` and place it in Emby's `config/plugins` folder
2. Restart Emby
3. Check the plugin version on the Plugins page and configure settings (the `StrmAssistantLite*.json` files are created after the first save)

See the [Wiki](https://github.com/sjtuross/StrmAssistant/wiki) for installation and usage details.

## Compatibility

The plugin adapts dynamically: it detects the Emby version at startup, prefers Harmony patches, falls back to reflection, then to public APIs.

| Emby Version | Status | Notes |
|---|---|---|
| 4.11.0.28 and later | ✅ Target baseline | Chinese / pinyin / traditional / TMDb ID / IMDb ID search, direct links, ISO and disc folders, multi-version and the full Douban path verified on a real server |
| Below 4.11.0.28 | ❌ Unsupported | Loading is refused; no patches or features are applied |

| Architecture | Status | Notes |
|---|---|---|
| x86-64 / x64 | ✅ Tested on a real server | 4.11.0.28 |
| ARM64 / aarch64 | 🟡 Basic deployment passed | Modules initialized, Health and ffprobe self-check passed; full feature parity unverified |

### Capability boundaries

- **Alternative implementations**: batch DTO filtering uses model setters; local discovery uses a serialization hook; chapter saving is scoped by marker type.
- **Limited**: no takeover of Emby's native screenshots and thumbnails; no global `SaveChapters` protection hook.
- **Not provided**: deep delete, media check, metadata cache.

> ISO / disc extraction: Emby's third-party `IsoMounter` plugin is incompatible with 4.11 and blocks ISO probing; disable or remove it. This plugin does not depend on it. Local ISOs need no mount on Linux/Docker, and Windows falls back to title sampling when mounting fails.

## Build

### Method 1: GitHub Actions

- **Automatic on tag push**: `git push origin v1.0.0.9` builds and publishes that version (the tag name is validated against the project version)
- **Manually**: open the Actions tab, choose `Build Plugin`, then click `Run workflow`

When done, download `StrmAssistantLite_v<version>.dll` for the matching tag from [Releases](https://github.com/wabisabi926/StrmAssistantLite/releases), rename it to `StrmAssistantLite.dll` and overwrite `config/plugins/StrmAssistantLite.dll`, then restart Emby.

### Method 2: Local build

- Requires .NET 6.0 SDK or higher
- On Linux, `build-local.sh` builds the merged DLL; it expects .NET and ILRepack under the root user's home directory

```bash
bash build-local.sh
```

Output: `StrmAssistant/bin/Release/net6.0/StrmAssistantLite.dll` (dependencies already merged by ILRepack) plus a versioned copy `StrmAssistantLite_v<version>.dll`; copy either into the plugins folder.

### Build libsimple.so (Chinese/Pinyin tokenizer)

Source and one-click script live in `StrmAssistant/Tokenizer/libsimple-src/` (see its README).

## License

This project is licensed under the **GNU General Public License v3.0 (GPL-3.0)**. See [LICENSE](LICENSE) for the full text.

This project is based on the community edition of [OneManJS/StrmAssistant](https://github.com/OneManJS/StrmAssistant), its community forks, and [StrmAssistantPlus](https://github.com/wabisabi926/StrmAssistantPlus). Modifications are also released under GPL-3.0. Copyright in upstream code belongs to the original authors and community contributors; retain the copyright notices and license text when using, modifying, or redistributing this project.

> GPL-3.0 permits commercial use. If you redistribute this project or a derivative work, you must continue to provide the source under GPL-3.0 and retain the copyright and disclaimer notices.

## Disclaimer

This is a GPL-3.0 open-source project not affiliated with, authorized, or endorsed by Emby LLC. It is intended to provide extra enhancements and convenience for users who have legally purchased and installed Emby.

### Terms of Use

1. **Legal use**: This project applies only to users with a legally installed and licensed Emby. Users must comply with Emby's terms of service and license agreement.
2. **Free and licensed**: This project is free of charge and has no paid edition. Use, modification and redistribution are governed by [GPL-3.0](LICENSE); derivative works must also be released under GPL-3.0 with copyright notices retained. The authors do not provide paid commercial support.
3. **No proprietary Emby components**: This project contains no proprietary Emby components (DLLs, code, icons or other copyrighted assets).
4. **Feature limits**: This project does not bypass Emby's licensing, DRM, or unlock any paid features.
5. **User responsibility**: Users are responsible for complying with applicable laws and regulations.

### Limitation of Liability

1. The developers are not liable for any direct or indirect consequences (including but not limited to data loss, software failure, or legal disputes) arising from the use of this project.
2. If you believe this project may infringe any rights, please contact the developer.

### Star History

[![Star History Chart](https://api.star-history.com/svg?repos=wabisabi926/StrmAssistantLite&type=Date)](https://www.star-history.com/#wabisabi926/StrmAssistantLite&Date)
