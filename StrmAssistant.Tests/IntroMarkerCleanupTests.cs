using StrmAssistant.ScheduledTask;
using Xunit;

namespace StrmAssistant.Tests
{
    public class IntroMarkerCleanupTests
    {
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        public void ShouldScrapeMovie_OnlySkipsWhenExternalIntroAndCreditsExist(
            bool hasNonDbIntro, bool hasCredits, bool expected)
        {
            Assert.Equal(expected, LiteScrapeIntroDbTask.ShouldScrapeMovie(hasNonDbIntro, hasCredits));
        }
    }
}
