using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Querying;
using StrmAssistant.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static StrmAssistant.Options.Utility;

namespace StrmAssistant.Common
{
    /// <summary>
    /// 章节相关的公共能力：片头/片尾标记（IntroStart / IntroEnd / CreditsStart）的读取、写入与校验，
    /// 以及章节图清理。标记写入分两种来源：播放探测写入 #SA 后缀，在线刮削写入 #DB 后缀；
    /// 在线刮削只补缺失或更新自身 #DB 标记，不覆盖原生检测/播放探测写入的标记。
    /// </summary>
    public class ChapterApi
    {
        private readonly ILogger _logger;
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        private const string MarkerSuffix = "#SA";

        // IntroDb 源数据质量参差：过短的 intro（如 0.011s）会被客户端误判并触发跳集，
        // 过晚的 credits 也会让“跳过片尾”行为异常。以下为写入前的合理性下限/保护。
        private static readonly long MinIntroDurationTicks = TimeSpan.FromSeconds(10).Ticks;
        private static readonly long MinCreditsStartTicks = TimeSpan.FromSeconds(60).Ticks;
        private static readonly long CreditsEndGuardTicks = TimeSpan.FromSeconds(5).Ticks;

        public ChapterApi(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _logger = Plugin.Instance.Logger;
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        public bool HasIntro(BaseItem item)
        {
            return _itemRepository.GetChapters(item, CancellationToken.None)
                .Any(c => c.MarkerType == MarkerType.IntroStart);
        }

        /// <summary>
        /// 是否存在非 IntroDb 来源的片头标记（探测 #SA、其他插件或原生），用于判断能否用 #DB 刷新。
        /// </summary>
        public bool HasNonDbIntro(BaseItem item)
        {
            return _itemRepository.GetChapters(item, CancellationToken.None).Any(c =>
                c.MarkerType == MarkerType.IntroStart &&
                !c.Name.EndsWith(DbMarkerSuffix, StringComparison.Ordinal));
        }

        public long? GetIntroStart(BaseItem item)
        {
            var introStart = _itemRepository.GetChapters(item, CancellationToken.None)
                .FirstOrDefault(c => c.MarkerType == MarkerType.IntroStart);

            return introStart?.StartPositionTicks;
        }

        public long? GetIntroEnd(BaseItem item)
        {
            var introEnd = _itemRepository.GetChapters(item, CancellationToken.None)
                .FirstOrDefault(c => c.MarkerType == MarkerType.IntroEnd);

            return introEnd?.StartPositionTicks;
        }

        public bool HasCredits(BaseItem item)
        {
            return _itemRepository.GetChapters(item, CancellationToken.None)
                .Any(c => c.MarkerType == MarkerType.CreditsStart);
        }

        public long? GetCreditsStart(BaseItem item)
        {
            var creditsStart = _itemRepository.GetChapters(item, CancellationToken.None)
                .FirstOrDefault(c => c.MarkerType == MarkerType.CreditsStart);

            return creditsStart?.StartPositionTicks;
        }

        public void UpdateIntro(Episode item, SessionInfo session, long introStartPositionTicks,
            long introEndPositionTicks)
        {
            if (introStartPositionTicks > introEndPositionTicks) return;

            var resultEpisodes = FetchEpisodes(item, MarkerType.IntroEnd);

            foreach (var episode in resultEpisodes)
            {
                var chapters = _itemRepository.GetChapters(episode);

                chapters.RemoveAll(c => c.MarkerType == MarkerType.IntroStart || c.MarkerType == MarkerType.IntroEnd);

                var introStart = new ChapterInfo
                {
                    Name = MarkerType.IntroStart + MarkerSuffix,
                    MarkerType = MarkerType.IntroStart,
                    StartPositionTicks = introStartPositionTicks
                };
                chapters.Add(introStart);
                var introEnd = new ChapterInfo
                {
                    Name = MarkerType.IntroEnd + MarkerSuffix,
                    MarkerType = MarkerType.IntroEnd,
                    StartPositionTicks = introEndPositionTicks
                };
                chapters.Add(introEnd);

                chapters.Sort((c1, c2) => c1.StartPositionTicks.CompareTo(c2.StartPositionTicks));

                ChapterSaveCompat.Save(_itemRepository, episode.InternalId, chapters,
                    MarkerType.IntroStart, MarkerType.IntroEnd);
            }

            _logger.Info("Intro marker updated by " + session.UserName + " for " +
                         item.SeriesName + " - " + item.Season?.Name + " - " + item.Season?.Path);
            var introStartTime = new TimeSpan(introStartPositionTicks).ToString(@"hh\:mm\:ss\.fff");
            _logger.Info("Intro start time: " + introStartTime);
            var introEndTime = new TimeSpan(introEndPositionTicks).ToString(@"hh\:mm\:ss\.fff");
            _logger.Info("Intro end time: " + introEndTime);
        }

        public void UpdateCredits(Episode item, SessionInfo session, long creditsDurationTicks)
        {
            var resultEpisodes = FetchEpisodes(item, MarkerType.CreditsStart);

            foreach (var episode in resultEpisodes)
            {
                if (episode.RunTimeTicks.HasValue)
                {
                    if (episode.RunTimeTicks.Value - creditsDurationTicks > 0)
                    {
                        var chapters = _itemRepository.GetChapters(episode);
                        chapters.RemoveAll(c => c.MarkerType == MarkerType.CreditsStart);

                        var creditsStart = new ChapterInfo
                        {
                            Name = MarkerType.CreditsStart + MarkerSuffix,
                            MarkerType = MarkerType.CreditsStart,
                            StartPositionTicks = episode.RunTimeTicks.Value - creditsDurationTicks
                        };
                        chapters.Add(creditsStart);

                        chapters.Sort((c1, c2) => c1.StartPositionTicks.CompareTo(c2.StartPositionTicks));

                        ChapterSaveCompat.Save(_itemRepository, episode.InternalId, chapters,
                            MarkerType.CreditsStart);
                    }
                }
            }

            _logger.Info("Credits marker updated by " + session.UserName + " for " +
                         item.SeriesName + " - " + item.Season?.Name + " - " + item.Season?.Path);
            var creditsDuration = new TimeSpan(creditsDurationTicks).ToString(@"hh\:mm\:ss\.fff");
            _logger.Info("Credits duration: " + creditsDuration);
        }

        private static bool IsMarkerAddedByIntroSkip(ChapterInfo chapter)
        {
            return chapter.Name != null && chapter.Name.EndsWith(MarkerSuffix);
        }

        /// <summary>
        /// IntroDb 刮削标记后缀，区别于播放行为探测的 #SA，用于识别与更新自身写入的标记。
        /// </summary>
        public const string DbMarkerSuffix = "#DB";

        /// <summary>
        /// 多人提交时取时长最长的片段（社区数据里最长的通常是完整片头/片尾）。
        /// </summary>
        internal static IntroDbApi.IntroDbSegment PickLongestSegment(List<IntroDbApi.IntroDbSegment> segments)
        {
            if (segments == null || segments.Count == 0) return null;

            // TheIntroDB 的电影 intro 常只给 end_ms（start_ms=null），按起点 0 处理；
            // 两端都缺的片段无法定位，直接丢弃。
            return segments
                .Where(s => s.start_ms.HasValue || s.end_ms.HasValue)
                .OrderByDescending(s => (s.end_ms ?? 0) - (s.start_ms ?? 0))
                .FirstOrDefault();
        }

        /// <summary>
        /// 把 IntroDb 的毫秒时间换算为 Emby ticks；缺少结束时间时用片长补足，并限制不超过片长。
        /// </summary>
        internal static (long StartTicks, long EndTicks) GetIntroMarkerTicks(
            IntroDbApi.IntroDbSegment segment, long? runtimeTicks)
        {
            var startTicks = (segment.start_ms ?? 0) * TimeSpan.TicksPerMillisecond;
            var endTicks = segment.end_ms.HasValue
                ? segment.end_ms.Value * TimeSpan.TicksPerMillisecond
                : runtimeTicks ?? startTicks;

            if (runtimeTicks.HasValue && endTicks > runtimeTicks.Value) endTicks = runtimeTicks.Value;

            return (startTicks, endTicks);
        }

        /// <summary>
        /// IntroDb 片头区间是否合理：至少 10 秒，且不超过片长的一半。
        /// 坏数据直接丢弃，避免客户端把“0 → 0.011s”当成片头已结束而跳集。
        /// </summary>
        internal static bool IsValidIntroRange(long startTicks, long endTicks, long? runtimeTicks)
        {
            if (startTicks < 0 || endTicks - startTicks < MinIntroDurationTicks) return false;
            if (!runtimeTicks.HasValue) return true;

            return endTicks <= runtimeTicks.Value && endTicks <= runtimeTicks.Value / 2;
        }

        /// <summary>
        /// IntroDb 片尾起点是否合理：不能早于 60 秒，也不能晚于片长的最后 5 秒。
        /// </summary>
        internal static bool IsValidCreditsStart(long startTicks, long? runtimeTicks)
        {
            if (startTicks < MinCreditsStartTicks) return false;

            return !runtimeTicks.HasValue || startTicks <= runtimeTicks.Value - CreditsEndGuardTicks;
        }

        private static bool IsDbMarker(ChapterInfo chapter) =>
            chapter?.Name != null && chapter.Name.EndsWith(DbMarkerSuffix, StringComparison.Ordinal);

        /// <summary>
        /// 移除旧版本写入的非法 #DB 片头标记；外部来源的标记不动。
        /// 只有首尾都存在时才判断区间，避免删掉等待补全的单端标记。
        /// </summary>
        private static bool RemoveInvalidDbIntroMarkers(List<ChapterInfo> chapters, long? runtimeTicks)
        {
            if (chapters == null) return false;

            var starts = chapters
                .Where(c => c.MarkerType == MarkerType.IntroStart && IsDbMarker(c))
                .ToList();
            var ends = chapters
                .Where(c => c.MarkerType == MarkerType.IntroEnd && IsDbMarker(c))
                .ToList();

            if (starts.Count == 0 || ends.Count == 0) return false;

            var start = starts.Min(c => c.StartPositionTicks);
            var end = ends.Max(c => c.StartPositionTicks);
            if (IsValidIntroRange(start, end, runtimeTicks)) return false;

            chapters.RemoveAll(c => IsDbMarker(c) &&
                                    (c.MarkerType == MarkerType.IntroStart ||
                                     c.MarkerType == MarkerType.IntroEnd));
            return true;
        }

        /// <summary>移除旧版本写入的非法 #DB 片尾标记；合法标记和外部来源保留。</summary>
        private static bool RemoveInvalidDbCreditsMarker(List<ChapterInfo> chapters, long? runtimeTicks)
        {
            if (chapters == null) return false;

            var invalid = chapters
                .Where(c => c.MarkerType == MarkerType.CreditsStart && IsDbMarker(c) &&
                            !IsValidCreditsStart(c.StartPositionTicks, runtimeTicks))
                .ToList();

            if (invalid.Count == 0) return false;

            chapters.RemoveAll(c => c.MarkerType == MarkerType.CreditsStart && IsDbMarker(c) &&
                                    !IsValidCreditsStart(c.StartPositionTicks, runtimeTicks));
            return true;
        }

        /// <summary>
        /// 写入 IntroDb 刮削的片头/片尾标记：仅填充缺失（不覆盖探测或其他来源），
        /// 自身上一轮的 #DB 标记允许更新。返回是否发生写入。
        /// </summary>
        public bool UpdateIntroDbMarkers(BaseItem item, List<IntroDbApi.IntroDbSegment> intro,
            List<IntroDbApi.IntroDbSegment> credits)
        {
            var changed = false;
            var updatedMarkers = new List<MarkerType>();
            var chapters = _itemRepository.GetChapters(item);
            var runtime = item.RunTimeTicks;

            // 历史坏标记自愈：旧版本写入的 #DB 标记如果本身不合法，在本次刮削时移除。
            // 只清理 #DB 自己的标记，外部来源（探测/其他插件）不动。
            if (RemoveInvalidDbIntroMarkers(chapters, runtime))
            {
                changed = true;
                updatedMarkers.Add(MarkerType.IntroStart);
                _logger.Info($"IntroDbScrape - Removed invalid existing intro marker for {item.Name}");
            }

            if (RemoveInvalidDbCreditsMarker(chapters, runtime))
            {
                changed = true;
                updatedMarkers.Add(MarkerType.CreditsStart);
                _logger.Info($"IntroDbScrape - Removed invalid existing credits marker for {item.Name}");
            }

            var introSegment = PickLongestSegment(intro);
            var creditsSegment = PickLongestSegment(credits);

            if (introSegment != null)
            {
                var hasExternalIntro = chapters.Any(c =>
                    (c.MarkerType == MarkerType.IntroStart || c.MarkerType == MarkerType.IntroEnd) &&
                    !c.Name.EndsWith(DbMarkerSuffix, StringComparison.Ordinal));

                if (!hasExternalIntro)
                {
                    var (introStartTicks, introEndTicks) = GetIntroMarkerTicks(introSegment, runtime);

                    if (IsValidIntroRange(introStartTicks, introEndTicks, runtime))
                    {
                        chapters.RemoveAll(c =>
                            c.MarkerType == MarkerType.IntroStart || c.MarkerType == MarkerType.IntroEnd);

                        chapters.Add(new ChapterInfo
                        {
                            Name = MarkerType.IntroStart + DbMarkerSuffix,
                            MarkerType = MarkerType.IntroStart,
                            StartPositionTicks = introStartTicks
                        });
                        chapters.Add(new ChapterInfo
                        {
                            Name = MarkerType.IntroEnd + DbMarkerSuffix,
                            MarkerType = MarkerType.IntroEnd,
                            StartPositionTicks = introEndTicks
                        });

                        changed = true;
                        updatedMarkers.Add(MarkerType.IntroStart);
                        _logger.Info("IntroDbScrape - Intro marker {0}-{1} for {2}",
                            new TimeSpan(introStartTicks).ToString(@"hh\:mm\:ss"),
                            new TimeSpan(introEndTicks).ToString(@"hh\:mm\:ss"), item.Name);
                    }
                    else
                    {
                        _logger.Debug(
                            $"IntroDbScrape - Discarded invalid intro marker {introStartTicks}-{introEndTicks} for {item.Name}");
                    }
                }
            }

            if (creditsSegment?.start_ms != null)
            {
                var hasExternalCredits = chapters.Any(c =>
                    c.MarkerType == MarkerType.CreditsStart &&
                    !c.Name.EndsWith(DbMarkerSuffix, StringComparison.Ordinal));

                var creditsStartTicks = creditsSegment.start_ms.Value * TimeSpan.TicksPerMillisecond;

                if (!hasExternalCredits && IsValidCreditsStart(creditsStartTicks, runtime))
                {
                    chapters.RemoveAll(c => c.MarkerType == MarkerType.CreditsStart);

                    chapters.Add(new ChapterInfo
                    {
                        Name = MarkerType.CreditsStart + DbMarkerSuffix,
                        MarkerType = MarkerType.CreditsStart,
                        StartPositionTicks = creditsStartTicks
                    });

                    changed = true;
                    updatedMarkers.Add(MarkerType.CreditsStart);
                    _logger.Info("IntroDbScrape - Credits marker {0} for {1}",
                        new TimeSpan(creditsStartTicks).ToString(@"hh\:mm\:ss"), item.Name);
                }
                else if (!hasExternalCredits)
                {
                    _logger.Debug(
                        $"IntroDbScrape - Discarded invalid credits marker {creditsStartTicks} for {item.Name}");
                }
            }

            if (changed)
            {
                chapters.Sort((c1, c2) => c1.StartPositionTicks.CompareTo(c2.StartPositionTicks));
                Mod.IntroMarkerProtector.BypassInstance(item);
                try
                {
                    ChapterSaveCompat.Save(_itemRepository, item.InternalId, chapters, updatedMarkers.ToArray());
                }
                finally
                {
                    Mod.IntroMarkerProtector.ClearBypass();
                }
            }

            return changed;
        }

        private static bool AllowOverwrite(ChapterInfo chapter)
        {
            return IsMarkerAddedByIntroSkip(chapter) ||
                   IsIntroSkipPreferenceSelected(IntroSkipPlaybackOptions.IntroSkipPreference.ResetAndOverwrite);
        }

        private static BaseItem[] GetEpisodesInSeason(Season season, int? minIndexNumber = null)
        {
            return season.GetEpisodes(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { nameof(Episode) },
                    HasPath = true,
                    MediaTypes = new[] { MediaType.Video },
                    MinIndexNumber = minIndexNumber ?? 1,
                    OrderBy = new (string, SortOrder)[] { (ItemSortBy.IndexNumber, SortOrder.Ascending) }
                })
                .Items;
        }

