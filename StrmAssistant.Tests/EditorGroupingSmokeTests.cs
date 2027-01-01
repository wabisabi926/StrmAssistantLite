using Emby.Web.GenericEdit;
using Emby.Web.GenericEdit.Editors;
using StrmAssistant.Options;
using StrmAssistant.Properties;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace StrmAssistant.Tests
{
    public class EditorGroupingSmokeTests
    {
        private readonly ITestOutputHelper _output;

        public EditorGroupingSmokeTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void BasicSettings_Regrouping_IsApplied()
        {
            var container = (EditObjectContainer)new PluginOptions().CreateEditContainer();
            Dump(container.EditorRoot, 0);

            var items = container.EditorRoot.EditorItems.ToList();

            // 4.11 会把根级连续表单字段包进无标题 fieldset：总开关与追更字段收进有标题的 BasicSwitch 分组
            var basic = items.OfType<EditorGroup>().FirstOrDefault(g => NameOrId(g, "BasicSwitch"));
            Assert.NotNull(basic);
            Assert.Equal(
                new[] { "EnablePlugin", "CatchupMode", "CatchupMinWaitSeconds", "CatchupTaskScope" },
                basic.EditorItems.Select(i => i.Name).ToArray());
            Assert.DoesNotContain(items, i => NameOrId(i, "EnablePlugin"));

            var brandIndex = items.FindIndex(i => NameOrId(i, "BrandOptions"));
            var overviewIndex = items.FindIndex(i => NameOrId(i, "OverviewStatus"));
            var basicIndex = items.FindIndex(i => NameOrId(i, "BasicSwitch"));
            Assert.True(brandIndex >= 0 && overviewIndex > brandIndex);
            Assert.True(basicIndex > overviewIndex);

            var chineseIndex = items.FindIndex(i => NameOrId(i, "ChineseSearch"));
            var concurrencyIndex = items.FindIndex(i => NameOrId(i, "TaskConcurrency"));
            var memoryIndex = items.FindIndex(i => NameOrId(i, "Memory"));
            var diagnosticsIndex = items.FindIndex(i => NameOrId(i, "DiagnosticsMaintenance"));
            Assert.DoesNotContain(items.OfType<EditorGroup>(), g => NameOrId(g, "ScheduledTasks"));
            Assert.True(concurrencyIndex > basicIndex);
            Assert.True(chineseIndex > concurrencyIndex);
            Assert.True(memoryIndex > chineseIndex);
            Assert.True(diagnosticsIndex > memoryIndex);

            var concurrency = items.OfType<EditorGroup>()
                .FirstOrDefault(g => NameOrId(g, "TaskConcurrency"));
            Assert.NotNull(concurrency);
            Assert.Contains(concurrency.EditorItems, i => NameOrId(i, "MaxConcurrentCount"));
            Assert.DoesNotContain(concurrency.EditorItems, i => NameOrId(i, "CatchupMode"));

            var memory = items.OfType<EditorGroup>()
                .First(g => NameOrId(g, "Memory"));
            Assert.Equal(
                new[] { "Memory.EnableMemoryCleanup", "Memory.MemoryCleanupIntervalMinutes",
                        "Memory.EnableMemoryAutoRestart", "Memory.MemoryAutoRestartThresholdMB" },
                memory.EditorItems.Select(item => item.Id).ToArray());
            Assert.DoesNotContain(items.OfType<EditorGroup>(), g => NameOrId(g, "AdvancedMemory"));

            var diagnostics = items.OfType<EditorGroup>()
                .FirstOrDefault(g => NameOrId(g, "DiagnosticsMaintenance"));
            Assert.NotNull(diagnostics);
            Assert.Contains(diagnostics.EditorItems.OfType<EditorButtonGroup>()
                .SelectMany(group => group.EditorItems),
                button => NameOrId(button, "RestartServerButton"));
            // 配置导入导出与插件更新分组已移除，维护组只剩运行时操作
            Assert.DoesNotContain(diagnostics.EditorItems, i => NameOrId(i, "ConfigTransferFolder"));
            Assert.DoesNotContain(diagnostics.EditorItems, i => NameOrId(i, "CheckUpdateButton"));
        }

        [Fact]
        public void MultipleVersions_Regrouping_IsApplied()
        {
            var container = (EditObjectContainer)new ExperienceEnhanceOptions().CreateEditContainer();
            Dump(container.EditorRoot, 0);

            var multipleVersions = container.EditorRoot.EditorItems.OfType<EditorGroup>()
                .FirstOrDefault(g => NameOrId(g, "MultipleVersions"));
            Assert.NotNull(multipleVersions);
            Assert.Contains(multipleVersions.EditorItems, i => NameOrId(i, "MergeMultiVersion"));
            Assert.Contains(multipleVersions.EditorItems, i => NameOrId(i, "EnableMultiVersionEnhance"));
            Assert.DoesNotContain(multipleVersions.EditorItems.OfType<EditorGroup>(),
                g => NameOrId(g, "Merge") || NameOrId(g, "Display"));
        }

        [Fact]
        public void MediaInfo_Groups_AreSplitAndOrdered()
        {
            var container = (EditObjectContainer)new MediaInfoExtractOptions().CreateEditContainer();
            Dump(container.EditorRoot, 0);

            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            // 顺序：提取范围 → 提取时机 → 持久化 → ISO/HDR（截图与独占提取已随功能移除）
            Assert.Equal(
                new[] { "ExtractionScope", "AutoOnDemand", "MediaInfoPersist", "IsoHdr" },
                groups.Select(g => g.Name).ToArray());

            Assert.DoesNotContain(groups, g => NameOrId(g, "ImageCapture"));
            Assert.DoesNotContain(groups, g => NameOrId(g, "ExtractionPerformance"));
            Assert.DoesNotContain(groups, g => NameOrId(g, "MediaInfoStoragePerformance"));

            var persist = groups.First(g => NameOrId(g, "MediaInfoPersist"));
            Assert.Contains(persist.EditorItems, i => i.Id == "MediaInfoPersist.PersistMediaInfoMode");
            Assert.DoesNotContain(persist.EditorItems, i => i.Id == "MediaInfoPersist.ClearEmbeddedMetadata");
        }

        [Fact]
        public void Metadata_Groups_AreOrdered()
        {
            var container = (EditObjectContainer)new MetadataEnhanceOptions().CreateEditContainer();
            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            Assert.Equal(
                new[] { "ChineseMetadata", "CommunityRating", "DoubanAssist", "PosterPerson",
                        "ScrapeEpisodeGroup", "EpisodeRefresh" },
                groups.Select(g => g.Name).ToArray());

            var community = groups.First(g => NameOrId(g, "CommunityRating"));
            Assert.Contains(community.EditorItems, i => NameOrId(i, "EnableMdbListCriticRating"));
            Assert.Contains(community.EditorItems, i => NameOrId(i, "EnableMdbListProviderRatings"));
            Assert.Contains(community.EditorItems, i => NameOrId(i, "MdbListProviderRatingSources"));
            var communityItems = community.EditorItems.ToList();
            Assert.True(communityItems.FindIndex(i => NameOrId(i, "EnableMdbListCriticRating")) <
                        communityItems.FindIndex(i => NameOrId(i, "EnableMdbListProviderRatings")));
            Assert.True(communityItems.FindIndex(i => NameOrId(i, "EnableMdbListProviderRatings")) <
                        communityItems.FindIndex(i => NameOrId(i, "MdbListProviderRatingSources")));
            Assert.True(communityItems.FindIndex(i => NameOrId(i, "MdbListProviderRatingSources")) <
                        communityItems.FindIndex(i => NameOrId(i, "CommunityRatingMinVotes")));

            // 豆瓣合回单组：评分 → 刷新参数 → 元数据 → 连接
            var douban = groups.First(g => NameOrId(g, "DoubanAssist"));
            var doubanItems = douban.EditorItems.ToList();
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanFetchRating"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanRatingToKodi"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanRefreshIntervalDays"));
            Assert.Contains(doubanItems, i => NameOrId(i, "RatingUpdateLookbackDays"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanFillOverview"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanCastChinese"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanPosterFallback"));
            Assert.Contains(doubanItems, i => NameOrId(i, "DoubanCookie"));
            Assert.Contains(doubanItems, i => NameOrId(i, "ClearSeasonMapButton"));
            Assert.DoesNotContain(doubanItems, i => NameOrId(i, "EnableMdbListCriticRating"));

            Assert.True(doubanItems.FindIndex(i => NameOrId(i, "DoubanFetchRating")) <
                        doubanItems.FindIndex(i => NameOrId(i, "DoubanRatingToKodi")));
            Assert.True(doubanItems.FindIndex(i => NameOrId(i, "DoubanRatingToKodi")) <
                        doubanItems.FindIndex(i => NameOrId(i, "DoubanRefreshIntervalDays")));
            Assert.True(doubanItems.FindIndex(i => NameOrId(i, "DoubanRefreshIntervalDays")) <
                        doubanItems.FindIndex(i => NameOrId(i, "RatingUpdateLookbackDays")));
            Assert.True(doubanItems.FindIndex(i => NameOrId(i, "RatingUpdateLookbackDays")) <
                        doubanItems.FindIndex(i => NameOrId(i, "DoubanFillOverview")));
            Assert.True(doubanItems.FindIndex(i => NameOrId(i, "DoubanFillOverview")) <
                        doubanItems.FindIndex(i => NameOrId(i, "DoubanCookie")));

            // 合并只换容器，不复制、不丢失字段
            Assert.Equal(doubanItems.Count, doubanItems.Select(i => i.Id).Distinct().Count());

            var refresh = groups.First(g => NameOrId(g, "EpisodeRefresh"));
            Assert.Contains(refresh.EditorItems, i => NameOrId(i, "EpisodeRefreshScope"));

            var chinese = groups.First(g => NameOrId(g, "ChineseMetadata"));
            Assert.Contains(chinese.EditorItems, i => NameOrId(i, "PinyinSortName"));

            var poster = groups.First(g => NameOrId(g, "PosterPerson"));
            var posterItems = poster.EditorItems.ToList();
            Assert.DoesNotContain(posterItems, i => NameOrId(i, "PinyinSortName"));
            Assert.True(posterItems.FindIndex(i => NameOrId(i, "EnhanceMovieDbPerson")) <
                        posterItems.FindIndex(i => NameOrId(i, "ClearTagline")));
            Assert.True(posterItems.FindIndex(i => NameOrId(i, "ClearTagline")) <
                        posterItems.FindIndex(i => NameOrId(i, "RefreshPersonMode")));
        }

        [Fact]
        public void Intro_Groups_AreRegistered()
        {
            // 片头片尾回归：独立 Options 根类型与 3 个分组（检测 / 播放探测 / 在线刮削）。
            var options = new StrmAssistant.Options.IntroSkipOptions();
            var container = (EditObjectContainer)options.CreateEditContainer();
            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            Assert.Equal(new[] { "Fingerprint", "Playback", "Scrape" },
                groups.Select(g => g.Name).ToArray());
            Assert.True(options.Fingerprint.UnlockIntroSkip);
            Assert.Contains(groups.First(g => g.Name == "Scrape").EditorItems,
                i => NameOrId(i, "TodbApiKey"));
            Assert.Contains("IntroDb,Todb,Tidb", options.Scrape.UnifiedIntroDbProviders);
        }

        [Fact]
        public void Network_Groups_AreMerged()
        {
            var container = (EditObjectContainer)new NetworkProxyOptions().CreateEditContainer();
            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            Assert.Equal(new[] { "NetworkDirectLink", "TmdbReplacement" },
                groups.Select(g => g.Name).ToArray());

            var network = groups.First(g => NameOrId(g, "NetworkDirectLink")).EditorItems.ToList();
            Assert.True(network.FindIndex(i => NameOrId(i, "ProxyServerStatus")) <
                        network.FindIndex(i => NameOrId(i, "ScrapeProxyWhitelist")));
        }

        [Fact]
        public void Experience_Groups_AreMerged()
        {
            var container = (EditObjectContainer)new ExperienceEnhanceOptions().CreateEditContainer();
            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            Assert.Equal(
                new[] { "MultipleVersions", "ItemDisplay", "LibraryOrder", "SearchLog" },
                groups.Select(g => g.Name).ToArray());

            Assert.DoesNotContain(groups, g => NameOrId(g, "AdvancedPlayback"));
            Assert.DoesNotContain(groups, g => NameOrId(g, "Safety"));
            Assert.DoesNotContain(groups, g => NameOrId(g, "Playback"));

            var versions = groups.First(g => NameOrId(g, "MultipleVersions")).EditorItems.ToList();
            Assert.True(versions.FindIndex(i => NameOrId(i, "MultiVersionSortOption")) <
                        versions.FindIndex(i => NameOrId(i, "SplitMoviesButton")));
            Assert.True(versions.FindIndex(i => NameOrId(i, "SplitMoviesButton")) <
                        versions.FindIndex(i => NameOrId(i, "SplitMoviesProgress")));

            var searchLog = groups.First(g => NameOrId(g, "SearchLog"));
            Assert.Contains(searchLog.EditorItems, i => NameOrId(i, "ReverseLogLines"));
            Assert.DoesNotContain(searchLog.EditorItems, i => NameOrId(i, "ShowMediaInfo"));
            Assert.DoesNotContain(searchLog.EditorItems, i => NameOrId(i, "BlockSearchRecommend"));
            Assert.DoesNotContain(groups, g => NameOrId(g, "NotificationsLogs"));
        }

        [Fact]
        public void DiagnosticsMaintenance_ContainsHealthAndConfigActions()
        {
            var container = (EditObjectContainer)new PluginOptions().CreateEditContainer();
            var diagnostics = container.EditorRoot.EditorItems.OfType<EditorGroup>()
                .FirstOrDefault(g => NameOrId(g, "DiagnosticsMaintenance"));

            Assert.NotNull(diagnostics);
            Assert.DoesNotContain(diagnostics.EditorItems.OfType<EditorStatusItem>(),
                item => NameOrId(item, "OverviewStatus"));

            var buttons = diagnostics.EditorItems.OfType<EditorButtonItem>()
                .Concat(diagnostics.EditorItems.OfType<EditorButtonGroup>()
                    .SelectMany(group => group.EditorItems))
                .ToList();
            // 配置导入导出与插件更新入口已移除；维护组保留重启按钮并置于末尾
            Assert.DoesNotContain(buttons, item => NameOrId(item, "ExportConfigButton"));
            Assert.DoesNotContain(buttons, item => NameOrId(item, "CheckUpdateButton"));
            Assert.Equal("RuntimeStatus.RestartServerButton", buttons.Last().Id);
        }

        [Fact]
        public void Basic_ActionButtons_AreOrdered()
        {
            var container = (EditObjectContainer)new PluginOptions().CreateEditContainer();
            var groups = container.EditorRoot.EditorItems.OfType<EditorGroup>().ToList();

            var maintenance = groups.First(g => NameOrId(g, "DiagnosticsMaintenance"));
            var maintenanceButtons = maintenance.EditorItems.OfType<EditorButtonGroup>().First()
                .EditorItems.ToList();
            // 配置导入导出按钮组移除后，重启按钮归入同一组并保持在末尾
            Assert.Equal(
                new[]
                {
                    "CleanMemoryNowButton", "ScheduleIndexRebuildButton", "OptimizeSearchIndexButton",
                    "RestartServerButton"
                },
                maintenanceButtons.Select(b => b.Name).ToArray());
            Assert.Equal("RestartServerButton", maintenance.EditorItems.OfType<EditorButtonGroup>()
                .SelectMany(group => group.EditorItems)
                .Last().Name);
        }

        [Fact]
        public void PageDescriptions_AreUniformlyEmpty()
        {
            var pages = new EditableOptionsBase[]
            {
                new PluginOptions(),
                new ExperienceEnhanceOptions(),
                new MediaInfoExtractOptions(),
                new MetadataEnhanceOptions(),
                new NetworkProxyOptions()
            };

            Assert.All(pages, page => Assert.True(string.IsNullOrEmpty(page.EditorDescription)));
        }

        private static bool NameOrId(EditorBase editor, string name)
        {
            if (editor == null) return false;
            if (editor.Name == name) return true;
            var id = editor.Id;
            return id == name || id?.EndsWith("." + name) == true;
        }

        private void Dump(EditorBase editor, int depth)
        {
            _output.WriteLine(new string(' ', depth * 2) +
                              $"{editor.GetType().Name} name={editor.Name} display={editor.DisplayName} id={editor.Id}");
            if (editor is EditorGroup group && group.EditorItems != null)
            {
                foreach (var child in group.EditorItems) Dump(child, depth + 1);
            }
        }
    }
}
