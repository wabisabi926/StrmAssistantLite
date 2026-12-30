using StrmAssistant.Properties;
using System.Globalization;
using Xunit;

namespace StrmAssistant.Tests
{
    public class AdaptationCopyTests
    {
        private const string BoxSetsKey =
            "UIFunctionOptions_NoBoxsetsAutoCreation_Prevent_automatic_boxset_library_creation__Default_is_OFF_";
        private const string FolderLimitKey =
            "ExperienceEnhanceOptions_FolderVideoGroupingLimit_Maximum_number_of_videos_in_the_same_folder_eligible_for_multi_version_merge__8_is_the_Emby_default__Default_is_8_";

        [Theory]
        [InlineData("zh-CN", BoxSetsKey, "从用户视图隐藏合集媒体库，并阻止可拦截的自动创建")]
        [InlineData("zh-Hant", BoxSetsKey, "從使用者檢視隱藏合集媒體庫，並阻止可攔截的自動建立")]
        [InlineData("en-US", BoxSetsKey, "blocks auto-creation where Emby allows interception")]
        [InlineData("zh-CN", FolderLimitKey, "Emby 默认值为 8")]
        [InlineData("zh-Hant", FolderLimitKey, "Emby 預設值為 8")]
        [InlineData("en-US", FolderLimitKey, "The Emby default is 8")]
        public void AdaptationCopy_UsesCurrentCapabilityWording(string cultureName, string key, string expected)
        {
            var value = Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(cultureName));

            Assert.Contains(expected, value);
        }

        [Theory]
        [InlineData("zh-CN", "MetadataEnhanceOptions_CommunityRatingSource_Description", "TMDb 直接取分，IMDb 经 MdbList")]
        [InlineData("zh-Hant", "MetadataEnhanceOptions_CommunityRatingSource_Description", "TMDb 直接取分，IMDb 經 MdbList")]
        [InlineData("en-US", "MetadataEnhanceOptions_CommunityRatingSource_Description", "TMDb directly, IMDb via MdbList")]
        [InlineData("zh-CN", "ModOptions_ProxyServer_Enable_http_proxy_server__Blank_is_OFF_", "通过连通性测试后启用")]
        [InlineData("zh-Hant", "ModOptions_ProxyServer_Enable_http_proxy_server__Blank_is_OFF_", "通過連線測試後啟用")]
        [InlineData("en-US", "ModOptions_ProxyServer_Enable_http_proxy_server__Blank_is_OFF_", "successful connectivity test")]
        [InlineData("zh-CN", "NetworkOptions_ProxyMode_Global_proxies_all_outbound_requests__ScrapeOnly_proxies_only_the_scraping_whitelist_hosts__Default_is_Global_", "回送地址和私网 IPv4 直连")]
        [InlineData("zh-Hant", "NetworkOptions_ProxyMode_Global_proxies_all_outbound_requests__ScrapeOnly_proxies_only_the_scraping_whitelist_hosts__Default_is_Global_", "回送位址和私網 IPv4 直連")]
        [InlineData("en-US", "NetworkOptions_ProxyMode_Global_proxies_all_outbound_requests__ScrapeOnly_proxies_only_the_scraping_whitelist_hosts__Default_is_Global_", "loopback and private IPv4 addresses connect directly")]
        [InlineData("zh-CN", "MetadataEnhanceOptions_DoubanPosterFallback_Description", "首选元数据语言为中文")]
        [InlineData("zh-Hant", "MetadataEnhanceOptions_DoubanPosterFallback_Description", "偏好的元資料語言為中文")]
        [InlineData("en-US", "MetadataEnhanceOptions_DoubanPosterFallback_Description", "preferred metadata language is Chinese")]
        [InlineData("zh-CN", "MediaInfoMenu_PluginDisabled", "插件已停用")]
        [InlineData("zh-Hant", "MediaInfoMenu_PluginDisabled", "外掛已停用")]
        [InlineData("en-US", "MediaInfoMenu_PluginDisabled", "The plugin is disabled")]
        [InlineData("zh-CN", "MediaInfoMenu_NoSupportedItems", "所选项目无可处理视频")]
        [InlineData("zh-Hant", "MediaInfoMenu_NoSupportedItems", "所選項目無可處理影片")]
        [InlineData("en-US", "MediaInfoMenu_NoSupportedItems", "no supported videos")]
        [InlineData("zh-CN", "MediaInfoMenu_DryRun", "未删除任何媒体信息")]
        [InlineData("zh-Hant", "MediaInfoMenu_DryRun", "未刪除任何媒體資訊")]
        [InlineData("en-US", "MediaInfoMenu_DryRun", "no media info was deleted")]
        public void CorrectedCopy_UsesVerifiedCapabilityWording(string cultureName, string key, string expected)
        {
            var value = Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(cultureName));

            Assert.Contains(expected, value);
        }

        [Theory]
        [InlineData("zh-CN", FolderLimitKey)]
        [InlineData("zh-Hant", FolderLimitKey)]
        [InlineData("en-US", FolderLimitKey)]
        public void FolderLimitCopy_DoesNotRepeatDefault(string cultureName, string key)
        {
            var value = Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(cultureName));

            Assert.DoesNotContain("默认为 8。默认为 8", value);
            Assert.DoesNotContain("預設為 8。預設為 8", value);
            Assert.DoesNotContain("Default is 8. Default is 8", value);
        }
    }
}