        public List<BaseItem> FetchEpisodes(Episode item, MarkerType markerType)
        {
            var episodesInSeason = GetEpisodesInSeason(item.Season);

            var priorEpisodesWithoutMarkers = episodesInSeason.Where(e => e.IndexNumber < item.IndexNumber)
                .Where(e =>
                {
                    if (!Plugin.LibraryApi.HasMediaInfo(e)) return false;

                    var chapters = _itemRepository.GetChapters(e);
                    switch (markerType)
                    {
                        case MarkerType.IntroEnd:
                        {
                            var hasIntroStart = chapters.Any(c => c.MarkerType == MarkerType.IntroStart);
                            var hasIntroEnd = chapters.Any(c => c.MarkerType == MarkerType.IntroEnd);
                            return !hasIntroStart || !hasIntroEnd;
                        }
                        case MarkerType.CreditsStart:
                            var hasCredits = chapters.Any(c => c.MarkerType == MarkerType.CreditsStart);
                            return !hasCredits;
                    }

                    return false;
                });

            var currentEpisodes = episodesInSeason.Where(e => e.IndexNumber == item.IndexNumber);

            var followingEpisodes = episodesInSeason.Where(e => e.IndexNumber > item.IndexNumber)
                .Where(e =>
                {
                    if (!Plugin.LibraryApi.HasMediaInfo(e)) return false;

                    var chapters = _itemRepository.GetChapters(e);
                    switch (markerType)
                    {
                        case MarkerType.IntroEnd:
                        {
                            var hasIntroStart = chapters.Any(c =>
                                c.MarkerType == MarkerType.IntroStart && !AllowOverwrite(c));
                            var hasIntroEnd = chapters.Any(c =>
                                c.MarkerType == MarkerType.IntroEnd && !AllowOverwrite(c));
                            return !hasIntroStart || !hasIntroEnd;
                        }
                        case MarkerType.CreditsStart:
                            var hasCredits = chapters.Any(c =>
                                c.MarkerType == MarkerType.CreditsStart && !AllowOverwrite(c));
                            return !hasCredits;
                    }

                    return false;
                });

            var result = priorEpisodesWithoutMarkers.Concat(currentEpisodes).Concat(followingEpisodes).ToList();
            return result;
        }

