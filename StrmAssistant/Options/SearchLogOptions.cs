using Emby.Web.GenericEdit;
using MediaBrowser.Model.Attributes;
using MediaBrowser.Model.LocalizationAttributes;
using StrmAssistant.Properties;

namespace StrmAssistant.Options
{
    /// <summary>
    /// 体验增强 · 搜索与日志分组：服务器日志顺序。
    /// 4.11 搜索页不再有旧版推荐区块与列表视图设置，ShowMediaInfo /
    /// BlockSearchRecommend 两项已移除，仅保留日志倒序。
    /// </summary>
    public class SearchLogOptions : EditableOptionsBase
    {
        [DisplayNameL("SearchLogOptions_EditorTitle_Search_and_Logs", typeof(Resources))]
        public override string EditorTitle => Resources.SearchLogOptions_EditorTitle_Search_and_Logs;

        [DisplayNameL("UIFunctionOptions_ReverseLogLines_Logs_Newest_First", typeof(Resources))]
        [DescriptionL("UIFunctionOptions_ReverseLogLines_List_server_log_files_from_newest_to_oldest__Default_is_OFF_", typeof(Resources))]
        [Required]
        public bool ReverseLogLines { get; set; } = false;
    }
}
