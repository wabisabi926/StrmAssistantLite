using StrmAssistant.Properties;
using System.Globalization;
using Xunit;

namespace StrmAssistant.Tests
{
    public class ScheduledTaskCopyTests
    {
        public static TheoryData<string, string, string, string> CopyCases => new TheoryData<string, string, string, string>
        {
            { "ScheduledTask_Category_MediaInfo", "Media Info", "媒体信息", "媒體資訊" },
            { "ScheduledTask_Category_Metadata", "Metadata", "元数据", "元資料" },
            { "ScheduledTask_Category_MultiVersion", "Multiple Versions", "多版本", "多版本" },
            { "ScheduledTask_Category_PluginUpdate", "Plugin Update", "插件更新", "外掛更新" },
            { "PersistMediaInfoTask_Name_Persist_MediaInfo", "Export Media Info", "导出媒体信息", "匯出媒體資訊" },
            { "RefreshEpisodeTask_Name_Refresh_Episode", "Refresh Episode Metadata", "刷新单集元数据", "重新整理單集元資料" },
            { "RefreshPersonTask_Name_Refresh_Chinese_Actor", "Refresh People", "刷新人物信息", "重新整理人物資訊" },
            { "MetadataEnhanceOptions_Group_AltMovieDb", "TMDb API", "TMDb 接口", "TMDb 介面" },
            { "MetadataEnhanceOptions_Group_CommunityRating", "Community Rating", "社区评分", "社群評分" },
            { "DisclaimerDialog_EditorTitle_Disclaimer", "Disclaimer", "免责声明", "免責聲明" },
            { "MetadataEnhanceOptions_Group_DoubanAssist", "Douban", "豆瓣", "豆瓣" },
            { "ItemDisplayOptions_EditorTitle_Item_Display", "UI Display", "界面显示", "介面顯示" },
            { "LibraryOrderOptions_EditorTitle_Library_and_Order", "Libraries & Sorting", "媒体库与排序", "媒體庫與排序" },
            { "ExperienceEnhanceOptions_Group_Playback", "Playback, Cleanup & Safety", "播放、清理与安全", "播放、清理與安全" },
            { "NetworkProxyOptions_EditorTitle_Network_Direct_Link", "Network & API", "网络与接口", "網路與介面" },
            { "MetadataEnhanceOptions_Group_ScrapeEpisodeGroup", "Episode Scraping & Grouping", "剧集刮削与分组", "劇集刮削與分組" },
            { "MetadataEnhanceOptions_Group_EpisodeRefresh", "Episode Metadata Refresh", "单集元数据刷新", "單集元資料重新整理" },
        };

        [Theory]
        [MemberData(nameof(CopyCases))]
        public void Copy_UsesApprovedTerms(string key, string english, string simplified, string traditional)
        {
            Assert.Equal(english, Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal(simplified, Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("zh-CN")));
            Assert.Equal(traditional, Resources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("zh-Hant")));
        }
    }
}