        public void RemoveSeasonIntroCreditsMarkers(Episode item, SessionInfo session)
        {
            var episodesInSeason = GetEpisodesInSeason(item.Season, item.IndexNumber);

            foreach (var episode in episodesInSeason)
            {
                RemoveIntroCreditsMarkers(episode);
            }

            _logger.Info("Intro and Credits markers are cleared by " + session.UserName + " since " + item.Name +
                         " in " + item.SeriesName + " - " + item.Season?.Name + " - " + item.Season?.Path);
        }

        public void RemoveIntroCreditsMarkers(BaseItem item)
        {
            var chapters = _itemRepository.GetChapters(item);
            chapters.RemoveAll(c =>
                c.MarkerType == MarkerType.IntroStart || c.MarkerType == MarkerType.IntroEnd ||
                c.MarkerType == MarkerType.CreditsStart);

            // 用户主动清除：两个 bypass 都要放行，否则标记会被保护逻辑合并回来
            Mod.ChapterChangeTracker.BypassInstance(item);
            Mod.IntroMarkerProtector.BypassInstance(item);
            try
            {
                _itemRepository.SaveChapters(item.InternalId, chapters);
            }
            finally
            {
                Mod.IntroMarkerProtector.ClearBypass();
                Mod.ChapterChangeTracker.ClearBypass();
            }
        }

