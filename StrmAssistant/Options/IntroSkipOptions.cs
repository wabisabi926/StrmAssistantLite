using Emby.Web.GenericEdit;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.GenericEdit;
using MediaBrowser.Model.LocalizationAttributes;
using StrmAssistant.Properties;
using System.ComponentModel;

namespace StrmAssistant.Options
{
    /// <summary>
    /// 片头片尾设置根节点。
    /// 设置项按功能拆到 3 个分组类：检测（仅 STRM 放行）/ 播放探测 / 在线刮削。
    /// 本类只负责声明分组与委派 <c>Initialize()</c>。
    /// 注意：分组的属性名与分组类名不同（避免实例成员遮蔽类型名导致初始化表达式无法解析）。
    /// </summary>
    public class IntroSkipOptions : EditableOptionsBase
    {
        [DisplayNameL("PluginOptions_IntroSkipOptions_Intro_Credits_Detection", typeof(Resources))]
        public override string EditorTitle => Resources.PluginOptions_IntroSkipOptions_Intro_Credits_Detection;

        /// <summary>片头与片尾检测：允许 Emby 原生片头/片尾检测处理 STRM 条目。</summary>
        [DisplayNameL("IntroSkipOptions_Group_IntroCreditsDetection", typeof(Resources))]
        public IntroSkipFingerprintOptions Fingerprint { get; set; } = new IntroSkipFingerprintOptions();

        /// <summary>播放探测：根据播放行为（跳过片头/暂停片尾）写入标记。</summary>
        [DisplayNameL("IntroSkipOptions_Group_Playback", typeof(Resources))]
        public IntroSkipPlaybackOptions Playback { get; set; } = new IntroSkipPlaybackOptions();

        /// <summary>在线刮削：从 TODB / IntroDB / TheIntroDB 拉取标记（只补缺失）。</summary>
        [DisplayNameL("IntroSkipOptions_Group_Scrape", typeof(Resources))]
        public IntroSkipScrapeOptions Scrape { get; set; } = new IntroSkipScrapeOptions();

        /// <summary>Store 在保存时用于判断 patch 是否可用（与各组内的同名 helper 独立）。</summary>
        [Browsable(false)]
        public bool IsModSupported =>
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                System.Runtime.InteropServices.Architecture.X64 ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                System.Runtime.InteropServices.Architecture.Arm64;

        public override IEditObjectContainer CreateEditContainer()
        {
            LocalizationHelper.PrepareForView();
            var container = base.CreateEditContainer();
            if (container is EditObjectContainer editContainer)
            {
                EditorGroupHelper.Rebuild(editContainer,
                    new EditorGroupSpec(Resources.IntroSkipOptions_Group_IntroCreditsDetection,
                        "Fingerprint", "Fingerprint"),
                    new EditorGroupSpec(Resources.IntroSkipOptions_Group_Playback,
                        "Playback", "Playback"),
                    new EditorGroupSpec(Resources.IntroSkipOptions_Group_Scrape,
                        "Scrape", "Scrape"));

                LocalizationHelper.ApplyDescriptions(editContainer, this);
            }

            return container;
        }

        public void Initialize(ILibraryManager libraryManager)
        {
            Playback.Initialize(libraryManager);
            Scrape.Initialize(libraryManager);
        }
    }
}
