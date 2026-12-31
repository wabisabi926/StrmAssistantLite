using Emby.Web.GenericEdit;
using MediaBrowser.Model.Attributes;
using MediaBrowser.Model.LocalizationAttributes;
using StrmAssistant.Properties;
using System.ComponentModel;

namespace StrmAssistant.Options
{
    /// <summary>
    /// 片头片尾 · 检测分组（Lite 精简版）：只保留 STRM 放行开关。
    /// 原生检测范围由媒体库选项控制，不移植 Plus 的库范围/黑名单/指纹时长设置。
    /// </summary>
    public class IntroSkipFingerprintOptions : EditableOptionsBase
    {
        [DisplayNameL("IntroSkipOptions_Group_IntroCreditsDetection", typeof(Resources))]
        public override string EditorTitle => Resources.IntroSkipOptions_Group_IntroCreditsDetection;

        [DisplayNameL("IntroSkipOptions_UnlockIntroSkip_Intro_Credits_Enhanced", typeof(Resources))]
        [DescriptionL("IntroSkipOptions_UnlockIntroSkip_Lite_Description", typeof(Resources))]
        [Required]
        public bool UnlockIntroSkip { get; set; } = true;
    }
}
