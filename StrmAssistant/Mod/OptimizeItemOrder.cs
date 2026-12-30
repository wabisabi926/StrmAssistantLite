using HarmonyLib;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using StrmAssistant.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using static StrmAssistant.Mod.PatchManager;

namespace StrmAssistant.Mod
{
    /// <summary>
    /// 媒体项目显示顺序优化（<c>OptimizeItemOrderPreferences</c> 四选）：
    ///   - NaturalSort                    → 由 PinyinSortName 的 SortName 数字补零实现（本模块不处理）
    ///   - ReverseSeasonOrder             → 剧集页「季」倒序（Series.SetAutoSorting 后翻转 IndexNumber）
    ///   - ReverseEpisodeOrder            → 季页「集」倒序（4.11 的集列表走 /Shows/{Id}/Episodes，结果反序）
    ///   - CollectionPerItemDateCreated   → 合集内条目按创建日期排序（BoxSet.SetSorting 后改写 OrderBy）
    ///
    /// 仅当至少选中一个本模块负责的选项时才打补丁；默认空 = 零行为变化。
    /// 挂钩点均为 Emby 4.11 的既有实现，方法缺失时逐项跳过（不影响其它模块）。
    /// </summary>
    public class OptimizeItemOrder : PatchBase<OptimizeItemOrder>
    {
        private static MethodInfo _seriesSetAutoSorting;
        private static MethodInfo _folderSetAutoSorting;
        private static MethodInfo _boxSetSetSorting;
        private static MethodInfo _getEpisodes;

        public OptimizeItemOrder()
        {
            var enabled = IsModuleEnabled();
            PatchTracker.IsFeatureEnabled = enabled;

            Initialize();

            if (enabled) Patch();
        }

        private static string Preferences =>
            Plugin.Instance.ExperienceEnhanceStore.GetOptions().LibraryOrder.OptimizeItemOrderPreferences;

