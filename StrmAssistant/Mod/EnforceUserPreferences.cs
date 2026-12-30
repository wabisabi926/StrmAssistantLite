using HarmonyLib;
using StrmAssistant.Common;
using StrmAssistant.Core;
using StrmAssistant.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using static StrmAssistant.Mod.PatchManager;

namespace StrmAssistant.Mod
{
    /// <summary>
    /// 强制用户显示偏好（<c>SeriesDisplay</c> 分支）：
    /// 把「首位管理员」的季集显示样式（Emby DisplayPreferences 自定义项 <c>seriesDisplay</c>）
    /// 强制应用到其他用户。
    ///
    /// Emby 4.11 的 <c>/usersettings/{id}/Partial</c> 走
    /// <c>GetUserSettings(long, CancellationToken)</c> + <c>UpdateUserSettings(long, UserSettings)</c>，
    /// 不再经过旧版 <c>UpdatePartialUserSettings</c>；因此：
    ///   1. <c>UpdateUserSettings</c>（及旧版 <c>UpdatePartialUserSettings</c>）前缀：
    ///      当首位管理员保存偏好时，捕获其 <c>seriesDisplay</c> 值。
    ///   2. <c>GetUserSettings</c>（1 参与 2 参重载）后缀：
    ///      对非管理员用户，把捕获到的值注入返回的设置字典（**只改内存返回值，不落库**，避免误写用户偏好）。
    ///      <c>UserSettings</c> 继承自 <c>Dictionary&lt;string,string&gt;</c>，按字典就地写入即可。
    ///
    /// 仅当 <c>EnforceUserPreferencesScope</c> 含 <c>SeriesDisplay</c> 时才打补丁；默认 OFF 零变化。
    /// 注：LibraryOrder 分支由既有的 EnforceLibraryOrder 模块负责。
    /// </summary>
    public class EnforceUserPreferences : PatchBase<EnforceUserPreferences>
    {
        private const string SeriesDisplayKey = "seriesDisplay";

        private static MethodInfo _getUserSettingsSimple;
        private static MethodInfo _getUserSettingsWithCancellation;
        private static MethodInfo _updateUserSettings;
        private static MethodInfo _updatePartialUserSettings;

        private static string _enforcedSeriesDisplay;

        public EnforceUserPreferences()
        {
            var enabled = IsSeriesDisplayEnabled();
            PatchTracker.IsFeatureEnabled = enabled;

            Initialize();

            if (enabled) Patch();
        }

        private static string Scope =>
            Plugin.Instance.ExperienceEnhanceStore.GetOptions().LibraryOrder.EnforceUserPreferencesScope;

