using HarmonyLib;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using StrmAssistant.Provider;
using System.Linq;
using System.Reflection;
using System.Threading;
using static StrmAssistant.Mod.PatchManager;

namespace StrmAssistant.Mod
{
    public class EnhanceMissingEpisodes : PatchBase<EnhanceMissingEpisodes>
    {
        private static MethodInfo _getEnabledMetadataProviders;

        public static AsyncLocal<string> CurrentSeriesContainingFolderPath = new AsyncLocal<string>();

        public EnhanceMissingEpisodes()
        {
            var enabled = Plugin.Instance.ExperienceEnhanceStore.GetOptions().ItemDisplay.EnhanceMissingEpisodes;
            PatchTracker.IsFeatureEnabled = enabled;

            Initialize();

            if (enabled)
            {
                Patch();
            }
        }

        protected override void OnInitialize()
        {
            var embyProviders = Assembly.Load("Emby.Providers");
            var providerManager = embyProviders.GetType("Emby.Providers.Manager.ProviderManager");
            _getEnabledMetadataProviders = providerManager.GetMethod("GetEnabledMetadataProviders",
                BindingFlags.Instance | BindingFlags.Public);
        }

        protected override void Prepare(bool apply)
        {
            PatchUnpatch(PatchTracker, apply, _getEnabledMetadataProviders,
                postfix: nameof(GetEnabledMetadataProvidersPostfix));
        }

        [HarmonyPostfix]
        private static void GetEnabledMetadataProvidersPostfix(BaseItem item, LibraryOptions libraryOptions,
            ref IMetadataProvider[] __result)
        {
            if (item is Series && item.ProviderIds.ContainsKey(MetadataProviders.Tmdb.ToString()))
            {
                var newResult = __result.Where(p => p.GetType().FullName != typeof(MovieDbSeriesProvider).FullName)
                    .ToList();
                var provider = Plugin.MetadataApi.GetMovieDbSeriesProvider();

                if (provider != null)
                {
                    // 4.11 里 TVDB 的 Order=0、TMDb 的 Order=1，ProviderManager.GetAllEpisodes
                    // 取列表里第一个 ISeriesMetadataProvider；插在原生 TMDb 位置会排在 TVDB 之后
                    // 导致缺集查询实际走 TVDB。必须插到最前，缺集数据才来自 TMDb。
                    newResult.Insert(0, provider);
                }
                else if (!newResult.Any(p => p is ISeriesMetadataProvider))
                {
                    newResult.Add(provider);
                }

                CurrentSeriesContainingFolderPath.Value = item.ContainingFolderPath;

                __result = newResult.ToArray();
            }
        }
    }
}
