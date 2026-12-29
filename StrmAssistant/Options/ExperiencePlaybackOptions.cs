using Emby.Web.GenericEdit;
using MediaBrowser.Model.Attributes;
using MediaBrowser.Model.LocalizationAttributes;
using StrmAssistant.Properties;
using System.ComponentModel;

namespace StrmAssistant.Options
{
    /// <summary>
    /// 体验增强 · 播放与清理分组：字幕轨道语言规范化。
    /// </summary>
    public class ExperiencePlaybackOptions : EditableOptionsBase
    {
        [DisplayNameL("ExperienceEnhanceOptions_Group_Playback", typeof(Resources))]
        public override string EditorTitle => Resources.ExperienceEnhanceOptions_Group_Playback;

        [DisplayNameL("ExperienceEnhanceOptions_NormalizeTrackLanguage_Normalize_Track_Language", typeof(Resources))]
        [DescriptionL("ExperienceEnhanceOptions_NormalizeTrackLanguage_Fix_undetermined_language_tags_on_external_audio_and_subtitles__Simplified_and_Traditional_Chinese_are_shown_in_titles__Default_is_OFF_", typeof(Resources))]
        [Required]
        public bool NormalizeTrackLanguage { get; set; } = false;
    }
}