        private static bool Has(string option) =>
            Preferences?.IndexOf(option, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>本模块负责的 3 个选项是否有任一被选中（NaturalSort 由 PinyinSortName 处理）。</summary>
        private static bool IsModuleEnabled() =>
            Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseSeasonOrder)) ||
            Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseEpisodeOrder)) ||
            Has(nameof(LibraryOrderOptions.ItemOrderOption.CollectionPerItemDateCreated));

        protected override void OnInitialize()
        {
            try
            {
                var autoSortSig = new[] { typeof(InternalItemsQuery), typeof(List<(string, SortOrder)>) };

                _seriesSetAutoSorting = typeof(Series).GetMethod("SetAutoSorting",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, autoSortSig, null);

                _folderSetAutoSorting = typeof(Folder).GetMethod("SetAutoSorting",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, autoSortSig, null);

                _boxSetSetSorting = typeof(BoxSet).GetMethod("SetSorting",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new[] { typeof(InternalItemsQuery) }, null);

                // 季页的集列表：4.11 网页端请求 /Shows/{Id}/Episodes，走 TvShowsService.Get(GetEpisodes)。
                // 这条路径不经过 Folder/Season 的 SetAutoSorting（实测翻 Descending 无效），只能在结果上反序。
                var embyApi = Assembly.Load("Emby.Api");
                var showsService = embyApi.GetType("Emby.Api.TvShowsService");
                var getEpisodesRequest = embyApi.GetType("Emby.Api.GetEpisodes");

                _getEpisodes = showsService?
                    .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "Get" && m.GetParameters().Length == 1 &&
                                         getEpisodesRequest != null &&
                                         m.GetParameters()[0].ParameterType == getEpisodesRequest);

                if (Plugin.Instance.DebugMode)
                {
                    Plugin.Instance.Logger.Debug(
                        $"OptimizeItemOrder: Series.SetAutoSorting={_seriesSetAutoSorting != null}, " +
                        $"Folder.SetAutoSorting={_folderSetAutoSorting != null}, " +
                        $"BoxSet.SetSorting={_boxSetSetSorting != null}, TvShows.GetEpisodes={_getEpisodes != null}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Instance.Logger.Warn("OptimizeItemOrder init failed: " + ex.Message);
            }
        }

        protected override void Prepare(bool apply)
        {
            // 逐项判空：PatchUnpatch 对 null 目标会把整个 tracker 置为 None
            if (_seriesSetAutoSorting != null)
                PatchUnpatch(PatchTracker, apply, _seriesSetAutoSorting, postfix: nameof(SetAutoSortingPostfix));

            if (_folderSetAutoSorting != null)
                PatchUnpatch(PatchTracker, apply, _folderSetAutoSorting, postfix: nameof(SetAutoSortingPostfix));

            if (_boxSetSetSorting != null)
                PatchUnpatch(PatchTracker, apply, _boxSetSetSorting, postfix: nameof(SetSortingPostfix));

            if (_getEpisodes != null)
            {
                PatchUnpatch(PatchTracker, apply, _getEpisodes,
                    prefix: nameof(GetEpisodesPrefix), postfix: nameof(GetEpisodesPostfix));
            }
        }

        /// <summary>一季的集数上限，用于把「按页取集」改成「一次取整季」再反转。</summary>
        private const int MaxEpisodesPerSeason = 10000;

        private static string SeasonIdOf(object request) =>
            request?.GetType().GetProperty("SeasonId")?.GetValue(request) as string;

        /// <summary>
        /// 反转必须拿到整季结果：网页端按 <c>Limit=30</c> 分页取集，只翻当前页会让集号错位，
        /// 因此在调用前把「指定季」的请求改成一页取完。
        /// </summary>
        [HarmonyPrefix]
        private static void GetEpisodesPrefix(object __0)
        {
            try
            {
                if (!Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseEpisodeOrder))) return;
                if (string.IsNullOrEmpty(SeasonIdOf(__0))) return;

                var type = __0.GetType();

                if (type.GetProperty("Limit")?.CanWrite == true)
                    type.GetProperty("Limit")?.SetValue(__0, MaxEpisodesPerSeason);

                if (type.GetProperty("StartIndex")?.CanWrite == true)
                    type.GetProperty("StartIndex")?.SetValue(__0, 0);
            }
            catch
            {
                // 取数失败不影响主流程
            }
        }

        /// <summary>
        /// 季页「集倒序」：把 <c>/Shows/{Id}/Episodes</c> 的结果按「季号分组、组内反转」，
        /// 保留季与季之间的先后，只把同一季里的集倒过来。
        /// </summary>
        [HarmonyPostfix]
        private static void GetEpisodesPostfix(object __0, ref object __result)
        {
            try
            {
                if (!Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseEpisodeOrder))) return;
                if (string.IsNullOrEmpty(SeasonIdOf(__0))) return;

                FlipEpisodesBySeason(ref __result);
            }
            catch
            {
                // 排序钩子失败不影响主流程
            }
        }

        [HarmonyPostfix]
        private static void SetAutoSortingPostfix(object __instance, InternalItemsQuery query,
            List<(string, SortOrder)> orderBy)
        {
            try
            {
                if (orderBy == null) return;

                if (__instance is Series)
                {
                    // 非递归 = 季列表
                    if (!query.Recursive && Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseSeasonOrder)))
                        FlipToDescending(orderBy, ItemSortBy.IndexNumber);
                }
                else if (__instance is Season)
                {
                    if (Has(nameof(LibraryOrderOptions.ItemOrderOption.ReverseEpisodeOrder)))
                        FlipToDescending(orderBy, ItemSortBy.IndexNumber);
                }
            }
            catch
            {
                // 排序钩子失败不影响主流程
            }
        }

        [HarmonyPostfix]
        private static void SetSortingPostfix(InternalItemsQuery query)
        {
            try
            {
                if (query == null) return;
                if (!Has(nameof(LibraryOrderOptions.ItemOrderOption.CollectionPerItemDateCreated))) return;

                // 合集条目按创建日期升序（需求未规定方向，这里取“创建时间顺序”）
                query.OrderBy = new[] { (ItemSortBy.DateCreated, SortOrder.Ascending) };
            }
            catch
            {
                // 同上
            }
        }

        /// <summary>
        /// 季页「集倒序」：把 <c>/Shows/{Id}/Episodes</c> 的结果按「季号分组、组内反转」，
        /// 保留季与季之间的先后，只把同一季里的集倒过来；分页返回时不动，避免页码错位。
        /// </summary>
        private static void FlipEpisodesBySeason(ref object __result)
        {
            if (!(__result is QueryResult<BaseItemDto> result)) return;

            var items = result.Items;
            if (items == null || items.Length < 2) return;

            // TotalRecordCount 大于本页条数说明只取了一页，反转会错位
            if (result.TotalRecordCount > items.Length) return;

            var reversed = new List<BaseItemDto>(items.Length);

            for (var i = 0; i < items.Length;)
            {
                var seasonNumber = items[i].ParentIndexNumber;
                var end = i + 1;
                while (end < items.Length && items[end].ParentIndexNumber == seasonNumber) end++;

                for (var k = end - 1; k >= i; k--) reversed.Add(items[k]);
                i = end;
            }

            result.Items = reversed.ToArray();
        }

        private static void FlipToDescending(List<(string, SortOrder)> orderBy, string field)
        {
            for (var i = 0; i < orderBy.Count; i++)
            {
                if (string.Equals(orderBy[i].Item1, field, StringComparison.OrdinalIgnoreCase) &&
                    orderBy[i].Item2 != SortOrder.Descending)
                {
                    orderBy[i] = (orderBy[i].Item1, SortOrder.Descending);
                }
            }
        }
    }
}
