using System;
using System.IO;
using Xunit;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// 社区评分统一始终写回；源码契约防止后续把评分入口挂回破坏性操作保护。
    /// </summary>
    public class CommunityRatingApplyTests
    {
        private static string RepoFile(string relativePath)
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", ".."));
            return File.ReadAllText(Path.Combine(root, relativePath));
        }

        [Fact]
        public void UnifyTask_HasNoDryRunGuard()
        {
            var source = RepoFile("StrmAssistant/ScheduledTask/LiteUnifyCommunityRatingTask.cs");

            Assert.DoesNotContain("DryRunMode", source);
            Assert.DoesNotContain("dry-run", source, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SettingsButton_HasNoDryRunGuardForUnify()
        {
            var source = RepoFile("StrmAssistant/Options/View/MetadataEnhancePageView.cs");

            Assert.DoesNotContain("DryRunMode", source);
        }

        [Fact]
        public void CommunityRatingService_AlwaysApplies()
        {
            var source = RepoFile("StrmAssistant/Common/CommunityRatingService.cs");

            Assert.Contains("UnifyAllAsync(IProgress<double> progress", source);
            Assert.DoesNotContain("if (!apply)", source);
        }
    }
}
