using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Net;
using MediaBrowser.Model.Serialization;
using StrmAssistant.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StrmAssistant.Common
{
    /// <summary>
    /// Unified IntroDb API：TODB（playback.theotherdb.org，TMDB 定位，按版本时长匹配）、
    /// IntroDb（api.introdb.app，IMDb 定位，片尾字段名 outro）与
    /// Tidb（api.theintrodb.org/v4，TVDB/TMDB 定位，片尾字段名 credits）。
    /// 决策策略为“完整源优先”：按顺序查询，第一个同时提供片头与片尾的源整条采用并停止；
    /// 只有所有源都不完整时才做字段级拼接（并记录混源信息）。
    /// 数据写入为带 #DB 后缀的章节标记，仅填充缺失标记或更新自身 #DB 标记。
    /// </summary>
    public class IntroDbApi
    {
        private const string IntroDbAppBaseUrl = "https://api.introdb.app";

        /// <summary>TheIntroDB 自 v4 起为唯一维护面，v2/v3 已冻结并会被移除。</summary>
        internal const string TheIntroDbBaseUrl = "https://api.theintrodb.org/v4";

        /// <summary>TheOtherDB（TODB）playback API，非官方公开接口，仅支持 TMDB id。</summary>
        internal const string TodbBaseUrl = "https://playback.theotherdb.org";

        private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);

        // v4 限流：/media 匿名 30 次/10 秒、认证 120 次/10 秒；introdb.app 未公布限额。
        // 取保守间隔：匿名 400ms（25 次/10s）、认证 200ms（50 次/10s），各源共用一条节流时间线。
        private static readonly TimeSpan IntroDbAppRequestInterval = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan TheIntroDbRequestIntervalAnonymous = TimeSpan.FromMilliseconds(400);
        private static readonly TimeSpan TheIntroDbRequestIntervalWithKey = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan TodbRequestIntervalAnonymous = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan TodbRequestIntervalWithKey = TimeSpan.FromMilliseconds(250);

        /// <summary>命中 429 后的冷却窗口，避免在限流期间继续打点。</summary>
        private static readonly TimeSpan RateLimitCooldown = TimeSpan.FromSeconds(10);

        /// <summary>某源连续失败（超时/429/5xx）达到该次数后，本轮任务剩余部分不再请求它。</summary>
        private const int SourceFailureThreshold = 5;

        /// <summary>混源拼接时两源同字段起点差异超过该值（毫秒）才升级为 Warn。</summary>
        internal const long MixedSourceWarnThresholdMs = 30_000;

        /// <summary>TODB 版本时长匹配容差：至少 90 秒，或条目时长的 5%（取大者）。</summary>
        internal const long TodbVersionToleranceSeconds = 90;
        internal const double TodbVersionToleranceRatio = 0.05;

        private const string DefaultProviderList = "IntroDb,Todb,Tidb";

        // 独立走 System.Net.Http：Emby 的 IHttpClient 对非 2xx 直接抛 HttpException，
        // 既不返回 HttpResponseMessage 也不带响应体，读不到 404 的 code。
        private static readonly HttpClient IntroDbHttpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                // 动态读取插件「网络代理」设置（Global / ScrapeOnly + 白名单）；未启用时回退系统默认代理。
                Proxy = new PluginAwareWebProxy(),
                UseProxy = true
            };

            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        }

        /// <summary>
        /// 让 IntroDbApi 自建的 HttpClient 也遵循插件代理设置；该 HttpClient 不经过 Emby 的
        /// CreateHttpClientHandler 补丁，因此需要自己实现 IWebProxy。
        /// </summary>
        private sealed class PluginAwareWebProxy : IWebProxy
        {
            private ICredentials _fallbackCredentials;

            public ICredentials Credentials
            {
                get
                {
                    var settings = ScrapeProxy.GetSettings();
                    if (settings != null)
                    {
                        return settings.HasCredentials
                            ? new NetworkCredential(settings.Username, settings.Password)
                            : null;
                    }

                    return _fallbackCredentials;
                }
                set => _fallbackCredentials = value;
            }

            public Uri GetProxy(Uri destination)
            {
                var settings = ScrapeProxy.GetSettings();
                if (settings != null)
                {
                    return ScrapeProxy.ShouldProxy(settings, destination) ? settings.ProxyUri : destination;
                }

                try
                {
                    return HttpClient.DefaultProxy?.GetProxy(destination) ?? destination;
                }
                catch
                {
                    return destination;
                }
            }

            public bool IsBypassed(Uri host)
            {
                var settings = ScrapeProxy.GetSettings();
                if (settings != null) return !ScrapeProxy.ShouldProxy(settings, host);

                try
                {
                    return HttpClient.DefaultProxy?.IsBypassed(host) ?? true;
                }
                catch
                {
                    return true;
                }
            }
        }

        public class IntroDbSegment
        {
            public long? start_ms { get; set; }
            public long? end_ms { get; set; }
        }

        /// <summary>统一后的查询结果：片头 + 片尾。</summary>
        public class IntroDbMedia
        {
            public List<IntroDbSegment> intro { get; set; }
            public List<IntroDbSegment> credits { get; set; }
        }

        /// <summary>单个源的查询结果。</summary>
        internal sealed class SourceResult
        {
            public string Provider { get; set; }
            public List<IntroDbSegment> Intro { get; set; }
            public List<IntroDbSegment> Credits { get; set; }

            public bool HasIntro => Intro != null && Intro.Count > 0;
            public bool HasCredits => Credits != null && Credits.Count > 0;
            public bool HasAny => HasIntro || HasCredits;
            public bool IsComplete => HasIntro && HasCredits;
        }

        /// <summary>introdb.app /segments：intro/outro 是单对象（不是数组）。</summary>
        internal sealed class IntroDbAppResponse
        {
            public IntroDbAppSegment intro { get; set; }
            public IntroDbAppSegment outro { get; set; }
        }

        internal sealed class IntroDbAppSegment
        {
            public long? start_ms { get; set; }
            public long? end_ms { get; set; }
        }

        /// <summary>TheIntroDB v4 /media：intro/credits 为数组。</summary>
        internal sealed class TheIntroDbResponse
        {
            public List<IntroDbSegment> intro { get; set; }
            public List<IntroDbSegment> credits { get; set; }
        }

        /// <summary>TODB playback /api/metadata：items 为版本数组，marker 为秒单位标记。</summary>
        internal sealed class TodbResponse
        {
            public List<TodbItem> items { get; set; }
            public bool has_more { get; set; }
        }

        internal sealed class TodbItem
        {
            public long? version_id { get; set; }
            public string version_name { get; set; }
            public string version_platform { get; set; }
            public long? version_runtime { get; set; }
            public List<TodbMarker> marker { get; set; }
        }

        internal sealed class TodbMarker
        {
            public string marker_type { get; set; }
            public long? time_start { get; set; }
            public long? time_end { get; set; }
        }

        private readonly IJsonSerializer _jsonSerializer;
        private readonly ILogger _logger;
        private readonly ILibraryManager _libraryManager;
        private List<string> _scrapeLibraryPaths = new List<string>();

        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private const int MaxCacheEntries = 512;

        private readonly ConcurrentDictionary<string, (DateTime Expiry, SourceResult Data)> _cache =
            new ConcurrentDictionary<string, (DateTime, SourceResult)>();

        private readonly ConcurrentDictionary<long, byte> _scrapingItems =
            new ConcurrentDictionary<long, byte>();

        // 本次任务周期的请求结果统计：源站覆盖不全/网络抖动时逐集打日志会刷屏，
        // 逐集降为 Debug，任务收尾聚合一条（LogRequestSummary）。
        private int _noDataCount;
        private int _mixedCount;
        private readonly ConcurrentDictionary<string, int> _requestFailures =
            new ConcurrentDictionary<string, int>();
        private readonly ConcurrentDictionary<string, int> _requestCounts =
            new ConcurrentDictionary<string, int>();
        private readonly ConcurrentDictionary<string, int> _consecutiveFailures =
            new ConcurrentDictionary<string, int>();
        private readonly ConcurrentDictionary<string, int> _noDataCodes =
            new ConcurrentDictionary<string, int>();
        private readonly ConcurrentDictionary<string, byte> _disabledSources =
            new ConcurrentDictionary<string, byte>();
        private bool _firstFailureLogged;

        private DateTime _lastRequestTime = DateTime.MinValue;
        private DateTime _cooldownUntil = DateTime.MinValue;
        private int _rateLimitLogged;

        // 节流需跨请求串行，否则并发刮削时时间线互相覆盖，实际速率仍会超限。
        private readonly SemaphoreSlim _throttleLock = new SemaphoreSlim(1, 1);

        public IntroDbApi(IJsonSerializer jsonSerializer, ILibraryManager libraryManager)
        {
            _logger = Plugin.Instance.Logger;
            _jsonSerializer = jsonSerializer;
            _libraryManager = libraryManager;

            UpdateLibraryPathsInScope();
        }

        public IReadOnlyList<string> ScrapeLibraryPaths => _scrapeLibraryPaths;

        /// <summary>
        /// 刷新刮削范围的媒体库路径。空范围 = 全部剧集/混合库；电影库不参与范围。
        /// </summary>
        public void UpdateLibraryPathsInScope()
        {
            if (_libraryManager == null) return;

            var scope = Plugin.Instance?.IntroSkipStore?.GetOptions()?.Scrape?.LibraryScope;
            var validLibraryIds = Utility.GetValidLibraryIds(scope);

            var libraries = _libraryManager.GetVirtualFolders()
                .Where(f => (f.CollectionType == CollectionType.TvShows.ToString() || f.CollectionType is null) &&
                            (!validLibraryIds.Any() || validLibraryIds.Contains(f.Id)))
                .ToList();

            _scrapeLibraryPaths = libraries.SelectMany(l => l.Locations)
                .Select(ls => ls.EndsWith(Path.DirectorySeparatorChar.ToString())
                    ? ls
                    : ls + Path.DirectorySeparatorChar)
                .ToList();
        }

        public bool IsLibraryInScope(BaseItem item)
        {
            return !string.IsNullOrEmpty(item?.Path) &&
                   _scrapeLibraryPaths.Any(p => item.Path.StartsWith(p, PathComparison));
        }

        /// <summary>每轮任务开始时复位统计与降级状态。</summary>
        public void BeginRun()
        {
            _requestFailures.Clear();
            _requestCounts.Clear();
            _noDataCodes.Clear();
            _consecutiveFailures.Clear();
            _disabledSources.Clear();
            Interlocked.Exchange(ref _noDataCount, 0);
            Interlocked.Exchange(ref _mixedCount, 0);
            Interlocked.Exchange(ref _rateLimitLogged, 0);
            _firstFailureLogged = false;
        }

        private void CacheResult(string url, SourceResult data)
        {
            _cache[url] = (DateTime.UtcNow + CacheDuration, data);
            if (_cache.Count <= MaxCacheEntries) return;

            foreach (var key in _cache.Where(p => p.Value.Expiry <= DateTime.UtcNow).Select(p => p.Key).ToArray())
                _cache.TryRemove(key, out _);

            if (_cache.Count <= MaxCacheEntries) return;
            foreach (var key in _cache.OrderBy(p => p.Value.Expiry).Take(_cache.Count - MaxCacheEntries).Select(p => p.Key).ToArray())
                _cache.TryRemove(key, out _);
        }

        /// <summary>
        /// 查询单个媒体的片头片尾数据。
        /// 决策：按顺序查询，遇到“片头+片尾都齐”的源即整条采用并停止；都不完整才字段拼接。
        /// 剧集顺序取配置（默认 TODB 先，其次 IntroDb、Tidb）；电影强制 TheIntroDB 先（有片长版本匹配）。
        /// 无数据返回 null。
        /// </summary>
        public async Task<IntroDbMedia> GetMediaInfoAsync(string tmdbId, int? season, int? episode,
            CancellationToken cancellationToken, string imdbId = null, long? durationMs = null,
            string tvdbId = null, string tvdbEpisodeId = null, string mapping = null)
        {
            var providers = OrderProviders(
                ParseUnifiedProviders(Plugin.Instance.IntroSkipStore.GetOptions().Scrape.UnifiedIntroDbProviders),
                !season.HasValue);

            var results = new List<SourceResult>();

            foreach (var provider in providers)
            {
                if (_disabledSources.ContainsKey(provider))
                {
                    _logger.Debug("IntroDbScrape - {0} skipped (disabled for this run after repeated failures)",
                        provider);
                    continue;
                }

                var data = await QueryProviderAsync(provider, tmdbId, tvdbId, tvdbEpisodeId, imdbId, durationMs,
                    season, episode, cancellationToken, mapping).ConfigureAwait(false);

                if (data == null) continue;

                results.Add(data);

                if (data.IsComplete) break;
            }

            var merged = ResolveResults(results, out var introSource, out var creditsSource);

            LogMergeDecision(results, merged, introSource, creditsSource, tmdbId, season, episode);

            return merged;
        }

        /// <summary>
        /// 完整源优先：任一源同时提供片头与片尾时整条采用（按传入顺序取第一个），
        /// 否则按字段拼接（片头取第一个有片头的源，片尾同理）。
        /// </summary>
        internal static IntroDbMedia ResolveResults(IReadOnlyList<SourceResult> results,
            out string introSource, out string creditsSource)
        {
            introSource = null;
            creditsSource = null;

            if (results == null || results.Count == 0) return null;

            var complete = results.FirstOrDefault(r => r.IsComplete);
            if (complete != null)
            {
                introSource = complete.Provider;
                creditsSource = complete.Provider;

                return new IntroDbMedia
                {
                    intro = complete.Intro,
                    credits = complete.Credits
                };
            }

            var merged = new IntroDbMedia();

            foreach (var result in results)
            {
                if (merged.intro == null && result.HasIntro)
                {
                    merged.intro = result.Intro;
                    introSource = result.Provider;
                }

                if (merged.credits == null && result.HasCredits)
                {
                    merged.credits = result.Credits;
                    creditsSource = result.Provider;
                }
            }

            return merged.intro == null && merged.credits == null ? null : merged;
        }

        /// <summary>
        /// 解析配置的源顺序。空配置用默认值 IntroDb,Todb,Tidb；不再偷偷补上未配置的源（允许真正的单源）。
        /// 历史默认值（"IntroDb,Tidb"、"IntroDb,Tidb,Todb"、"Todb,IntroDb,Tidb"）解析时归一到当前默认；
        /// 其它自定义顺序保持不变。注意：想 Todb 优先请设 "Todb,Tidb,IntroDb"，
        /// "Todb,IntroDb,Tidb" 已被视为旧默认（Lite 1.0.0.2–1.0.0.6 默认值），会被归一到 IntroDb 先。
        /// </summary>
        private static List<string> ParseProviderTokens(string raw)
        {
            return (raw ?? string.Empty)
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Equals("IntroDb", StringComparison.OrdinalIgnoreCase) ||
                            p.Equals("Tidb", StringComparison.OrdinalIgnoreCase) ||
                            p.Equals("Todb", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Equals("Tidb", StringComparison.OrdinalIgnoreCase) ? "Tidb" :
                    p.Equals("Todb", StringComparison.OrdinalIgnoreCase) ? "Todb" : "IntroDb")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// 旧默认统一归一到当前默认（IntroDb,Todb,Tidb）：
        ///   IntroDb,Tidb       —— Plus 时代默认
        ///   IntroDb,Tidb,Todb  —— Plus 4.0.3–4.0.4 默认
        ///   Todb,IntroDb,Tidb  —— Lite 1.0.0.2–1.0.0.6 默认
        /// </summary>
        private static bool IsLegacyDefaultOrder(IList<string> list)
        {
            return (list.Count == 2 && list[0] == "IntroDb" && list[1] == "Tidb") ||
                   (list.Count == 3 && list[0] == "IntroDb" && list[1] == "Tidb" && list[2] == "Todb") ||
                   (list.Count == 3 && list[0] == "Todb" && list[1] == "IntroDb" && list[2] == "Tidb");
        }

        /// <summary>
        /// 配置保存时使用：若保存的源顺序是旧默认值，写回为新默认，避免设置页继续显示旧值但运行按新默认。
        /// 自定义顺序或空值返回 false（原值不动）。
        /// </summary>
        internal static bool TryNormalizeLegacyProviderOrder(string raw, out string normalized)
        {
            normalized = null;
            var list = ParseProviderTokens(raw);
            if (list.Count == 0 || !IsLegacyDefaultOrder(list)) return false;
            normalized = DefaultProviderList;
            return true;
        }

        internal static List<string> ParseUnifiedProviders(string raw)
        {
            var list = ParseProviderTokens(raw);

            if (list.Count == 0)
            {
                return DefaultProviderList.Split(',').ToList();
            }

            if (IsLegacyDefaultOrder(list))
            {
                return DefaultProviderList.Split(',').ToList();
            }

            return list;
        }

        /// <summary>
        /// 电影把 TheIntroDB 提到最前：它支持 duration_ms 版本匹配，混源错位风险也集中在电影。
        /// 剧集保持配置顺序（默认 IntroDb 先、Todb 次之；国内内容可在设置里把 Todb 提前，如 Todb,Tidb,IntroDb）。
        /// </summary>
        internal static List<string> OrderProviders(List<string> providers, bool isMovie)
        {
            var list = providers?.ToList() ?? new List<string>();

            if (!isMovie || list.Count < 2) return list;

            var index = list.IndexOf("Tidb");
            if (index <= 0) return list;

            list.RemoveAt(index);
            list.Insert(0, "Tidb");

            return list;
        }

        internal static string NormalizeTheIntroDbMapping(string mapping)
        {
            var value = (mapping ?? string.Empty).Trim().ToLowerInvariant();
            return value is "default" or "official" or "dvd" or "alternate" or "absolute" or "regional"
                ? value
                : null;
        }

        internal static string GetTheIntroDbMapping(string displayOrder)
        {
            return (displayOrder ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "aired" or "official" => "official",
                "dvd" => "dvd",
                "absolute" => "absolute",
                _ => null
            };
        }

        internal static string GetTheIntroDbMapping(Series series)
        {
            if (series == null) return null;

            var seriesOrderProperty = series.GetType().GetProperty("SeriesOrder");
            var seriesOrder = seriesOrderProperty?.GetValue(series) as string;
            if (!string.IsNullOrWhiteSpace(seriesOrder))
            {
                return GetTheIntroDbMappingFromSeriesOrder(seriesOrder);
            }

            return GetTheIntroDbMapping(series.DisplayOrder.ToString());
        }

        internal static string GetTheIntroDbMappingFromSeriesOrder(string seriesOrder)
        {
            var value = (seriesOrder ?? string.Empty).Trim();
            if (value.Length == 0) return null;

            var separator = value.IndexOf('_');
            if (separator >= 0)
            {
                value = value.Substring(separator + 1);
            }
            else
            {
                separator = value.IndexOf('-');
                if (separator >= 0) value = value.Substring(separator + 1);
            }

            return GetTheIntroDbMapping(value);
        }

        /// <summary>
        /// 构造 TheIntroDB v4 的 /media 请求。
        /// v4 要求必须提供媒体 id（tmdb_id/tvdb_id/imdb_id 三选一）且 TV 必须带 season+episode；
        /// 定位顺序为：tmdb_id（常用、快）→ tvdb_id → imdb_id，并在有单集 TVDB id 时附加 tvdb_episode_id。
        /// </summary>
        internal static string BuildTheIntroDbUrl(string tmdbId, string tvdbId, string tvdbEpisodeId, string imdbId,
            int? season, int? episode, long? durationMs, string mapping = null)
        {
            var isEpisode = season.HasValue && episode.HasValue;

            string identity;

            if (!string.IsNullOrWhiteSpace(tmdbId))
            {
                identity = "tmdb_id=" + Uri.EscapeDataString(tmdbId.Trim());
            }
            else if (!string.IsNullOrWhiteSpace(tvdbId))
            {
                identity = "tvdb_id=" + Uri.EscapeDataString(tvdbId.Trim());
            }
            else if (!string.IsNullOrWhiteSpace(imdbId))
            {
                identity = "imdb_id=" + Uri.EscapeDataString(imdbId.Trim());
            }
            else
            {
                return null;
            }

            var url = $"{TheIntroDbBaseUrl}/media?{identity}";

            if (isEpisode)
            {
                url += $"&season={season.Value}&episode={episode.Value}";

                if (!string.IsNullOrWhiteSpace(tvdbEpisodeId))
                {
                    url += "&tvdb_episode_id=" + Uri.EscapeDataString(tvdbEpisodeId.Trim());
                }

                var normalizedMapping = NormalizeTheIntroDbMapping(mapping);
                if (string.IsNullOrWhiteSpace(tmdbId) &&
                    !string.IsNullOrWhiteSpace(tvdbId) &&
                    string.IsNullOrWhiteSpace(tvdbEpisodeId) &&
                    normalizedMapping != null)
                {
                    url += "&mapping=" + normalizedMapping;
                }
            }

            if (durationMs.HasValue && durationMs.Value > 0)
            {
                url += $"&duration_ms={durationMs.Value}";
            }

            return url;
        }

        /// <summary>TODB 仅支持 TMDB id；TV 必须同时带 season 与 episode。</summary>
        internal static string BuildTodbUrl(string tmdbId, int? season, int? episode)
        {
            if (string.IsNullOrWhiteSpace(tmdbId)) return null;

            var url = $"{TodbBaseUrl}/api/metadata?tmdb_id={Uri.EscapeDataString(tmdbId.Trim())}";
            if (season.HasValue && episode.HasValue)
            {
                url += $"&season={season.Value}&episode={episode.Value}";
            }

            return url;
        }

        internal static string BuildTodbRequestBody(string tmdbId, int? season, int? episode)
        {
            if (string.IsNullOrWhiteSpace(tmdbId)) return null;

            if (season.HasValue && episode.HasValue)
            {
                return JsonSerializer.Serialize(new
                {
                    platform_type = "tmdb_id_tv",
                    platform_value = tmdbId.Trim(),
                    season_number = season.Value,
                    episode_number = episode.Value,
                    includes = new[] { "marker" },
                    page = 1,
                    page_size = 30
                });
            }

            return JsonSerializer.Serialize(new
            {
                platform_type = "tmdb_id_movie",
                platform_value = tmdbId.Trim(),
                includes = new[] { "marker" },
                page = 1,
                page_size = 30
            });
        }

        /// <summary>
        /// 选出与该条目时长最接近的 TODB 版本。
        /// runtimeSeconds 已知时做最近匹配并要求偏差不超过容差（宁缺勿错，避免切轨版把片尾标错）；
        /// 无 runtime 时优先同时含 intro+credits 的版本，否则第一个含标记的版本。
        /// </summary>
        internal static TodbItem PickTodbVersion(IReadOnlyList<TodbItem> items, long? runtimeSeconds)
        {
            if (items == null || items.Count == 0) return null;

            var candidates = items.Where(v => v != null && HasTodbMarker(v)).ToList();
            if (candidates.Count == 0) return null;

            if (runtimeSeconds.HasValue && runtimeSeconds.Value > 0)
            {
                var ordered = candidates
                    .Where(v => v.version_runtime.HasValue && v.version_runtime.Value > 0)
                    .OrderBy(v => Math.Abs(v.version_runtime.Value - runtimeSeconds.Value))
                    .ToList();

                if (ordered.Count > 0)
                {
                    var best = ordered[0];
                    var tolerance = Math.Max(TodbVersionToleranceSeconds,
                        runtimeSeconds.Value * TodbVersionToleranceRatio);
                    return Math.Abs(best.version_runtime.Value - runtimeSeconds.Value) > tolerance ? null : best;
                }
            }

            return candidates.FirstOrDefault(v => HasTodbMarker(v, "intro") && HasTodbMarker(v, "credits"))
                   ?? candidates[0];
        }

        private static bool HasTodbMarker(TodbItem version, string markerType = null)
        {
            if (version?.marker == null) return false;

            return version.marker.Any(m =>
                m != null &&
                !string.IsNullOrEmpty(m.marker_type) &&
                m.time_start.HasValue && m.time_start.Value >= 0 &&
                (markerType != null
                    ? string.Equals(m.marker_type, markerType, StringComparison.OrdinalIgnoreCase)
                    : IsTodbMarkerType(m.marker_type)));
        }

        private static bool IsTodbMarkerType(string markerType) =>
            string.Equals(markerType, "intro", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(markerType, "credits", StringComparison.OrdinalIgnoreCase);

        /// <summary>TODB marker 秒 → IntroDbSegment 毫秒；取该类型时长最长的一条。</summary>
        internal static List<IntroDbSegment> PickTodbSegments(TodbItem version, string markerType)
        {
            if (version?.marker == null) return null;

            var segment = version.marker
                .Where(m => m != null &&
                            string.Equals(m.marker_type, markerType, StringComparison.OrdinalIgnoreCase) &&
                            m.time_start.HasValue && m.time_start.Value >= 0)
                .Select(m => new IntroDbSegment
                {
                    start_ms = m.time_start.Value * 1000,
                    end_ms = m.time_end.HasValue && m.time_end.Value > m.time_start.Value
                        ? m.time_end.Value * 1000
                        : (long?)null
                })
                .OrderByDescending(s => (s.end_ms ?? 0) - (s.start_ms ?? 0))
                .FirstOrDefault();

            return segment == null ? null : new List<IntroDbSegment> { segment };
        }

        internal static SourceResult BuildTodbResult(TodbItem version)
        {
            if (version == null) return null;

            return new SourceResult
            {
                Provider = "Todb",
                Intro = PickTodbSegments(version, "intro"),
                Credits = PickTodbSegments(version, "credits")
            };
        }

        private async Task<SourceResult> QueryProviderAsync(string provider, string tmdbId, string tvdbId,
            string tvdbEpisodeId, string imdbId, long? durationMs, int? season, int? episode,
            CancellationToken cancellationToken, string mapping = null)
        {
            // TODB 单独走 QueryTodbAsync：Cloudflare 会挑战默认 .NET TLS 指纹，优先用 curl 发送
            if (provider == "Todb")
            {
                return await QueryTodbAsync(tmdbId, season, episode, durationMs, cancellationToken)
                    .ConfigureAwait(false);
            }

            string url;
            string apiKey;
            string mappingFallbackUrl = null;
            TimeSpan interval;

            if (provider == "IntroDb")
            {
                if (string.IsNullOrWhiteSpace(imdbId))
                {
                    _logger.Debug("IntroDbScrape - IntroDb source skipped (no IMDb id)");
                    return null;
                }

                apiKey = Plugin.Instance.IntroSkipStore.GetOptions().Scrape.IntroDbApiKey;
                url = season.HasValue && episode.HasValue
                    ? $"{IntroDbAppBaseUrl}/segments?imdb_id={Uri.EscapeDataString(imdbId)}&season={season.Value}&episode={episode.Value}"
                    : $"{IntroDbAppBaseUrl}/segments?imdb_id={Uri.EscapeDataString(imdbId)}&is_movie=true";
                interval = IntroDbAppRequestInterval;
            }
            else
            {
                apiKey = Plugin.Instance.IntroSkipStore.GetOptions().Scrape.TidbApiKey;
                url = BuildTheIntroDbUrl(tmdbId, tvdbId, tvdbEpisodeId, imdbId, season, episode, durationMs, mapping);

                if (url == null) return null;

                var urlWithoutMapping = BuildTheIntroDbUrl(tmdbId, tvdbId, tvdbEpisodeId, imdbId,
                    season, episode, durationMs);
                if (urlWithoutMapping != url) mappingFallbackUrl = urlWithoutMapping;

                interval = string.IsNullOrWhiteSpace(apiKey)
                    ? TheIntroDbRequestIntervalAnonymous
                    : TheIntroDbRequestIntervalWithKey;
            }

            var cacheKey = url;

            if (_cache.TryGetValue(cacheKey, out var cached) && cached.Expiry > DateTime.UtcNow)
            {
                return cached.Data;
            }

            try
            {
                var userAgent = Plugin.Instance.UserAgent;

                var sendResult = await SendTheIntroDbWithMappingFallbackAsync(async request =>
                    {
                        await ThrottleAsync(interval).ConfigureAwait(false);
                        _requestCounts.AddOrUpdate(provider, 1, (_, c) => c + 1);
                        return await IntroDbHttpClient
                            .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                            .ConfigureAwait(false);
                    }, url, mappingFallbackUrl, apiKey, userAgent, cancellationToken)
                    .ConfigureAwait(false);
                var response = sendResult.Response;
                var usedFallback = sendResult.UsedFallback;

                using (response)
                {
                    if (usedFallback)
                    {
                        _logger.Info("IntroDbScrape - TheIntroDB mapping rejected; retried without mapping for {0}", url);
                    }

                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        // 404：按“无数据”处理并做负缓存，并读取 code 分类（no_submissions / media_not_found 等）
                        RecordNoDataCode(await ReadNoDataCodeAsync(response, cancellationToken).ConfigureAwait(false));
                        HandleNoData(provider, cacheKey);
                        return null;
                    }

                    if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        HandleRateLimit(provider, url);
                        return null;
                    }

                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        RecordSourceFailure(provider);
                        RecordRequestFailure("status " + (int)response.StatusCode);
                        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                        if (responseBody.Length > 500) responseBody = responseBody.Substring(0, 500);
                        _logger.Warn("IntroDbScrape - {0} unexpected status {1} for {2}: {3}", provider,
                            (int)response.StatusCode, url, responseBody);
                        return null;
                    }

                    await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken)
                        .ConfigureAwait(false);
                    var result = ParseResponse(provider, contentStream, durationMs);

                    if (result == null || !result.HasAny)
                    {
                        HandleNoData(provider, cacheKey);
                        return null;
                    }

                    CacheResult(cacheKey, result);
                    ResetSourceFailures(provider);

                    return result;
                }
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                // HttpClient.Timeout 触发的取消算网络失败，不能把整个刮削任务带停。
                RecordAndLogFailure(provider, url, "timeout", e);
                return null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                // 超时/连接失败等网络异常：首条保留 Warn 提示用户，后续逐集降为 Debug，
                // 任务收尾时由 LogRequestSummary 聚合输出，避免整季刷屏。
                RecordAndLogFailure(provider, url, ClassifyRequestFailure(e), e);
                return null;
            }
        }

        internal static async Task<(HttpResponseMessage Response, bool UsedFallback)>
            SendTheIntroDbWithMappingFallbackAsync(
                Func<HttpRequestMessage, Task<HttpResponseMessage>> sendAsync,
                string url, string fallbackUrl, string apiKey, string userAgent,
                CancellationToken cancellationToken)
        {
            using var request = CreateTheIntroDbRequest(url, apiKey, userAgent);
            var response = await sendAsync(request).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.BadRequest || string.IsNullOrEmpty(fallbackUrl))
            {
                return (response, false);
            }

            response.Dispose();
            using var retryRequest = CreateTheIntroDbRequest(fallbackUrl, apiKey, userAgent);
            return (await sendAsync(retryRequest).ConfigureAwait(false), true);
        }

        private static HttpRequestMessage CreateTheIntroDbRequest(string url, string apiKey, string userAgent)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey.Trim());
            }
            return request;
        }

        internal static HttpRequestMessage CreateTodbRequest(string url, string bodyJson, string apiKey,
            string userAgent)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey.Trim());
            }
            request.Content = new StringContent(bodyJson ?? "{}", Encoding.UTF8, "application/json");
            return request;
        }

        private static readonly Lazy<string> TodbCurlPath = new Lazy<string>(ResolveCurlPath);

        private static string ResolveCurlPath()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var root = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:/Windows";
                    var path = Path.Combine(root, "System32", "curl.exe");
                    return File.Exists(path) ? path : null;
                }

                foreach (var path in new[] { "/usr/bin/curl", "/bin/curl", "/usr/local/bin/curl" })
                {
                    if (File.Exists(path)) return path;
                }
            }
            catch
            {
                // 探测失败按无 curl 处理，回退 HttpClient
            }

            return null;
        }

        private static string EscapeCurlConfig(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }

        /// <summary>
        /// TODB 被 Cloudflare 盾保护：默认 .NET HttpClient（Schannel）的 TLS 指纹会收到
        /// "Just a moment..." 挑战页（403），而系统 curl 可正常通过。优先用 curl 子进程发送，
        /// 请求体、API Key 与代理参数全部写入临时 config 文件（不出现在命令行）；系统无 curl 时回退 HttpClient。
        /// </summary>
        internal static string BuildTodbCurlConfig(string url, string bodyJson, string apiKey, string userAgent,
            string proxyUrl = null, string proxyUser = null)
        {
            var builder = new StringBuilder();
            builder.Append("url = \"").Append(EscapeCurlConfigValue(url)).Append("\"\n");
            builder.Append("request = \"POST\"\n");
            builder.Append("header = \"Content-Type: application/json\"\n");
            builder.Append("header = \"Accept: application/json\"\n");
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                builder.Append("header = \"User-Agent: ").Append(EscapeCurlConfigValue(userAgent)).Append("\"\n");
            }
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                builder.Append("header = \"Authorization: Bearer ").Append(EscapeCurlConfigValue(apiKey.Trim()))
                    .Append("\"\n");
            }
            if (!string.IsNullOrWhiteSpace(proxyUrl))
            {
                builder.Append("proxy = \"").Append(EscapeCurlConfigValue(proxyUrl)).Append("\"\n");
                if (!string.IsNullOrWhiteSpace(proxyUser))
                {
                    builder.Append("proxy-user = \"").Append(EscapeCurlConfigValue(proxyUser)).Append("\"\n");
                }
            }
            else
            {
                builder.Append("noproxy = \"*\"\n");
            }
            builder.Append("data-binary = \"").Append(EscapeCurlConfigValue(bodyJson ?? "{}")).Append("\"\n");
            return builder.ToString();
        }

        private static string EscapeCurlConfigValue(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static async Task<(int StatusCode, string Body)> SendTodbViaCurlAsync(string curlPath,
            string url, string bodyJson, string apiKey, string userAgent,
            string proxyUrl, string proxyUser, CancellationToken cancellationToken)
        {
            var configPath = Path.Combine(Path.GetTempPath(), "sa-todb-" + Guid.NewGuid().ToString("N") + ".cfg");
            var psi = new ProcessStartInfo(curlPath)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-q");
            psi.ArgumentList.Add("--silent");
            psi.ArgumentList.Add("--show-error");
            psi.ArgumentList.Add("--connect-timeout");
            psi.ArgumentList.Add("10");
            psi.ArgumentList.Add("--max-time");
            psi.ArgumentList.Add("25");
            psi.ArgumentList.Add("--compressed");
            psi.ArgumentList.Add("--config");
            psi.ArgumentList.Add(configPath);
            psi.ArgumentList.Add("--write-out");
            psi.ArgumentList.Add("\n__TODB_STATUS__%{http_code}");

            foreach (var key in new[] { "http_proxy", "https_proxy", "all_proxy", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "no_proxy", "NO_PROXY" })
            {
                psi.Environment.Remove(key);
            }

            string stdout;
            string stderr;
            int exitCode;
            try
            {
                File.WriteAllText(configPath,
                    BuildTodbCurlConfig(url, bodyJson, apiKey, userAgent, proxyUrl, proxyUser),
                    new UTF8Encoding(false));

                using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start curl");
                using var registration = cancellationToken.Register(() =>
                {
                    try
                    {
                        if (!process.HasExited) process.Kill(true);
                    }
                    catch
                    {
                        // 取消清理失败忽略
                    }
                });

                process.StandardInput.Close();
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                stdout = await stdoutTask.ConfigureAwait(false);
                stderr = await stderrTask.ConfigureAwait(false);
                exitCode = process.ExitCode;
            }
            finally
            {
                try
                {
                    if (File.Exists(configPath)) File.Delete(configPath);
                }
                catch
                {
                    // 清理临时配置失败忽略
                }
            }

            if (exitCode != 0)
            {
                throw new HttpRequestException($"curl exit {exitCode}: {stderr.Trim()}");
            }

            const string marker = "__TODB_STATUS__";
            var index = stdout.LastIndexOf(marker, StringComparison.Ordinal);
            if (index < 0 || !int.TryParse(stdout.Substring(index + marker.Length).Trim(), out var status))
            {
                throw new HttpRequestException("curl response missing status marker");
            }

            var body = stdout.Substring(0, index);
            if (body.EndsWith("\n", StringComparison.Ordinal)) body = body.Substring(0, body.Length - 1);
            return (status, body);
        }

        private async Task<SourceResult> QueryTodbAsync(string tmdbId, int? season, int? episode,
            long? durationMs, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(tmdbId))
            {
                _logger.Debug("IntroDbScrape - Todb source skipped (no TMDB id)");
                return null;
            }

            var url = BuildTodbUrl(tmdbId, season, episode);
            var todbBody = BuildTodbRequestBody(tmdbId, season, episode);
            if (url == null || todbBody == null) return null;

            var apiKey = Plugin.Instance.IntroSkipStore.GetOptions().Scrape.TodbApiKey;
            var interval = string.IsNullOrWhiteSpace(apiKey)
                ? TodbRequestIntervalAnonymous
                : TodbRequestIntervalWithKey;

            // TODB 选版本依赖条目时长，缓存键纳入 runtime，避免多版本/不同时长条目共用同一结果
            var cacheKey = url + "|rt=" + (durationMs ?? -1);

            if (_cache.TryGetValue(cacheKey, out var cached) && cached.Expiry > DateTime.UtcNow)
            {
                return cached.Data;
            }

            try
            {
                await ThrottleAsync(interval).ConfigureAwait(false);
                _requestCounts.AddOrUpdate("Todb", 1, (_, c) => c + 1);
                var userAgent = Plugin.Instance.UserAgent;

                int statusCode;
                string responseBody;
                var curlPath = TodbCurlPath.Value;
                if (!string.IsNullOrEmpty(curlPath))
                {
                    // curl 子进程不读插件的 Emby 代理补丁，这里按同一套 ScrapeProxy 规则显式传代理参数：
                    // 启用代理且命中（Global 或 ScrapeOnly 白名单）才走代理，否则显式直连（忽略环境变量代理）。
                    var proxySettings = ScrapeProxy.GetSettings();
                    string curlProxyUrl = null;
                    string curlProxyUser = null;
                    if (proxySettings != null && ScrapeProxy.ShouldProxy(proxySettings, url))
                    {
                        curlProxyUrl = proxySettings.CurlProxyUrl;
                        curlProxyUser = proxySettings.CurlProxyUser;
                    }

                    (statusCode, responseBody) = await SendTodbViaCurlAsync(curlPath, url, todbBody, apiKey,
                        userAgent, curlProxyUrl, curlProxyUser, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    using var request = CreateTodbRequest(url, todbBody, apiKey, userAgent);
                    using var response = await IntroDbHttpClient
                        .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                        .ConfigureAwait(false);
                    statusCode = (int)response.StatusCode;
                    responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                }

                if (statusCode == 404)
                {
                    HandleNoData("Todb", cacheKey);
                    return null;
                }

                if (statusCode == 429)
                {
                    HandleRateLimit("Todb", url);
                    return null;
                }

                if (statusCode != 200)
                {
                    RecordSourceFailure("Todb");
                    RecordRequestFailure("status " + statusCode);
                    var shortBody = responseBody ?? string.Empty;
                    if (shortBody.Length > 500) shortBody = shortBody.Substring(0, 500);
                    _logger.Warn("IntroDbScrape - Todb unexpected status {0} for {1}: {2}", statusCode, url, shortBody);
                    return null;
                }

                using var contentStream = new MemoryStream(Encoding.UTF8.GetBytes(responseBody ?? string.Empty));
                var result = ParseResponse("Todb", contentStream, durationMs);
                if (result == null || !result.HasAny)
                {
                    HandleNoData("Todb", cacheKey);
                    return null;
                }

                CacheResult(cacheKey, result);
                ResetSourceFailures("Todb");
                return result;
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                RecordAndLogFailure("Todb", url, "timeout", e);
                return null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                RecordAndLogFailure("Todb", url, ClassifyRequestFailure(e), e);
                return null;
            }
        }

        /// <summary>三个源的响应结构不同，分别反序列化后再归一。</summary>
        private SourceResult ParseResponse(string provider, Stream content, long? durationMs = null)
        {
            if (provider == "IntroDb")
            {
                var dto = _jsonSerializer.DeserializeFromStream<IntroDbAppResponse>(content);

                return new SourceResult
                {
                    Provider = provider,
                    Intro = ToSegmentList(dto?.intro),
                    Credits = ToSegmentList(dto?.outro)
                };
            }

            if (provider == "Todb")
            {
                var dto = _jsonSerializer.DeserializeFromStream<TodbResponse>(content);
                var runtimeSeconds = durationMs.HasValue && durationMs.Value > 0
                    ? durationMs.Value / 1000
                    : (long?)null;
                var version = PickTodbVersion(dto?.items, runtimeSeconds);
                if (version == null) return null;

                var result = BuildTodbResult(version);
                if (result != null && version.version_runtime.HasValue)
                {
                    _logger.Debug(
                        "IntroDbScrape - Todb picked version '{0}' ({1}s) for runtime {2}s",
                        version.version_name, version.version_runtime.Value, runtimeSeconds);
                }

                return result;
            }

            var tidb = _jsonSerializer.DeserializeFromStream<TheIntroDbResponse>(content);

            return new SourceResult
            {
                Provider = provider,
                Intro = tidb?.intro,
                Credits = tidb?.credits
            };
        }

        private static List<IntroDbSegment> ToSegmentList(IntroDbAppSegment segment)
        {
            if (segment == null || (!segment.start_ms.HasValue && !segment.end_ms.HasValue)) return null;

            return new List<IntroDbSegment>
            {
                new IntroDbSegment { start_ms = segment.start_ms, end_ms = segment.end_ms }
            };
        }

        /// <summary>该媒体/该集在源站没有提交：按无数据处理并做负缓存，避免短期内重复请求。</summary>
        private void HandleNoData(string provider, string url)
        {
            CacheResult(url, null);
            Interlocked.Increment(ref _noDataCount);
            ResetSourceFailures(provider);
            _logger.Debug("IntroDbScrape - {0} has no data for {1}", provider, url);
        }

        /// <summary>命中 429：进入冷却窗口，首条 Warn，其余聚合到任务汇总。</summary>
        private void HandleRateLimit(string provider, string url)
        {
            _cooldownUntil = DateTime.UtcNow + RateLimitCooldown;
            RecordSourceFailure(provider);
            RecordRequestFailure("429");

            if (Interlocked.Exchange(ref _rateLimitLogged, 1) == 0)
            {
                _logger.Warn(
                    "IntroDbScrape - {0} rate limit reached (429), backing off {1}s; further 429s will be aggregated",
                    provider, (int)RateLimitCooldown.TotalSeconds);
            }
            else
            {
                _logger.Debug("IntroDbScrape - {0} rate limit (429) for {1}", provider, url);
            }
        }

        /// <summary>连续失败达到阈值后禁用该源，避免对着不可用/超额度的源空转整轮任务。</summary>
        private void RecordSourceFailure(string provider)
        {
            var count = _consecutiveFailures.AddOrUpdate(provider, 1, (_, c) => c + 1);

            if (count < SourceFailureThreshold) return;
            if (!_disabledSources.TryAdd(provider, 0)) return;

            _logger.Warn(
                "IntroDbScrape - {0} disabled for the rest of this run after {1} consecutive failures",
                provider, count);
        }

        private void ResetSourceFailures(string provider)
        {
            _consecutiveFailures.TryRemove(provider, out _);
        }

        private static string ClassifyRequestFailure(Exception e)
        {
            if (e is HttpException httpException && httpException.IsTimedOut) return "timeout";

            var msg = e.Message ?? string.Empty;
            if (msg.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0) return "timeout";
            if (msg.IndexOf("Cancelling connection", StringComparison.OrdinalIgnoreCase) >= 0) return "cancelled";
            if (msg.IndexOf("No such host", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("Connection refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("Connection reset", StringComparison.OrdinalIgnoreCase) >= 0) return "unreachable";
            return "other";
        }

        private void RecordRequestFailure(string reason)
        {
            _requestFailures.AddOrUpdate(reason, 1, (_, c) => c + 1);
        }

        private void RecordAndLogFailure(string provider, string url, string reason, Exception e)
        {
            RecordSourceFailure(provider);
            RecordRequestFailure(reason);

            if (!_firstFailureLogged)
            {
                _firstFailureLogged = true;
                _logger.Warn("IntroDbScrape - {0} request failed for {1}: {2} (further failures will be aggregated)",
                    provider, url, e.Message);
            }
            else
            {
                _logger.Debug("IntroDbScrape - {0} request failed ({1}) for {2}", provider, reason, url);
            }
        }

        private void RecordNoDataCode(string code)
        {
            _noDataCodes.AddOrUpdate(string.IsNullOrWhiteSpace(code) ? "unknown" : code, 1, (_, c) => c + 1);
        }

        private static async Task<string> ReadNoDataCodeAsync(HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            try
            {
                return ParseNoDataCode(await response.Content.ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// TheIntroDB v4 的 404 响应体为 {"error": "...", "code": "..."}（code 可省略）。
        /// 只取顶层字符串 code，统一小写；解析不到返回 null（计入 unknown）。
        /// </summary>
        internal static string ParseNoDataCode(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;

            try
            {
                using var document = JsonDocument.Parse(body);

                if (document.RootElement.ValueKind != JsonValueKind.Object) return null;

                if (!document.RootElement.TryGetProperty("code", out var code) ||
                    code.ValueKind != JsonValueKind.String) return null;

                var value = code.GetString()?.Trim().ToLowerInvariant();
                return string.IsNullOrEmpty(value) ? null : value;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>混源拼接时记录来源；两源同字段偏差过大时升级为 Warn（通常是版本不一致）。</summary>
        private void LogMergeDecision(List<SourceResult> results, IntroDbMedia merged, string introSource,
            string creditsSource, string tmdbId, int? season, int? episode)
        {
            if (merged == null) return;
            if (introSource == null || creditsSource == null || introSource == creditsSource) return;

            Interlocked.Increment(ref _mixedCount);

            var delta = MaxStartDeltaMs(results);
            var label = season.HasValue ? $"S{season}E{episode}" : "movie";
            var target = $"tmdb={tmdbId} {label}";

            if (delta > MixedSourceWarnThresholdMs)
            {
                _logger.Warn(
                    "IntroDbScrape - Mixed sources for {0}: intro={1}, credits={2}, max start delta={3}s (possible version mismatch)",
                    target, introSource, creditsSource, delta / 1000);
            }
            else
            {
                _logger.Debug("IntroDbScrape - Mixed sources for {0}: intro={1}, credits={2}, delta={3}s",
                    target, introSource, creditsSource, delta / 1000);
            }
        }

        /// <summary>同一字段两源都提供时，取各自最长段的起点差值（毫秒）。</summary>
        internal static long MaxStartDeltaMs(IReadOnlyList<SourceResult> results)
        {
            if (results == null) return 0;

            return Math.Max(FieldDelta(results, true), FieldDelta(results, false));
        }

        private static long FieldDelta(IReadOnlyList<SourceResult> results, bool intro)
        {
            var starts = results
                .Where(r => r != null)
                .Select(r => intro ? LongestStart(r.Intro) : LongestStart(r.Credits))
                .Where(s => s.HasValue)
                .Select(s => s.Value)
                .ToList();

            return starts.Count < 2 ? 0 : starts.Max() - starts.Min();
        }

        private static long? LongestStart(List<IntroDbSegment> segments)
        {
            if (segments == null || segments.Count == 0) return null;

            var longest = segments
                .Where(s => s.start_ms.HasValue || s.end_ms.HasValue)
                .OrderByDescending(s => (s.end_ms ?? 0) - (s.start_ms ?? 0))
                .FirstOrDefault();

            return longest == null ? (long?)null : longest.start_ms ?? 0;
        }

        /// <summary>任务收尾时输出本次刮削的请求结果汇总。</summary>
        public void LogRequestSummary()
        {
            var noData = Interlocked.Exchange(ref _noDataCount, 0);
            if (noData > 0)
                _logger.Info("IntroDbScrape - Source coverage: no data for {0} episode request(s) (normal for partially covered sources)", noData);

            if (!_noDataCodes.IsEmpty)
            {
                var codes = _noDataCodes
                    .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
                    .ToList();
                _noDataCodes.Clear();

                _logger.Info("IntroDbScrape - No-data codes: {0}",
                    string.Join(", ", codes.Select(kvp => string.Format("{0}={1}", kvp.Key, kvp.Value))));

                var mediaNotFound = codes.FirstOrDefault(kvp => kvp.Key == "media_not_found").Value;
                if (mediaNotFound > 0)
                    _logger.Warn("IntroDbScrape - media_not_found: {0} request(s); check TMDB/TVDB/IMDb id mapping for affected items",
                        mediaNotFound);
            }

            var mixed = Interlocked.Exchange(ref _mixedCount, 0);
            if (mixed > 0)
                _logger.Info("IntroDbScrape - Mixed-source merges: {0} (no source had both intro and credits)", mixed);

            if (!_requestCounts.IsEmpty)
            {
                var counts = string.Join(", ", _requestCounts.Select(kvp => string.Format("{0}={1}", kvp.Key, kvp.Value)));
                _logger.Info("IntroDbScrape - Requests: {0}", counts);
                _requestCounts.Clear();
            }

            if (_requestFailures.IsEmpty) return;

            var detail = string.Join(", ", _requestFailures.Select(kvp => string.Format("{0}={1}", kvp.Key, kvp.Value)));
            _logger.Info("IntroDbScrape - Request failures: {0}", detail);
            _requestFailures.Clear();
            _firstFailureLogged = false;
            Interlocked.Exchange(ref _rateLimitLogged, 0);
        }

        /// <summary>
        /// 刮削一部剧集的全部缺失片头片尾标记。返回写入条数。
        /// </summary>
        public async Task<int> ScrapeSeriesAsync(Series series, CancellationToken cancellationToken)
        {
            if (!_scrapingItems.TryAdd(series.InternalId, 0)) return 0;

            try
            {
                var tmdbId = series.GetProviderId(MetadataProviders.Tmdb);
                var tvdbId = series.GetProviderId(MetadataProviders.Tvdb);
                var imdbId = series.GetProviderId(MetadataProviders.Imdb);
                var mapping = GetTheIntroDbMapping(series);
                _logger.Debug("IntroDbScrape - TheIntroDB mapping for {0}: {1}", series.Name,
                    string.IsNullOrWhiteSpace(mapping) ? "default" : mapping);

                // 三种 id 都没有才放弃；只有 TMDB 不再作为硬门槛。
                if (string.IsNullOrEmpty(tmdbId) && string.IsNullOrEmpty(tvdbId) && string.IsNullOrEmpty(imdbId))
                {
                    _logger.Debug("IntroDbScrape - Series skipped (no TMDB/TVDB/IMDb id): {0}", series.Name);
                    return 0;
                }

                var episodes = series
                    .GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery
                    {
                        Recursive = true,
                        IncludeItemTypes = new[] { nameof(Episode) }
                    })
                    .OfType<Episode>()
                    .Where(e => e.IndexNumber.HasValue)
                    .OrderBy(e => e.ParentIndexNumber ?? 0)
                    .ThenBy(e => e.IndexNumber ?? 0)
                    .ToList();

                var marked = 0;
                var consecutiveNotFound = 0;

                foreach (var episode in episodes)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // 仅有 IntroDb 自身 #DB 标记的集允许重新刮削刷新；探测等外部来源不覆盖
                    if (Plugin.ChapterApi.HasNonDbIntro(episode) && Plugin.ChapterApi.HasCredits(episode)) continue;

                    if (consecutiveNotFound >= 50)
                    {
                        _logger.Warn("IntroDbScrape - Aborted after 50 consecutive items without data for {0}",
                            series.Name);
                        break;
                    }

                    var data = await GetMediaInfoAsync(tmdbId, episode.ParentIndexNumber, episode.IndexNumber,
                            cancellationToken,
                            imdbId: imdbId,
                            durationMs: episode.RunTimeTicks > 0 ? episode.RunTimeTicks / 10000 : null,
                            tvdbId: tvdbId,
                            tvdbEpisodeId: episode.GetProviderId(MetadataProviders.Tvdb),
                            mapping: mapping)
                        .ConfigureAwait(false);

                    if (data == null)
                    {
                        consecutiveNotFound++;
                        continue;
                    }

                    consecutiveNotFound = 0;

                    if (Plugin.ChapterApi.UpdateIntroDbMarkers(episode, data.intro, data.credits))
                    {
                        marked++;
                    }
                }

                if (marked > 0)
                {
                    _logger.Info("IntroDbScrape - Marked {0} episode(s) for {1}", marked, series.Name);
                }
                else
                {
                    // 一行聚合：源站无数据时不再逐集刷 Warn，改为剧集级汇总
                    _logger.Info("IntroDbScrape - No markers for {0} ({1} episode(s) checked)",
                        series.Name, episodes.Count);
                }

                return marked;
            }
            finally
            {
                _scrapingItems.TryRemove(series.InternalId, out _);
            }
        }

        /// <summary>
        /// 刮削一部电影的缺失片头片尾标记。返回是否写入。
        /// </summary>
        public async Task<bool> ScrapeMovieAsync(Movie movie, CancellationToken cancellationToken)
        {
            if (!_scrapingItems.TryAdd(movie.InternalId, 0)) return false;

            try
            {
                var tmdbId = movie.GetProviderId(MetadataProviders.Tmdb);
                var tvdbId = movie.GetProviderId(MetadataProviders.Tvdb);
                var imdbId = movie.GetProviderId(MetadataProviders.Imdb);

                if (string.IsNullOrEmpty(tmdbId) && string.IsNullOrEmpty(tvdbId) && string.IsNullOrEmpty(imdbId))
                {
                    _logger.Debug("IntroDbScrape - Movie skipped (no TMDB/TVDB/IMDb id): {0}", movie.Name);
                    return false;
                }

                var data = await GetMediaInfoAsync(tmdbId, null, null, cancellationToken,
                        imdbId: imdbId,
                        durationMs: movie.RunTimeTicks > 0 ? movie.RunTimeTicks / 10000 : null,
                        tvdbId: tvdbId)
                    .ConfigureAwait(false);

                if (data == null) return false;

                return Plugin.ChapterApi.UpdateIntroDbMarkers(movie, data.intro, data.credits);
            }
            finally
            {
                _scrapingItems.TryRemove(movie.InternalId, out _);
            }
        }

        /// <summary>
        /// 全局请求节流：各源共用一条时间线，取当前请求所需的最小间隔。
        /// 命中 429 后进入冷却窗口，冷却期内的请求统一顺延。
        /// </summary>
        private async Task ThrottleAsync(TimeSpan interval)
        {
            await _throttleLock.WaitAsync().ConfigureAwait(false);

            try
            {
                var target = _lastRequestTime + interval;
                if (_cooldownUntil > target) target = _cooldownUntil;

                var wait = target - DateTime.UtcNow;

                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait).ConfigureAwait(false);
                }

                _lastRequestTime = DateTime.UtcNow;
            }
            finally
            {
                _throttleLock.Release();
            }
        }
    }
}
