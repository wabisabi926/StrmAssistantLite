using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Querying;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace StrmAssistant.Common
{
    /// <summary>
    /// 章节相关的公共能力。片头片尾标记（IntroStart / IntroEnd / CreditsStart）已随功能整体移除，
    /// 这里只保留两件事：读取片头标记是否存在（供媒体信息提取跳过已处理条目）、章节图清理。
    /// </summary>
    public class ChapterApi
    {
        private readonly ILogger _logger;
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public ChapterApi(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _logger = Plugin.Instance.Logger;
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        /// <summary>
        /// 条目是否带片头标记。仅用于「已有标记就不重复探测」的判定，不写标记。
        /// </summary>
        public bool HasIntro(BaseItem item)
        {
            return _itemRepository.GetChapters(item, CancellationToken.None)
                .Any(c => c.MarkerType == MarkerType.IntroStart);
        }

        public void ClearChapterImages(BaseItem item)
        {
            if (DryRunMode.Skip($"clear chapter images: {item.Name}", _logger)) return;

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
