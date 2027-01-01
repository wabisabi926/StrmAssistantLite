using System;
using System.IO;
using Xunit;

namespace StrmAssistant.Tests
{
    public class CancellationContractTests
    {
        [Fact]
        public void QueueManager_DoesNotSchedulePermitHoldingDelegatesWithCancellationToken()
        {
            var source = ReadSource("StrmAssistant/Common/QueueManager.cs");

            Assert.DoesNotContain("}, cancellationToken);", source);
            Assert.Contains("}, CancellationToken.None);", source);
        }

        [Fact]
        public void BatchTasks_DrainStartedWorkersBeforeCompleting()
        {
            var files = new[]
            {
                "StrmAssistant/ScheduledTask/LiteExtractMediaInfoTask.cs",
                "StrmAssistant/ScheduledTask/LitePersistMediaInfoTask.cs",
                "StrmAssistant/ScheduledTask/LiteRefreshEpisodeTask.cs",
                "StrmAssistant/ScheduledTask/LiteNormalizeTrackLanguageTask.cs",
                "StrmAssistant/ScheduledTask/LiteRefreshPersonTask.cs"
            };

            foreach (var file in files)
            {
                var source = ReadSource(file);
                Assert.Contains("finally", source);
                Assert.Contains("await Task.WhenAll(", source);
            }
        }

        [Fact]
        public void ForceReExtract_IsClearedOnlyAfterSuccess()
        {
            var extract = ReadSource("StrmAssistant/ScheduledTask/LiteExtractMediaInfoTask.cs");
            var catchup = ReadSource("StrmAssistant/Common/LibraryApi.cs");

            Assert.Contains("result == true && LibraryApi.IsForceReExtract", extract);
            Assert.Contains("result == true && LibraryApi.IsForceReExtract", catchup);
        }

        private static string ReadSource(string relativePath)
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", ".."));
            return File.ReadAllText(Path.Combine(root, relativePath));
        }
    }
}
