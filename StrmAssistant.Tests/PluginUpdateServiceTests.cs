using System;
using System.Net;
using StrmAssistant.Common;
using Xunit;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// 插件更新检查的纯逻辑用例。
    /// 下载与安装链路已移除（只提示不自动安装），这里只覆盖版本比较、标签解析与错误文案。
    /// </summary>
    public class PluginUpdateServiceTests
    {
        [Theory]
        [InlineData("v4.0.0.1", 4, 0, 0, 1)]
        [InlineData("4.0.0.1", 4, 0, 0, 1)]
        [InlineData("  v5.1.0 ", 5, 1, 0, 0)]
        public void ParseVersion_AcceptsTagAndPlainVersion(string text, int major, int minor, int build,
            int revision)
        {
            Assert.Equal(new Version(major, minor, build, revision), PluginUpdateService.ParseVersion(text));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("latest")]
        [InlineData("v4.0")]
        [InlineData("v4.0.0.1-beta")]
        public void ParseVersion_RejectsInvalid(string text)
        {
            Assert.Null(PluginUpdateService.ParseVersion(text));
        }

        [Fact]
        public void IsNewer_ComparesVersions()
        {
            Assert.True(PluginUpdateService.IsNewer(new Version(4, 0, 0, 1), new Version(4, 0, 0, 2)));
            Assert.False(PluginUpdateService.IsNewer(new Version(4, 0, 0, 2), new Version(4, 0, 0, 1)));
            Assert.False(PluginUpdateService.IsNewer(new Version(4, 0, 0, 1), new Version(4, 0, 0, 1)));
        }

        [Fact]
        public void IsSameMajor_ComparesMajorOnly()
        {
            Assert.True(PluginUpdateService.IsSameMajor(new Version(4, 0, 0, 1), new Version(4, 2, 0, 0)));
            Assert.False(PluginUpdateService.IsSameMajor(new Version(4, 0, 0, 1), new Version(5, 0, 0, 0)));
        }

        [Theory]
        [InlineData("https://github.com/wabisabi926/StrmAssistantLite/releases/tag/v4.0.0.3", "v4.0.0.3")]
        [InlineData("https://github.com/wabisabi926/StrmAssistantLite/releases/tag/4.0.0.3/", "4.0.0.3")]
        // 旧仓库名仍会通过 GitHub 重定向出现，解析器要兼容
        [InlineData("https://github.com/wabisabi926/StrmAssistant/releases/tag/v4.0.0.3", "v4.0.0.3")]
        [InlineData("https://ghproxy.example/https://github.com/wabisabi926/StrmAssistantLite/releases/tag/v4.1.0?x=1",
            "v4.1.0")]
        public void TryParseTagFromReleaseUrl_ParsesVersionTag(string url, string expected)
        {
            Assert.True(PluginUpdateService.TryParseTagFromReleaseUrl(url, out var tag));
            Assert.Equal(expected, tag);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("https://github.com/wabisabi926/StrmAssistantLite/releases/latest")]
        [InlineData("https://github.com/wabisabi926/StrmAssistantLite/releases/tag/latest")]
        [InlineData("not-a-url")]
        public void TryParseTagFromReleaseUrl_RejectsNonVersionUrl(string url)
        {
            Assert.False(PluginUpdateService.TryParseTagFromReleaseUrl(url, out var tag));
            Assert.Null(tag);
        }

        [Fact]
        public void DescribeGitHubHttpError_MapsStatusCodes()
        {
            var checkForbidden = PluginUpdateService.DescribeGitHubHttpError(HttpStatusCode.Forbidden, false);
            var downloadForbidden = PluginUpdateService.DescribeGitHubHttpError(HttpStatusCode.Forbidden, true);

            Assert.Contains("403", checkForbidden);
            Assert.Contains("403", downloadForbidden);
            Assert.NotEqual(checkForbidden, downloadForbidden);
            Assert.Contains("401",
                PluginUpdateService.DescribeGitHubHttpError(HttpStatusCode.Unauthorized, false));
            Assert.Contains("404", PluginUpdateService.DescribeGitHubHttpError(HttpStatusCode.NotFound, false));
            Assert.Contains("500",
                PluginUpdateService.DescribeGitHubHttpError(HttpStatusCode.InternalServerError, true));
            Assert.False(string.IsNullOrWhiteSpace(
                PluginUpdateService.DescribeGitHubHttpError(null, false)));
        }
    }
}
