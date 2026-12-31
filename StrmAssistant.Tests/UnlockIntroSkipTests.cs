using MediaBrowser.Controller.Entities;
using StrmAssistant.Mod;
using Xunit;

namespace StrmAssistant.Tests
{
    public class UnlockIntroSkipTests
    {
        [Fact]
        public void ShouldForceDetectionSupport_OnlyForShortcuts()
        {
            Assert.False(UnlockIntroSkip.ShouldForceDetectionSupport(null));
            Assert.False(UnlockIntroSkip.ShouldForceDetectionSupport(new Video()));
            Assert.True(UnlockIntroSkip.ShouldForceDetectionSupport(new Video { Path = "D:\\TV\\episode.strm" }));
        }

        [Fact]
        public void ShouldForceCreditsDetectionSupport_RespectsLibraryOption()
        {
            var shortcut = new Video { Path = "D:\\TV\\episode.strm" };

            Assert.False(UnlockIntroSkip.ShouldForceCreditsDetectionSupport(shortcut, false));
            Assert.True(UnlockIntroSkip.ShouldForceCreditsDetectionSupport(shortcut, true));
            Assert.False(UnlockIntroSkip.ShouldForceCreditsDetectionSupport(new Video(), true));
        }
    }
}
