using HarmonyLib;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Configuration;
using StrmAssistant.Core;
using System;
using System.Reflection;
using static StrmAssistant.Mod.PatchManager;

namespace StrmAssistant.Mod
{
    /// <summary>
    /// 让 Emby 4.11 原生片头/片尾检测接收 STRM 条目。
    /// 原生 <c>MarkerDetector.IsMarkerDetectionSupported</c> 与 <c>IsCreditsDetectionEnabled</c>
    /// 都会排除 <c>IsShortcut</c>（.strm）的条目；这里只对这类条目强制放行，其余条目完全走原生逻辑。
    /// 检测算法、任务调度与写入标记全部由 Emby 原生任务负责，本模块不参与。
    /// </summary>
    public class UnlockIntroSkip : PatchBase<UnlockIntroSkip>
    {
        private static MethodInfo _isMarkerDetectionSupported;
        private static MethodInfo _isCreditsDetectionEnabled;
        private static PropertyInfo _enableCreditsDetection;

        internal static bool ShouldForceDetectionSupport(Video item)
        {
            return item != null && item.IsShortcut;
        }

        internal static bool ShouldForceCreditsDetectionSupport(Video item, bool creditsDetectionEnabled)
        {
            return creditsDetectionEnabled && ShouldForceDetectionSupport(item);
        }

        public UnlockIntroSkip()
        {
            var enabled = Plugin.Instance.IntroSkipStore.GetOptions().Fingerprint.UnlockIntroSkip;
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
            var markerDetector = embyProviders.GetType("Emby.Providers.Markers.MarkerDetector");
            _isMarkerDetectionSupported = Require(EmbyTargetResolver.ResolveByName(markerDetector,
                "IsMarkerDetectionSupported", new[] { typeof(Video) }, typeof(bool), true)).Method;
            _isCreditsDetectionEnabled = Require(EmbyTargetResolver.ResolveByName(markerDetector,
                "IsCreditsDetectionEnabled", new[] { typeof(Video), typeof(LibraryOptions) },
                typeof(bool), false)).Method;
            _enableCreditsDetection = typeof(LibraryOptions).GetProperty("EnableCreditsDetection")
                ?? throw new MissingMethodException("LibraryOptions.EnableCreditsDetection");
        }

        protected override void Prepare(bool apply)
        {
            PatchUnpatch(PatchTracker, apply, _isMarkerDetectionSupported,
                prefix: nameof(MarkerDetectionSupportedPrefix),
                postfix: nameof(MarkerDetectionSupportedPostfix));
            PatchUnpatch(PatchTracker, apply, _isCreditsDetectionEnabled,
                prefix: nameof(IsCreditsDetectionEnabledPrefix),
                postfix: nameof(IsCreditsDetectionEnabledPostfix));
        }

        [HarmonyPrefix]
        private static bool MarkerDetectionSupportedPrefix(Video item, ref bool __result, out bool __state)
        {
            __state = ShouldForceDetectionSupport(item);

            if (__state)
            {
                __result = true;
                return false;
            }

            return true;
        }

        [HarmonyPostfix]
        private static void MarkerDetectionSupportedPostfix(Video item, ref bool __result, bool __state)
        {
            if (__state) __result = true;
        }

        [HarmonyPrefix]
        private static bool IsCreditsDetectionEnabledPrefix(Video item, LibraryOptions libraryOptions,
            ref bool __result, out bool __state)
        {
            var creditsDetectionEnabled = libraryOptions != null &&
                                          _enableCreditsDetection?.GetValue(libraryOptions) is true;
            __state = ShouldForceCreditsDetectionSupport(item, creditsDetectionEnabled);

            if (__state)
            {
                __result = true;
                return false;
            }

            return true;
        }

        [HarmonyPostfix]
        private static void IsCreditsDetectionEnabledPostfix(Video item, LibraryOptions libraryOptions,
            ref bool __result, bool __state)
        {
            if (__state) __result = true;
        }
    }
}
