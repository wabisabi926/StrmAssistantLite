using StrmAssistant.Properties;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StrmAssistant.Common
{
    internal enum PluginUpdateState
    {
        NeverChecked,
        UpToDate,
        UpdateAvailable,
        Updated,
        MajorAvailable,
        Failed
    }

    internal sealed class PluginUpdateStatus
    {
        public DateTimeOffset? LastCheckUtc { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public PluginUpdateState State { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// 插件更新检查的纯逻辑：固定更新源、版本比较、状态落盘。
    /// 只做检查与状态读写，不下载、不替换文件（安装由用户手动完成）。
    /// </summary>
    internal static class PluginUpdateService
    {
        public const string RepoOwner = "wabisabi926";
        public const string RepoName = "StrmAssistantLite";
        public const string RepoWebUrl = "https://github.com/" + RepoOwner + "/" + RepoName;
        public const string LatestReleaseUrl =
            "https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/latest";
        public const string LatestReleasePageUrl = RepoWebUrl + "/releases/latest";

        private const string ReleaseTagPathMarker = "/releases/tag/";

        private const string StatusFileName = "StrmAssistantLite_plugin_update_status.json";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        internal static string StatusPath =>
            Plugin.Instance == null
                ? StatusFileName
                : Path.Combine(Plugin.Instance.ApplicationPaths.PluginConfigurationsPath, StatusFileName);

        internal static PluginUpdateStatus Load()
        {
            try
            {
                var path = StatusPath;
                if (!File.Exists(path)) return null;
                return Reconcile(JsonSerializer.Deserialize<PluginUpdateStatus>(File.ReadAllText(path), JsonOptions));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 状态文件只在检查/下载时写入，Emby 重启本身不会更新它。
        /// 读取时用当前运行版本对账：已经装上（或高于）最新版本时，把「已更新，重启后生效」
        /// 纠正为「已是最新」，避免重启后设置页仍显示旧版本。
        /// </summary>
        internal static PluginUpdateStatus Reconcile(PluginUpdateStatus status)
        {
            if (status == null) return null;

            var running = ParseVersion(Plugin.Instance?.CurrentVersion);
            if (running == null) return status;

            var latest = ParseVersion(status.LatestVersion);
            var runningText = running.ToString();
            var changed = false;

            if (!string.Equals(status.CurrentVersion, runningText, StringComparison.Ordinal))
            {
                status.CurrentVersion = runningText;
                changed = true;
            }

            if (latest != null && running >= latest &&
                (status.State == PluginUpdateState.Updated ||
                 status.State == PluginUpdateState.UpdateAvailable ||
                 status.State == PluginUpdateState.MajorAvailable))
            {
                status.State = PluginUpdateState.UpToDate;
                status.Message = null;
                changed = true;
            }

            if (changed) Save(status);
            return status;
        }

        internal static bool Save(PluginUpdateStatus status)
        {
            if (status == null) return false;

            try
            {
                var path = StatusPath;
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, JsonSerializer.Serialize(status, JsonOptions));
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static Version ParseVersion(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            var text = value.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            if (text.Split('.').Length < 3) return null;
            if (!Version.TryParse(text, out var version)) return null;

            return version.Revision >= 0
                ? version
                : new Version(version.Major, version.Minor, Math.Max(version.Build, 0), 0);
        }

        internal static bool IsNewer(Version current, Version latest) =>
            current != null && latest != null && latest > current;

        internal static bool IsSameMajor(Version current, Version latest) =>
            current != null && latest != null && current.Major == latest.Major;

        internal static bool TryParseTagFromReleaseUrl(string url, out string tag)
        {
            tag = null;

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

            var path = uri.AbsolutePath;
            var markerIndex = path.IndexOf(ReleaseTagPathMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex < 0) return false;

            var candidate = Uri.UnescapeDataString(
                path.Substring(markerIndex + ReleaseTagPathMarker.Length).Trim('/'));
            if (string.IsNullOrWhiteSpace(candidate) || ParseVersion(candidate) == null) return false;

            tag = candidate;
            return true;
        }

        internal static string DescribeGitHubHttpError(HttpStatusCode? status, bool downloading)
        {
            switch (status)
            {
                case HttpStatusCode.Unauthorized:
                    return Resources.PluginUpdate_Error_Unauthorized;
                case HttpStatusCode.Forbidden:
                case HttpStatusCode.TooManyRequests:
                    return downloading
                        ? Resources.PluginUpdate_Error_DownloadForbidden
                        : Resources.PluginUpdate_Error_ApiForbidden;
                case HttpStatusCode.NotFound:
                    return downloading
                        ? Resources.PluginUpdate_Error_DownloadNotFound
                        : Resources.PluginUpdate_Error_ApiNotFound;
                case null:
                    return Resources.PluginUpdate_Error_Network;
                default:
                    return string.Format(Resources.PluginUpdate_Error_HttpStatus, (int)status.Value);
            }
        }

    }
}
