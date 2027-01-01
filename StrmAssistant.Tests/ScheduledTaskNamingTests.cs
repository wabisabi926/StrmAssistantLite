using MediaBrowser.Model.Tasks;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// Emby 计划任务的 Id 由任务类型生成：Lite 与 Plus 的同名任务类（如 PluginUpdateTask）会共用
    /// 同一个任务 Id，同机并存时互相顶替。因此 Lite 所有 IScheduledTask 实现必须以 Lite 专属前缀
    /// 命名（LiteXxxTask），Key 也要带 StrmAssistantLite 前缀，避免与 Plus 冲突。
    /// </summary>
    public class ScheduledTaskNamingTests
    {
        private static string RepoRoot =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        [Fact]
        public void AllScheduledTaskTypes_HaveLiteSpecificNames()
        {
            var taskTypes = typeof(Plugin).Assembly.GetTypes()
                .Where(t => typeof(IScheduledTask).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
                .ToList();

            Assert.True(taskTypes.Count >= 11, "expected at least 11 scheduled tasks, found " + taskTypes.Count);
            Assert.All(taskTypes, t => Assert.StartsWith("Lite", t.Name));
        }

        [Fact]
        public void AllScheduledTaskSources_UseLiteSpecificFileNameAndKey()
        {
            var dir = Path.Combine(RepoRoot, "StrmAssistant", "ScheduledTask");
            Assert.True(Directory.Exists(dir), "ScheduledTask directory not found: " + dir);

            var taskFiles = Directory.GetFiles(dir, "*Task.cs")
                .Where(f => File.ReadAllText(f).Contains(": IScheduledTask"))
                .ToList();

            Assert.True(taskFiles.Count >= 11, "expected at least 11 task sources, found " + taskFiles.Count);

            foreach (var file in taskFiles)
            {
                var name = Path.GetFileName(file);
                var source = File.ReadAllText(file);
                Assert.StartsWith("Lite", name);
                Assert.Contains("public string Key => \"StrmAssistantLite", source);
            }
        }
    }
}