        public void ClearChapterImages(BaseItem item)
        {
            var chapters = _itemRepository.GetChapters(item);
            var changed = false;

            foreach (var chapter in chapters)
            {
                if (string.IsNullOrEmpty(chapter.ImagePath)) continue;

                try
                {
                    if (File.Exists(chapter.ImagePath))
                    {
                        File.Delete(chapter.ImagePath);
                    }
                }
                catch (Exception e)
                {
                    _logger.Warn($"ChapterImageClear - Failed to delete {chapter.ImagePath}: {e.Message}");
                }

                chapter.ImagePath = null;
                chapter.ImageDateModified = DateTime.MinValue;
                changed = true;
            }

            if (changed)
            {
                _itemRepository.SaveChapters(item.InternalId, chapters);
            }

            DeleteBifFiles(item);

            _logger.Info("ChapterImageClear - " + item.Name + " - " + item.Path);
        }

        private void DeleteBifFiles(BaseItem item)
        {
            try
            {
                var directory = Path.GetDirectoryName(item.Path);
                var basename = Path.GetFileNameWithoutExtension(item.Path);

                if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(basename) || !Directory.Exists(directory))
                    return;

                foreach (var bif in Directory.GetFiles(directory, basename + "*.bif"))
                {
                    try
                    {
                        File.Delete(bif);
                        _logger.Info("ChapterImageClear - Deleted BIF: " + bif);
                    }
                    catch (Exception e)
                    {
                        _logger.Warn($"ChapterImageClear - Failed to delete BIF {bif}: {e.Message}");
                    }
                }
            }
            catch (Exception e)
            {
                _logger.Warn($"ChapterImageClear - Failed to enumerate BIF for {item.Path}: {e.Message}");
            }
        }

