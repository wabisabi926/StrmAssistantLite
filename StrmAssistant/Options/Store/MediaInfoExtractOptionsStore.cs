using Emby.Web.GenericEdit.PropertyDiff;
using MediaBrowser.Common;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Serialization;
using StrmAssistant.Mod;
using StrmAssistant.Options.UIBaseClasses.Store;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static StrmAssistant.Options.MediaInfoExtractOptions;
using static StrmAssistant.Options.Utility;

namespace StrmAssistant.Options.Store
{
    public class MediaInfoExtractOptionsStore : SimpleFileStore<MediaInfoExtractOptions>
    {
        private readonly ILogger _logger;
        private readonly HashSet<string> _pendingChangedProperties = new HashSet<string>();

        public MediaInfoExtractOptionsStore(IApplicationHost applicationHost, ILogger logger, string pluginFullName)
            : base(applicationHost, logger, pluginFullName)
        {
            _logger = logger;

            FileSaved += OnFileSaved;
            FileSaving += OnFileSaving;
        }

        public MediaInfoExtractOptions MediaInfoExtractOptions => GetOptions();

        private void OnFileSaving(object sender, FileSavingEventArgs e)
        {
            if (e.Options is MediaInfoExtractOptions options)
            {
                _pendingChangedProperties.Clear();
                if (!RuntimeActive) return;
                // 自定义 ffmpeg/ffprobe 路径保存期校验：不存在时立即告警，避免用户以为已生效
                foreach (var (label, path) in new[]
                         {
                             ("CustomProbePath", options.IsoTool.CustomProbePath),
                             ("CustomEncoderPath", options.IsoTool.CustomEncoderPath)
                         })
                {
                    if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
                    {
                        _logger.Warn($"MediaInfoExtractOptions - {label} does not exist and will be ignored: {path}");
                    }
                }

                // LibraryList 为空说明页面尚未 Initialize（例如启动期的迁移保存）：
                // 此时无法校验库是否仍存在，直接过滤会把用户已选范围全部清空，故跳过。
                if (options.ExtractionScope.LibraryList.Count > 0)
                {
                    options.ExtractionScope.LibraryScope = string.Join(",",
                        options.ExtractionScope.LibraryScope
                            ?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Where(v => options.ExtractionScope.LibraryList.Any(option => option.Value == v)) ??
                        Enumerable.Empty<string>());
                }

                var changes = PropertyChangeDetector.DetectObjectPropertyChanges(MediaInfoExtractOptions, options);
                _pendingChangedProperties.UnionWith(changes.Select(c => c.PropertyName));
            }
        }

        private void OnFileSaved(object sender, FileSavedEventArgs e)
        {
            if (e.Options is MediaInfoExtractOptions options)
            {
                var changedProperties = new HashSet<string>(_pendingChangedProperties);
                _pendingChangedProperties.Clear();

                if (changedProperties.Contains(nameof(MediaInfoPersistOptions.PersistMediaInfoMode)))
                {
                    if (options.IsModSupported)
                    {
                        if (options.MediaInfoPersist.PersistMediaInfoMode != PersistMediaInfoOption.None.ToString())
                        {
                            PatchManager.ChapterChangeTracker.Patch();
                        }
                        else
                        {
                            PatchManager.ChapterChangeTracker.Unpatch();
                        }
                    }
                }

                if (changedProperties.Contains(nameof(ExtractionScopeOptions.LibraryScope)))
                {
                    Plugin.LibraryApi.UpdateLibraryPathsInScope(options.ExtractionScope.LibraryScope);
                }

                if (changedProperties.Contains(nameof(IsoToolOptions.EnableIsoExtraction)))
                {
                    if (options.IsoTool.EnableIsoExtraction)
                    {
                        PatchManager.IsoExtraction.Patch();
                    }
                    else
                    {
                        PatchManager.IsoExtraction.Unpatch();
                        Common.IsoMounter.DismountAll();
                    }
                }

                if (changedProperties.Contains(nameof(IsoToolOptions.CustomProbePath)) ||
                    changedProperties.Contains(nameof(IsoToolOptions.CustomEncoderPath)))
                {
                    Common.FfmpegPathOverride.Apply(options.IsoTool.CustomProbePath,
                        options.IsoTool.CustomEncoderPath);
                }

                _logger.Info("PersistMediaInfoMode is set to {0}", options.MediaInfoPersist.PersistMediaInfoMode);
                _logger.Info("NormalizeTrackLanguage is set to {0}",
                    options.MediaInfoPersist.NormalizeTrackLanguage);
                _logger.Info("MediaInfoJsonRootFolder is set to {0}",
                    !string.IsNullOrEmpty(options.MediaInfoPersist.MediaInfoJsonRootFolder)
                        ? options.MediaInfoPersist.MediaInfoJsonRootFolder
                        : "EMPTY");
                _logger.Info("IncludeExtra is set to {0}", options.ExtractionScope.IncludeExtra);
                _logger.Info("HdrTagging is set to {0} (DV P7={1}, Vivid={2})",
                    options.HdrTagging.EnableHdrTagging,
                    options.HdrTagging.EnableDolbyVisionProfileTagging,
                    options.HdrTagging.EnableHdrVividTagging);

                var libraryScope = string.Join(", ",
                    options.ExtractionScope.LibraryScope?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(v => options.ExtractionScope.LibraryList.FirstOrDefault(option => option.Value == v)
                            ?.Name) ??
                    Enumerable.Empty<string>());
                _logger.Info("MediaInfoExtract - LibraryScope is set to {0}",
                    string.IsNullOrEmpty(libraryScope) ? "ALL" : libraryScope);
            }
        }
    }
}