        /// <summary>
        /// 与 <c>ExperienceEnhanceOptionsStore</c> 的启用条件一致：
        /// 总开关 <c>EnforceLibraryOrder</c> 打开且作用范围含 <c>SeriesDisplay</c> 才打补丁。
        /// </summary>
        private static bool IsSeriesDisplayEnabled()
        {
            var libraryOrder = Plugin.Instance.ExperienceEnhanceStore.GetOptions().LibraryOrder;

            return libraryOrder.EnforceLibraryOrder &&
                   Scope?.IndexOf(nameof(LibraryOrderOptions.EnforceUserDisplayOption.SeriesDisplay),
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        protected override void OnInitialize()
        {
            try
            {
                var assembly = Assembly.Load("Emby.Server.Implementations");
                // 4.11 的 UserManager 实现类名被混淆，按 IUserManager 实现类解析，不能写死类型名。
                var userManager = EmbyTargetResolver.FindImplementationType(assembly,
                    typeof(MediaBrowser.Controller.Library.IUserManager));
                if (userManager == null)
                {
                    Plugin.Instance.Logger.Warn("EnforceUserPreferences - IUserManager implementation not found");
                    return;
                }

                _getUserSettingsSimple = userManager?.GetMethod("GetUserSettings",
                    BindingFlags.Instance | BindingFlags.Public, null,
                    new[] { typeof(long) }, null);

                _getUserSettingsWithCancellation = userManager?.GetMethod("GetUserSettings",
                    BindingFlags.Instance | BindingFlags.Public, null,
                    new[] { typeof(long), typeof(System.Threading.CancellationToken) }, null);

                // 4.11: UpdateUserSettings(long, MediaBrowser.Model.Users.UserSettings)
                var userSettingsType = _getUserSettingsWithCancellation?.ReturnType;
                if (userSettingsType != null)
                {
                    _updateUserSettings = userManager?.GetMethod("UpdateUserSettings",
                        BindingFlags.Instance | BindingFlags.Public, null,
                        new[] { typeof(long), userSettingsType }, null);
                }

                // 旧版路径（4.9/4.10）仍保留
                _updatePartialUserSettings = userManager?.GetMethod("UpdatePartialUserSettings",
                    BindingFlags.Instance | BindingFlags.Public, null,
                    new[] { typeof(long), typeof(Dictionary<string, string>) }, null);

                Plugin.Instance.Logger.Info(
                    $"EnforceUserPreferences: GetUserSettings(1)={_getUserSettingsSimple != null}, " +
                    $"GetUserSettings(2)={_getUserSettingsWithCancellation != null}, " +
                    $"UpdateUserSettings={_updateUserSettings != null}, " +
                    $"UpdatePartialUserSettings={_updatePartialUserSettings != null}");
            }
            catch (Exception ex)
            {
                Plugin.Instance.Logger.Warn("EnforceUserPreferences init failed: " + ex.Message);
            }
        }

        protected override void Prepare(bool apply)
        {
            if (_getUserSettingsSimple != null)
                PatchUnpatch(PatchTracker, apply, _getUserSettingsSimple, postfix: nameof(GetUserSettingsPostfix));

            if (_getUserSettingsWithCancellation != null)
                PatchUnpatch(PatchTracker, apply, _getUserSettingsWithCancellation,
                    postfix: nameof(GetUserSettingsPostfix));

            if (_updateUserSettings != null)
                PatchUnpatch(PatchTracker, apply, _updateUserSettings, prefix: nameof(UpdateUserSettingsPrefix));

            if (_updatePartialUserSettings != null)
                PatchUnpatch(PatchTracker, apply, _updatePartialUserSettings,
                    prefix: nameof(UpdatePartialUserSettingsPrefix));
        }

        private static void CaptureIfAdmin(long userId, object values)
        {
            if (values is not IDictionary<string, string> dict) return;
            if (LibraryApi.FirstAdminInternalId == 0 || userId != LibraryApi.FirstAdminInternalId) return;
            if (!dict.TryGetValue(SeriesDisplayKey, out var value) || string.IsNullOrEmpty(value)) return;
            if (string.Equals(value, _enforcedSeriesDisplay, StringComparison.Ordinal)) return;

            _enforcedSeriesDisplay = value;
            Plugin.Instance.Logger.Info($"EnforceUserPreferences - captured admin seriesDisplay: {value}");
        }

        /// <summary>拦截首位管理员的偏好保存（4.11 路径），记录其季集显示样式。</summary>
        [HarmonyPrefix]
        private static void UpdateUserSettingsPrefix(long userId, object settings)
        {
            try
            {
                CaptureIfAdmin(userId, settings);
            }
            catch
            {
                // 忽略
            }
        }

        /// <summary>拦截首位管理员的偏好保存（旧版路径），记录其季集显示样式。</summary>
        [HarmonyPrefix]
        private static void UpdatePartialUserSettingsPrefix(long userId, Dictionary<string, string> values)
        {
            try
            {
                CaptureIfAdmin(userId, values);
            }
            catch
            {
                // 忽略
            }
        }

        /// <summary>对非管理员用户注入被强制的季集显示样式（仅内存返回值）。</summary>
        [HarmonyPostfix]
        private static void GetUserSettingsPostfix(long userId, object __result)
        {
            try
            {
                if (__result is not IDictionary<string, string> settings || string.IsNullOrEmpty(_enforcedSeriesDisplay)) return;
                if (LibraryApi.FirstAdminInternalId != 0 && userId == LibraryApi.FirstAdminInternalId) return;

                if (!string.Equals(settings.TryGetValue(SeriesDisplayKey, out var current) ? current : null,
                        _enforcedSeriesDisplay, StringComparison.Ordinal))
                {
                    settings[SeriesDisplayKey] = _enforcedSeriesDisplay;

                    if (Plugin.Instance.DebugMode)
                    {
                        Plugin.Instance.Logger.Debug(
                            $"EnforceUserPreferences - enforced seriesDisplay={_enforcedSeriesDisplay} for user {userId}");
                    }
                }
            }
            catch
            {
                // 忽略
            }
        }
    }
}
