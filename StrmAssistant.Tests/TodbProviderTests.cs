using StrmAssistant.Common;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace StrmAssistant.Tests
{
    public class TodbProviderTests
    {
        private static IntroDbApi.TodbItem Item(long? runtime, params (string type, long? start, long? end)[] markers)
        {
            return new IntroDbApi.TodbItem
            {
                version_runtime = runtime,
                marker = markers.Select(m => new IntroDbApi.TodbMarker
                {
                    marker_type = m.type,
                    time_start = m.start,
                    time_end = m.end
                }).ToList()
            };
        }

        [Fact]
        public void ParseUnifiedProviders_AcceptsTodb()
        {
            var list = IntroDbApi.ParseUnifiedProviders("Todb,IntroDb");

            Assert.Equal(new[] { "Todb", "IntroDb" }, list);
        }

        [Fact]
        public void ParseUnifiedProviders_CaseInsensitive()
        {
            var list = IntroDbApi.ParseUnifiedProviders("todb, tidb");

            Assert.Equal(new[] { "Todb", "Tidb" }, list);
        }

        [Fact]
        public void ParseUnifiedProviders_DefaultIncludesTodb()
        {
            Assert.Equal(new[] { "IntroDb", "Todb", "Tidb" }, IntroDbApi.ParseUnifiedProviders(null));
            Assert.Equal(new[] { "IntroDb", "Todb", "Tidb" }, IntroDbApi.ParseUnifiedProviders(" "));
        }

        [Theory]
        [InlineData("IntroDb,Tidb")]
        [InlineData("IntroDb,Tidb,Todb")]
        [InlineData("Todb,IntroDb,Tidb")]
        [InlineData("introdb, TIDB, todb")]
        public void ParseUnifiedProviders_LegacyDefaultsNormalizeToDefault(string raw)
        {
            var list = IntroDbApi.ParseUnifiedProviders(raw);

            Assert.Equal(new[] { "IntroDb", "Todb", "Tidb" }, list);
        }

        [Fact]
        public void ParseUnifiedProviders_KeepsCustomOrder()
        {
            Assert.Equal(new[] { "Todb", "Tidb", "IntroDb" },
                IntroDbApi.ParseUnifiedProviders("Todb,Tidb,IntroDb"));
            Assert.Equal(new[] { "IntroDb", "Todb", "Tidb" },
                IntroDbApi.ParseUnifiedProviders("IntroDb,Todb,Tidb"));
        }

        [Theory]
        [InlineData("IntroDb,Tidb")]
        [InlineData("IntroDb,Tidb,Todb")]
        [InlineData("Todb,IntroDb,Tidb")]
        public void TryNormalizeLegacyProviderOrder_NormalizesLegacyDefaults(string raw)
        {
            Assert.True(IntroDbApi.TryNormalizeLegacyProviderOrder(raw, out var normalized));
            Assert.Equal("IntroDb,Todb,Tidb", normalized);
        }

        [Theory]
        [InlineData("Todb,Tidb,IntroDb")]
        [InlineData("IntroDb,Todb,Tidb")]
        [InlineData("IntroDb")]
        [InlineData("")]
        [InlineData(null)]
        public void TryNormalizeLegacyProviderOrder_KeepsCustomAndEmpty(string raw)
        {
            Assert.False(IntroDbApi.TryNormalizeLegacyProviderOrder(raw, out var normalized));
            Assert.Null(normalized);
        }

        [Fact]
        public void OrderProviders_DefaultConfig_MoviePutsTidbFirst_TvKeepsOrder()
        {
            var providers = IntroDbApi.ParseUnifiedProviders(string.Empty);

            Assert.Equal(new[] { "Tidb", "IntroDb", "Todb" }, IntroDbApi.OrderProviders(providers, true));
            Assert.Equal(new[] { "IntroDb", "Todb", "Tidb" }, IntroDbApi.OrderProviders(providers, false));
        }

        [Fact]
        public void BuildTodbUrl_BuildsTvQuery()
        {
            Assert.Equal("https://playback.theotherdb.org/api/metadata?tmdb_id=289116&season=1&episode=2",
                IntroDbApi.BuildTodbUrl("289116", 1, 2));
        }

        [Fact]
        public void BuildTodbUrl_BuildsMovieQuery()
        {
            Assert.Equal("https://playback.theotherdb.org/api/metadata?tmdb_id=1260951",
                IntroDbApi.BuildTodbUrl("1260951", null, null));
        }

        [Fact]
        public void BuildTodbUrl_ReturnsNullWithoutTmdbId()
        {
            Assert.Null(IntroDbApi.BuildTodbUrl(" ", 1, 1));
        }

        [Fact]
        public void BuildTodbRequestBody_TvUsesTvPlatformAndSeasonEpisode()
        {
            var body = IntroDbApi.BuildTodbRequestBody("289116", 1, 2);

            Assert.Contains("\"platform_type\":\"tmdb_id_tv\"", body);
            Assert.Contains("\"platform_value\":\"289116\"", body);
            Assert.Contains("\"season_number\":1", body);
            Assert.Contains("\"episode_number\":2", body);
            Assert.Contains("\"includes\":[\"marker\"]", body);
        }

        [Fact]
        public void BuildTodbRequestBody_MovieUsesMoviePlatformWithoutSeason()
        {
            var body = IntroDbApi.BuildTodbRequestBody("1260951", null, null);

            Assert.Contains("\"platform_type\":\"tmdb_id_movie\"", body);
            Assert.DoesNotContain("season_number", body);
        }

        [Fact]
        public void PickTodbVersion_PicksNearestRuntime()
        {
            var items = new List<IntroDbApi.TodbItem>
            {
                Item(2960, ("intro", 0, 100)),
                Item(2700, ("intro", 0, 90), ("credits", 2500, 2700))
            };

            var picked = IntroDbApi.PickTodbVersion(items, 2710);

            Assert.NotNull(picked);
            Assert.Equal(2700, picked.version_runtime);
        }

        [Fact]
        public void PickTodbVersion_RejectsOutOfTolerance()
        {
            var items = new List<IntroDbApi.TodbItem>
            {
                Item(2960, ("intro", 0, 100), ("credits", 2808, 2960)),
                Item(5, ("intro", 0, 3))
            };

            // 两者都超出容差 max(90s, 5%)，宁缺勿错
            Assert.Null(IntroDbApi.PickTodbVersion(items, 2400));
        }

        [Fact]
        public void PickTodbVersion_NoRuntimePicksCompleteThenFirst()
        {
            var onlyIntro = Item(1000, ("intro", 0, 90));
            var complete = Item(1000, ("intro", 0, 90), ("credits", 900, 1000));

            var picked = IntroDbApi.PickTodbVersion(new[] { onlyIntro, complete }, null);

            Assert.Same(complete, picked);
            Assert.Same(onlyIntro, IntroDbApi.PickTodbVersion(new[] { onlyIntro }, null));
        }

        [Fact]
        public void PickTodbVersion_SkipsVersionsWithoutValidMarkers()
        {
            var noMarkers = Item(2700);
            var recapOnly = Item(2700, ("recap", 0, 30));
            var withIntro = Item(2960, ("intro", 0, 100));

            var picked = IntroDbApi.PickTodbVersion(new[] { noMarkers, recapOnly, withIntro }, 2980);

            Assert.Same(withIntro, picked);
        }

        [Fact]
        public void BuildTodbResult_MapsSecondsToMsAndFiltersTypes()
        {
            var version = Item(2960,
                ("intro", 0, 105),
                ("credits", 2808, 2960),
                ("recap", 0, 30),
                ("intro", -5, 10));

            var result = IntroDbApi.BuildTodbResult(version);

            Assert.Equal("Todb", result.Provider);
            Assert.True(result.IsComplete);
            Assert.Equal(0, result.Intro.Single().start_ms);
            Assert.Equal(105000, result.Intro.Single().end_ms);
            Assert.Equal(2808000, result.Credits.Single().start_ms);
            Assert.Equal(2960000, result.Credits.Single().end_ms);
        }

        [Fact]
        public void BuildTodbResult_DropsInvalidTimeStart()
        {
            var version = Item(2960, ("intro", -5, 10));

            Assert.Null(IntroDbApi.BuildTodbResult(version)?.Intro);
            Assert.False(IntroDbApi.BuildTodbResult(version).HasAny);
        }

        [Fact]
        public void ResolveResults_TodbCompleteWinsOverIntroDb()
        {
            var todb = IntroDbApi.BuildTodbResult(Item(2960, ("intro", 0, 105), ("credits", 2808, 2960)));
            var introDb = new IntroDbApi.SourceResult
            {
                Provider = "IntroDb",
                Intro = new List<IntroDbApi.IntroDbSegment> { new IntroDbApi.IntroDbSegment { start_ms = 1000, end_ms = 2000 } },
                Credits = new List<IntroDbApi.IntroDbSegment> { new IntroDbApi.IntroDbSegment { start_ms = 3000, end_ms = 4000 } }
            };

            var merged = IntroDbApi.ResolveResults(new[] { todb, introDb }, out var introSource, out var creditsSource);

            Assert.Equal("Todb", introSource);
            Assert.Equal("Todb", creditsSource);
            Assert.Equal(105000, merged.intro.Single().end_ms);
        }

        [Fact]
        public void ResolveResults_TodbPartialMergedWithTidb()
        {
            var todb = new IntroDbApi.SourceResult
            {
                Provider = "Todb",
                Credits = new List<IntroDbApi.IntroDbSegment> { new IntroDbApi.IntroDbSegment { start_ms = 2808000, end_ms = 2960000 } }
            };
            var tidb = new IntroDbApi.SourceResult
            {
                Provider = "Tidb",
                Intro = new List<IntroDbApi.IntroDbSegment> { new IntroDbApi.IntroDbSegment { start_ms = 1000, end_ms = 2000 } }
            };

            var merged = IntroDbApi.ResolveResults(new[] { todb, tidb }, out var introSource, out var creditsSource);

            Assert.Equal("Tidb", introSource);
            Assert.Equal("Todb", creditsSource);
            Assert.Equal(2808000, merged.credits.Single().start_ms);
        }

        [Fact]
        public void BuildTodbCurlConfig_WithProxyIncludesProxyAndCredentials()
        {
            var cfg = IntroDbApi.BuildTodbCurlConfig(
                "https://playback.theotherdb.org/api/metadata?tmdb_id=1",
                "{\"a\":1}", "KEY", "UA/1.0",
                "http://127.0.0.1:7890", "user:p@ss");

            Assert.Contains("url = \"https://playback.theotherdb.org/api/metadata?tmdb_id=1\"", cfg);
            Assert.Contains("\nproxy = \"http://127.0.0.1:7890\"", cfg);
            Assert.Contains("\nproxy-user = \"user:p@ss\"", cfg);
            Assert.DoesNotContain("\nnoproxy = ", cfg);
            Assert.Contains("Authorization: Bearer KEY", cfg);
            Assert.Contains("User-Agent: UA/1.0", cfg);
            Assert.Contains("data-binary = \"{\\\"a\\\":1}\"", cfg);
        }

        [Fact]
        public void BuildTodbCurlConfig_WithoutProxyBypassesEnvProxy()
        {
            var cfg = IntroDbApi.BuildTodbCurlConfig(
                "https://playback.theotherdb.org/api/metadata", "{}", null, null, null, null);

            Assert.Contains("\nnoproxy = \"*\"", cfg);
            Assert.DoesNotContain("\nproxy = ", cfg);
            Assert.DoesNotContain("\nproxy-user = ", cfg);
            Assert.DoesNotContain("Authorization", cfg);
            Assert.DoesNotContain("User-Agent", cfg);
        }
    }
}
