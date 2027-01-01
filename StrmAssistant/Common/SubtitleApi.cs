using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using System.Threading;

namespace StrmAssistant.Common
{
    /// <summary>
    /// 外挂轨道语言标签规范化。原先同时承载「外挂字幕/音轨探测与刷新」，
    /// 该能力已随精简移除，这里只保留语言规范化（含任务入口）。
    /// </summary>
    public class SubtitleApi
    {
        private readonly IItemRepository _itemRepository;

        public SubtitleApi(IItemRepository itemRepository)
        {
            _itemRepository = itemRepository;
        }

        /// <summary>
        /// 开关读取。放在静态方法里，便于任务与补丁路径共用同一判定。
        /// </summary>
        internal static bool IsLanguageNormalizeEnabled()
        {
            try
            {
                return Plugin.Instance?.MediaInfoExtractStore?.GetOptions()?.MediaInfoPersist?.NormalizeTrackLanguage == true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 就地改写单个外挂轨道的语言标签。判定不出来或与现状一致时不动并返回 false。
        /// 只处理外挂轨道：内嵌轨道的语言来自 ffprobe，通常比文件名可靠，不应被覆盖。
        /// </summary>
        internal static bool NormalizeStreamTags(MediaStream stream)
        {
            if (stream == null || string.IsNullOrEmpty(stream.Path)) return false;

            var normalization = SubtitleLanguageNormalizer.Normalize(stream.Path, stream.Language, stream.Title,
                stream.IsForced, stream.IsHearingImpaired);

            if (!normalization.HasChange) return false;

            stream.Language = normalization.Language;
            stream.Title = normalization.Title;
            if (normalization.IsForced.HasValue) stream.IsForced = normalization.IsForced.Value;
            if (normalization.IsHearingImpaired.HasValue) stream.IsHearingImpaired = normalization.IsHearingImpaired.Value;

            return true;
        }

        /// <summary>
        /// 规范化一个条目上全部外挂音轨与字幕，返回实际修正的轨道数。
        /// 仅在确有变化时落库，并按需同步重写 *-mediainfo.json——
        /// 否则 LiteRestoreMediaInfoTask 会用旧 json 把修正覆盖回去。
        /// </summary>
        public int NormalizeTrackLanguages(BaseItem item, bool persistMediaInfo)
        {
            if (item == null) return 0;
            if (!IsLanguageNormalizeEnabled()) return 0;

            var streams = item.GetMediaStreams();
            if (streams == null || streams.Count == 0) return 0;

            var changed = 0;
            foreach (var stream in streams)
            {
                if (!stream.IsExternal) continue;
                if (stream.Type != MediaStreamType.Audio && stream.Type != MediaStreamType.Subtitle) continue;
                if (NormalizeStreamTags(stream)) changed++;
            }

            if (changed == 0) return 0;

            _itemRepository.SaveMediaStreams(item.InternalId, streams, CancellationToken.None);

            if (persistMediaInfo && Plugin.LibraryApi.IsLibraryInScope(item))
            {
                _ = Plugin.MediaInfoApi.SerializeMediaInfo(item.InternalId, null, true, "Track Language Normalize")
                    .ConfigureAwait(false);
            }

            return changed;
        }
    }
}
