using System;
using System.IO;
using System.Linq;
using Xunit;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// 社区评分与豆瓣解耦：豆瓣链路只写徽章、ProviderIds 与元数据，不得再写 CommunityRating
    /// 或来源标记。这里用源码契约防止后续把「豆瓣接管社区评分」重新接回来。
    /// </summary>
    public class CommunityRatingIsolationTests
    {
        private static string DoubanProviderSource()
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", ".."));
            var dir = Path.Combine(root, "StrmAssistant", "Provider", "Douban");

            return string.Join("\n", Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(f => f)
                .Select(File.ReadAllText));
        }

        [Fact]
        public void DoubanProvider_NeverAssignsCommunityRating()
        {
            var source = DoubanProviderSource();

            Assert.DoesNotContain("item.CommunityRating =", source);
            Assert.DoesNotContain("CommunityRating = null", source);
            Assert.DoesNotContain("CommunityRating = (float)", source);
        }

        [Fact]
        public void DoubanProvider_NeverWritesDoubanSourceMarker()
        {
            var source = DoubanProviderSource();

            Assert.DoesNotContain("SourceProviderId] = \"douban\"", source);
            Assert.DoesNotContain("SourceProviderId] = \"Douban\"", source);
        }

        [Fact]
        public void DoubanProvider_StillWritesDoubanRatingProviderId()
        {
            var source = DoubanProviderSource();

            // 徽章与 Kodi 输出仍依赖 DoubanRating 键，删除这条写入会被本断言拦住。
            Assert.Contains("RatingProviderId] = value", source);
        }
    }
}