        /// <summary>
        /// 展开「清除章节图」的作用对象：剧集/季走整季展开，单集与电影返回自身。
        /// </summary>
        public List<BaseItem> FetchClearChapterImageItems(List<BaseItem> clearItems)
        {
            var query = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { nameof(Episode) },
                HasPath = true,
                MediaTypes = new[] { MediaType.Video }
            };

            if (!clearItems.Any())
            {
                var libraryPaths = GetVideoLibraryPaths();
                if (libraryPaths.Count == 0) return new List<BaseItem>();

                query.PathStartsWithAny = libraryPaths.ToArray();
                return _libraryManager.GetItemList(query).ToList();
            }

            var results = new List<BaseItem>();

            foreach (var item in clearItems)
            {
                if (item is Series series)
                {
                    query.SeriesPresentationUniqueKey = series.PresentationUniqueKey;
                    query.ParentWithPresentationUniqueKey = null;

                    results.AddRange(_libraryManager.GetItemList(query));
                }
                else if (item is Season season)
                {
                    query.ParentWithPresentationUniqueKey = season.PresentationUniqueKey;
                    query.SeriesPresentationUniqueKey = null;

                    results.AddRange(_libraryManager.GetItemList(query));
                }
                else if (item is Episode || item is Movie)
                {
                    results.Add(item);
                }
            }

            return results.GroupBy(i => i.InternalId).Select(g => g.First()).ToList();
        }

        private List<string> GetVideoLibraryPaths()
        {
            var libraries = _libraryManager.GetVirtualFolders()
                .Where(f => f.CollectionType == CollectionType.TvShows.ToString() || f.CollectionType is null)
                .ToList();

            _logger.Info("ChapterImageClear - LibraryScope: " +
                         (libraries.Any() ? string.Join(", ", libraries.Select(l => l.Name)) : "EMPTY"));

            return libraries.SelectMany(l => l.Locations)
                .Select(ls => ls.EndsWith(Path.DirectorySeparatorChar.ToString())
                    ? ls
                    : ls + Path.DirectorySeparatorChar)
                .ToList();
        }
    }
}
