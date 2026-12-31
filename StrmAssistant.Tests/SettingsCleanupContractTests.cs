using Emby.Web.GenericEdit.Elements.List;
using StrmAssistant.Options;
using System;
using System.IO;
using Xunit;

namespace StrmAssistant.Tests
{
    public class SettingsCleanupContractTests
    {
        [Fact]
        public void PatchLifecycle_SynchronizesFeatureFlag()
        {
            var source = ReadSource("StrmAssistant/Mod/PatchBase.cs");

            Assert.Contains("PatchTracker.IsFeatureEnabled = true", source);
            Assert.Contains("PatchTracker.IsFeatureEnabled = false", source);
        }

        [Fact]
        public void ChapterSerialization_UsesTrackedBackgroundTasks()
        {
            var source = ReadSource("StrmAssistant/Mod/ChapterChangeTracker.cs");

            Assert.Contains("BackgroundTaskRunner.Run", source);
            Assert.DoesNotContain("ConfigureAwait(false)", source);
        }

        [Fact]
        public void SettingsConditions_DependOnMasterSwitches()
        {
            var hdr = ReadSource("StrmAssistant/Options/HdrTaggingOptions.cs");
            var network = ReadSource("StrmAssistant/Options/NetworkOptions.cs");

            Assert.Contains("[EnabledCondition(nameof(EnableHdrTagging), SimpleCondition.IsTrue)]", hdr);
            Assert.DoesNotContain("ProxyServerStatus.StatusText = string.Empty", network);
        }

        [Fact]
        public void SettingsConditions_FollowSourceAndEmbyVersion()
        {
            var community = ReadSource("StrmAssistant/Options/CommunityRatingOptions.cs");
            var experience = ReadSource("StrmAssistant/Options/ExperienceEnhanceOptions.cs");

            Assert.Contains("[VisibleCondition(nameof(IsTmdbSource), SimpleCondition.IsTrue)]", community);
            Assert.Contains("[VisibleCondition(nameof(HasCommunityRatingSource), SimpleCondition.IsTrue)]", community);
            Assert.Contains("MultipleVersions", experience);
        }

        [Fact]
        public void DynamicResultLists_RequireItemsBeforeShowing()
        {
            var merge = new VersionMergeOptions { MergeMultiVersion = true };
            Assert.False(merge.HasSplitMoviesProgress);
            merge.SplitMoviesProgress.Add(new GenericListItem());
            Assert.True(merge.HasSplitMoviesProgress);
        }

        [Fact]
        public void SettingsStyle_HidesEmptySubtitleWithoutSearchOrCleanupScript()
        {
            var source = ReadSource("StrmAssistant/Web/Resources/strmassistant.js");

            Assert.DoesNotContain("setupOptionsSearch", source);
            Assert.DoesNotContain("sa-options-search", source);
            Assert.DoesNotContain("originalDisplays", source);
            Assert.DoesNotContain("removeEmptySubCaptions", source);
            // 4.11 已原生隐藏空副标题（.mainContentParent.fieldsets>.mainSubTitle:empty），旧的 verticalSection 注入已移除
            Assert.DoesNotContain("sa-settings-style", source);
            Assert.DoesNotContain("verticalSection:has", source);
            Assert.Contains("sa-ui-style", source);
        }

        [Fact]
        public void WebUiInjection_UsesSharedCardIdAndThemeClasses()
        {
            var source = ReadSource("StrmAssistant/Web/Resources/strmassistant.js");

            // 4.11 卡片根节点没有 data-id（虚拟列表绑定）且会复用节点：不得再按 data-id 选卡片或写布尔 done 标记
            Assert.DoesNotContain("querySelectorAll('.card[data-id]", source);
            Assert.DoesNotContain("card[data-id]:not", source);
            Assert.DoesNotContain("data-douban-badge", source);
            Assert.DoesNotContain("data-mv-card", source);
            // 4.11 详情页兜底容器为 .detail-mediaInfoPrimary；旧 .itemMiscInfo* 选择器不存在
            Assert.DoesNotContain("querySelector('.itemMiscInfo", source);
            // 角标/药丸改为类样式，不再写死深色主题绿
            Assert.DoesNotContain("#7ee787", source);
            Assert.Contains("function itemIdOf(card)", source);
            Assert.Contains(".cardCountIndicator", source);
            Assert.Contains("data-sa-badge-id", source);
            Assert.Contains("data-sa-mv-id", source);
        }

        [Fact]
        public void NormalizeTrackLanguage_LivesInMediaInfoPersistGroup()
        {
            var options = ReadSource("StrmAssistant/Options/MediaInfoPersistOptions.cs");
            var subtitleApi = ReadSource("StrmAssistant/Common/SubtitleApi.cs");

            Assert.Contains("public bool NormalizeTrackLanguage", options);
            Assert.Contains("MediaInfoExtractStore", subtitleApi);
            Assert.DoesNotContain("ExperienceEnhanceStore", subtitleApi);
        }

        private static string ReadSource(string relativePath)
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", ".."));
            return File.ReadAllText(Path.Combine(root, relativePath));
        }
    }
}
