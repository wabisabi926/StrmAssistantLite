using Emby.Web.GenericEdit.Common;
using Emby.Web.GenericEdit.PropertyDiff;
using MediaBrowser.Common;
using MediaBrowser.Model.Logging;
using StrmAssistant.Common;
using StrmAssistant.Mod;
using StrmAssistant.Options.UIBaseClasses.Store;
using System;
using System.Collections.Generic;
using System.Linq;
using static StrmAssistant.Options.Utility;

namespace StrmAssistant.Options.Store
{
    public class IntroSkipOptionsStore : SimpleFileStore<IntroSkipOptions>
    {
        private readonly ILogger _logger;
        private readonly HashSet<string> _pendingChangedProperties = new HashSet<string>();

        public IntroSkipOptionsStore(IApplicationHost applicationHost, ILogger logger, string pluginFullName)
            : base(applicationHost, logger, pluginFullName)
        {
            _logger = logger;

            FileSaved += OnFileSaved;
            FileSaving += OnFileSaving;
        }

        public IntroSkipOptions IntroSkipOptions => GetOptions();

        // 过滤 scope 中不在可选列表内的值；可选列表为空(未初始化)时保留用户原值并告警，避免静默清空
        private string FilterScope(string rawScope, List<EditorSelectOption> allowedList, string scopeName)
        {
            var inputIds = rawScope?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(id => id.Trim())
                .Where(id => id.Length > 0)
                .ToArray() ?? Array.Empty<string>();

            if (allowedList.Count == 0 && inputIds.Length > 0)
            {
                _logger.Warn("{0}: 可选项列表为空（可能未调用 Initialize），已保留用户原值: {1}", scopeName, rawScope);
                return rawScope;
            }

            var validValues = new HashSet<string>(allowedList.Select(o => o.Value));
            var kept = inputIds.Where(validValues.Contains).ToArray();
            var dropped = inputIds.Except(kept).ToArray();
            if (dropped.Length > 0)
                _logger.Warn("{0}: 过滤掉 {1} 个不在可选范围内的值: {2}", scopeName, dropped.Length, string.Join(", ", dropped));

            return string.Join(",", kept);
        }

        private void OnFileSaving(object sender, FileSavingEventArgs e)
        {
            if (e.Options is IntroSkipOptions options)
            {
                _pendingChangedProperties.Clear();
                if (!RuntimeActive) return;

                options.Playback.LibraryScope = FilterScope(options.Playback.LibraryScope, options.Playback.LibraryList,
                    nameof(IntroSkipPlaybackOptions.LibraryScope));

                options.Playback.UserScope = FilterScope(options.Playback.UserScope, options.Playback.UserList,
                    nameof(IntroSkipPlaybackOptions.UserScope));

                options.Scrape.LibraryScope = FilterScope(options.Scrape.LibraryScope, options.Scrape.LibraryList,
                    nameof(IntroSkipScrapeOptions.LibraryScope));

                // 旧默认源顺序保存时写回新默认（IntroDb,Todb,Tidb），避免设置页显示旧值而运行按新默认
                if (IntroDbApi.TryNormalizeLegacyProviderOrder(options.Scrape.UnifiedIntroDbProviders,
                        out var normalizedProviders))
                {
                    options.Scrape.UnifiedIntroDbProviders = normalizedProviders;
                }

                var changes = PropertyChangeDetector.DetectObjectPropertyChanges(IntroSkipOptions, options);
                _pendingChangedProperties.UnionWith(changes.Select(c => c.PropertyName));
            }
        }

        private void OnFileSaved(object sender, FileSavedEventArgs e)
        {
            if (e.Options is IntroSkipOptions options)
            {
                var changedProperties = new HashSet<string>(_pendingChangedProperties);
                _pendingChangedProperties.Clear();

                if (changedProperties.Contains(nameof(IntroSkipPlaybackOptions.EnableIntroSkip)))
                {
                    if (options.Playback.EnableIntroSkip)
                    {
                        Plugin.PlaySessionMonitor.Initialize();
                    }
                    else
                    {
                        Plugin.PlaySessionMonitor.Dispose();
                    }
                }

                if (changedProperties.Contains(nameof(IntroSkipPlaybackOptions.IntroSkipPreferences)))
                {
                    UpdateIntroSkipPreferences(options.Playback.IntroSkipPreferences);
                }

                if (changedProperties.Contains(nameof(IntroSkipPlaybackOptions.LibraryScope)) ||
                    changedProperties.Contains(nameof(IntroSkipPlaybackOptions.EnableIntroSkip)))
                {
                    if (options.Playback.EnableIntroSkip)
                        Plugin.PlaySessionMonitor.UpdateLibraryPathsInScope(options.Playback.LibraryScope);
                }

                if (changedProperties.Contains(nameof(IntroSkipPlaybackOptions.UserScope)) ||
                    changedProperties.Contains(nameof(IntroSkipPlaybackOptions.EnableIntroSkip)))
                {
                    if (options.Playback.EnableIntroSkip)
                        Plugin.PlaySessionMonitor.UpdateUsersInScope(options.Playback.UserScope);
                }

                if (changedProperties.Contains(nameof(IntroSkipPlaybackOptions.ClientScope)) ||
                    changedProperties.Contains(nameof(IntroSkipPlaybackOptions.EnableIntroSkip)))
                {
                    if (options.Playback.EnableIntroSkip)
                        Plugin.PlaySessionMonitor.UpdateClientInScope(options.Playback.ClientScope);
                }

                if (changedProperties.Contains(nameof(IntroSkipFingerprintOptions.UnlockIntroSkip)))
                {
                    if (options.IsModSupported)
                    {
                        if (options.Fingerprint.UnlockIntroSkip)
                        {
                            PatchManager.UnlockIntroSkip.Patch();
                        }
                        else
                        {
                            PatchManager.UnlockIntroSkip.Unpatch();
                        }
                    }
                }

                if (changedProperties.Contains(nameof(IntroSkipScrapeOptions.LibraryScope)) ||
                    changedProperties.Contains(nameof(IntroSkipScrapeOptions.EnableIntroDbScrape)))
                {
                    Plugin.IntroDbApi?.UpdateLibraryPathsInScope();
                }

                _logger.Info("UnlockIntroSkip is set to {0}", options.Fingerprint.UnlockIntroSkip);
                _logger.Info("EnableIntroSkip is set to {0}", options.Playback.EnableIntroSkip);
                _logger.Info("EnableIntroDbScrape is set to {0}", options.Scrape.EnableIntroDbScrape);
                _logger.Info("EnableAutomaticIntroScraping is set to {0}",
                    options.Scrape.EnableAutomaticIntroScraping);
                _logger.Info("UnifiedIntroDbProviders is set to {0}", options.Scrape.UnifiedIntroDbProviders);
                _logger.Info("TodbApiKey is set to {0}",
                    !string.IsNullOrEmpty(options.Scrape.TodbApiKey) ? "CONFIGURED" : "EMPTY");
                _logger.Info("IntroDbApiKey is set to {0}",
                    !string.IsNullOrEmpty(options.Scrape.IntroDbApiKey) ? "CONFIGURED" : "EMPTY");
                _logger.Info("TidbApiKey is set to {0}",
                    !string.IsNullOrEmpty(options.Scrape.TidbApiKey) ? "CONFIGURED" : "EMPTY");

                Plugin.IntroDbApi?.UpdateLibraryPathsInScope();
            }
        }
    }
}
