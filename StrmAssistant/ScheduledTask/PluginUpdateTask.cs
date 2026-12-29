using MediaBrowser.Common.Net;
using MediaBrowser.Model.Activity;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Net;
using MediaBrowser.Model.Tasks;
using StrmAssistant.Common;
using StrmAssistant.Properties;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StrmAssistant.ScheduledTask
{
    /// <summary>
    /// 插件更新检查：默认每周跑一次，只检查 GitHub Release 并通知管理员，不下载、不替换文件。
    ///
    /// 之所以只做「检查 + 通知」：自动下载需要一个可信的资产校验链（Digest、程序集身份、版本号），
    /// 任何一环失效都可能把插件换成不可用版本；把安装交给用户手动完成更安全。
    /// 更新源固定为本仓库，不接受任何自定义地址或凭据。
    /// </summary>
    public class PluginUpdateTask : IScheduledTask
    {
        private readonly IActivityManager _activityManager;

        public PluginUpdateTask(IActivityManager activityManager)
        {
            _activityManager = activityManager;
        }

        public string Key => "PluginUpdateTask";

        public string Name =>
            Resources.ResourceManager.GetString("PluginUpdateTask_Name_Check_Plugin_Updates",
                Plugin.Instance.DefaultUICulture);

        public string Description => Resources.ResourceManager.GetString(
            "PluginUpdateTask_Description_Checks_GitHub_Releases_and_optionally_updates",
            Plugin.Instance.DefaultUICulture);

        public string Category => Resources.ResourceManager.GetString("ScheduledTask_Category_PluginUpdate",
            Plugin.Instance.DefaultUICulture);

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo
            {
                Type = TaskTriggerInfo.TriggerWeekly,
                DayOfWeek = (DayOfWeek)new Random().Next(7),
                TimeOfDayTicks = TimeSpan.FromMinutes(new Random().Next(24 * 4) * 15).Ticks
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            progress.Report(0);

            if (!Plugin.IsPluginEnabled)
            {
                progress.Report(100);
                return;
            }

            var currentVersion = PluginUpdateService.ParseVersion(Plugin.Instance.CurrentVersion);
            var status = new PluginUpdateStatus
            {
                LastCheckUtc = DateTimeOffset.UtcNow,
                CurrentVersion = currentVersion?.ToString()
            };

            try
            {
                var release = await GetLatestReleaseAsync(cancellationToken).ConfigureAwait(false);
                progress.Report(50);

                var latestVersion = PluginUpdateService.ParseVersion(release?.TagName);
                if (latestVersion == null)
                {
                    throw new InvalidOperationException(Resources.PluginUpdate_Error_NoVersion);
                }

                status.LatestVersion = latestVersion.ToString();

                if (!PluginUpdateService.IsNewer(currentVersion, latestVersion))
                {
                    status.State = PluginUpdateState.UpToDate;
                    SaveStatus(status);
                    Plugin.Instance.Logger.Info($"PluginUpdate - 已是最新版本 {currentVersion}");
                    progress.Report(100);
                    return;
                }

                if (!PluginUpdateService.IsSameMajor(currentVersion, latestVersion))
                {
                    status.State = PluginUpdateState.MajorAvailable;
                    status.Message = string.Format(Resources.PluginUpdate_Notify_MajorAvailable, latestVersion);
                    SaveStatus(status);
                    Notify(status.Message);
                    LogActivity(Resources.PluginUpdate_Activity_Failed, status.Message, LogSeverity.Warn);
                    progress.Report(100);
                    return;
                }

                status.State = PluginUpdateState.UpdateAvailable;
                status.Message = string.Format(Resources.PluginUpdate_Notify_UpdateAvailable, latestVersion);
                SaveStatus(status);
                Notify(status.Message);
                LogActivity(Resources.PluginUpdate_Activity_UpdateAvailable, status.Message, LogSeverity.Info);
                Plugin.Instance.Logger.Info($"PluginUpdate - 发现新版本 {latestVersion}，请手动安装");
                progress.Report(100);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                status.State = PluginUpdateState.Failed;
                var message = e is InvalidOperationException
                    ? e.Message
                    : Resources.PluginUpdate_Error_Unknown;
                status.Message = message;
                SaveStatus(status);
                Notify(message);
                LogActivity(Resources.PluginUpdate_Activity_Failed, message, LogSeverity.Error);
                Plugin.Instance.Logger.Error("PluginUpdate - 检查失败: " + e.Message);
                progress.Report(100);
            }
        }

        private static async Task<PluginReleaseInfo> GetLatestReleaseAsync(CancellationToken cancellationToken)
        {
            var request = new HttpRequestOptions
            {
                Url = PluginUpdateService.LatestReleaseUrl,
                CancellationToken = cancellationToken,
                AcceptHeader = "application/vnd.github+json",
                BufferContent = true,
                UserAgent = Plugin.Instance.UserAgent,
                EnableDefaultUserAgent = false
            };

            try
            {
                using var response = await Plugin.HttpClient.SendAsync(request, "GET").ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.Forbidden ||
                    response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    return await GetLatestReleaseFromPageAsync(cancellationToken).ConfigureAwait(false);
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new InvalidOperationException(
                        PluginUpdateService.DescribeGitHubHttpError(response.StatusCode, false));
                }

                using var document = await JsonDocument.ParseAsync(response.Content, default, cancellationToken)
                    .ConfigureAwait(false);
                return ParseRelease(document.RootElement);
            }
            catch (HttpException e) when (e.StatusCode == HttpStatusCode.Forbidden ||
                                          e.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return await GetLatestReleaseFromPageAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpException e)
            {
                throw new InvalidOperationException(
                    PluginUpdateService.DescribeGitHubHttpError(e.StatusCode, false), e);
            }
        }

        /// <summary>
        /// API 限额用尽（403）时的回退：releases/latest 是普通页面重定向，不占用 API 额度。
        /// </summary>
        private static async Task<PluginReleaseInfo> GetLatestReleaseFromPageAsync(
            CancellationToken cancellationToken)
        {
            Plugin.Instance.Logger.Warn(
                "PluginUpdate - GitHub API rate limited, falling back to releases page");

            var request = new HttpRequestOptions
            {
                Url = PluginUpdateService.LatestReleasePageUrl,
                CancellationToken = cancellationToken,
                BufferContent = true,
                UserAgent = Plugin.Instance.UserAgent,
                EnableDefaultUserAgent = false
            };

            try
            {
                using var response = await Plugin.HttpClient.SendAsync(request, "GET").ConfigureAwait(false);

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new InvalidOperationException(
                        string.Format(Resources.PluginUpdate_Error_FallbackFailed,
                            PluginUpdateService.DescribeGitHubHttpError(response.StatusCode, false)));
                }

                if (!PluginUpdateService.TryParseTagFromReleaseUrl(response.ResponseUrl, out var tag))
                {
                    throw new InvalidOperationException(Resources.PluginUpdate_Error_FallbackParse);
                }

                return new PluginReleaseInfo { TagName = tag };
            }
            catch (HttpException e)
            {
                throw new InvalidOperationException(
                    string.Format(Resources.PluginUpdate_Error_FallbackFailed,
                        PluginUpdateService.DescribeGitHubHttpError(e.StatusCode, false)), e);
            }
        }

        private static PluginReleaseInfo ParseRelease(JsonElement root)
        {
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True ||
                root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            {
                throw new InvalidOperationException(Resources.PluginUpdate_Error_Prerelease);
            }

            return new PluginReleaseInfo
            {
                TagName = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null
            };
        }

        private static void SaveStatus(PluginUpdateStatus status)
        {
            if (!PluginUpdateService.Save(status))
            {
                Plugin.Instance.Logger.Warn("PluginUpdate - 更新状态写入失败");
            }
        }

        private static void Notify(string message) =>
            Plugin.NotificationApi?.SendMessageToAdmins(
                $"[{Resources.PluginOptions_EditorTitle_Strm_Assistant}] {message}", 12000);

        private void LogActivity(string name, string overview, LogSeverity severity)
        {
            try
            {
                _activityManager?.Create(new ActivityLogEntry
                {
                    Name = $"[{Resources.PluginOptions_EditorTitle_Strm_Assistant}] {name}",
                    Type = "PluginUpdate",
                    Overview = overview,
                    Severity = severity
                });
            }
            catch (Exception e)
            {
                Plugin.Instance.Logger.Warn("PluginUpdate - 活动日志写入失败: " + e.Message);
            }
        }

        private sealed class PluginReleaseInfo
        {
            public string TagName { get; set; }
        }
    }
}
