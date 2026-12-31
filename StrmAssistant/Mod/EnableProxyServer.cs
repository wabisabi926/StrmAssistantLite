using Emby.Web.GenericEdit.Elements;
using HarmonyLib;
using StrmAssistant.Common;
using System;
using System.Net.Http;
using System.Reflection;
using static StrmAssistant.Common.CommonUtility;
using static StrmAssistant.Mod.PatchManager;

namespace StrmAssistant.Mod
{
    public class EnableProxyServer : PatchBase<EnableProxyServer>
    {
        private static MethodInfo _createHttpClientHandler;

        public EnableProxyServer()
        {
            Initialize();

            if (Plugin.Instance.NetworkProxyStore.GetOptions().Network.EnableProxyServer)
            {
                Patch();
            }
        }

        protected override void OnInitialize()
        {
            var embyServerImplementationsAssembly = Assembly.Load("Emby.Server.Implementations");
            var applicationHost =
                embyServerImplementationsAssembly.GetType("Emby.Server.Implementations.ApplicationHost");
            _createHttpClientHandler = applicationHost.GetMethod("CreateHttpClientHandler",
                BindingFlags.NonPublic | BindingFlags.Instance);

            EnsureProxyStatus();
        }

        /// <summary>
        /// 补齐代理可达性状态。
        ///
        /// 设置页保存时会探测一次并把结果写进配置；但从备份恢复、手工改配置或旧配置迁移过来的
        /// <c>ProxyServerStatus</c> 可能仍是默认值 <see cref="ItemStatus.None"/>，
        /// 而 <see cref="CreateHttpClientHandlerPostfix"/> 只认 <see cref="ItemStatus.Succeeded"/>，
        /// 于是「开着代理却全部直连」而且日志里毫无痕迹。这里在缺失状态时补一次探测。
        /// </summary>
        private static void EnsureProxyStatus()
        {
            try
            {
                var network = Plugin.Instance.NetworkProxyStore.GetOptions().Network;
                if (!network.EnableProxyServer || string.IsNullOrWhiteSpace(network.ProxyServerUrl)) return;
                if (network.ProxyServerStatus.Status != ItemStatus.None) return;

                if (!TryParseProxyUrl(network.ProxyServerUrl, out var scheme, out var host, out var port,
                        out var username, out var password))
                {
                    network.ProxyServerStatus.Status = ItemStatus.Unavailable;
                    Plugin.Instance.Logger.Warn(
                        $"EnableProxyServer - invalid proxy url: {network.ProxyServerUrl}");
                    return;
                }

                var (reachable, ping) = CheckProxyReachability(scheme, host, port, username, password);
                network.ProxyServerStatus.Status = reachable ? ItemStatus.Succeeded : ItemStatus.Unavailable;
                network.ProxyServerStatus.StatusText = reachable && ping.HasValue
                    ? $"{ping.Value:F0} ms"
                    : "N/A";

                Plugin.Instance.Logger.Info(
                    $"EnableProxyServer - startup reachability check: {network.ProxyServerStatus.Status}" +
                    (reachable ? $" ({network.ProxyServerStatus.StatusText})" : string.Empty));
            }
            catch (Exception e)
            {
                Plugin.Instance.Logger.Warn("EnableProxyServer - reachability check failed: " + e.Message);
            }
        }

        protected override void Prepare(bool apply)
        {
            PatchUnpatch(PatchTracker, apply, _createHttpClientHandler,
                postfix: nameof(CreateHttpClientHandlerPostfix));
        }

        [HarmonyPostfix]
        private static void CreateHttpClientHandlerPostfix(ref HttpMessageHandler __result)
        {
            var options = Plugin.Instance.NetworkProxyStore.GetOptions().Network;
            var ignoreCertificateValidation = options.IgnoreCertificateValidation;
            var settings = ScrapeProxy.FromOptions(options);
            if (settings == null) return;

            var proxy = new SelectiveWebProxy(settings);

            if (__result is HttpClientHandler httpClientHandler)
            {
                httpClientHandler.Proxy = proxy;
                httpClientHandler.UseProxy = true;
                if (ignoreCertificateValidation)
                {
                    httpClientHandler.ServerCertificateCustomValidationCallback =
                        (httpRequestMessage, cert, chain, sslErrors) => true;
                }
            }
            else if (__result is SocketsHttpHandler socketsHttpHandler)
            {
                socketsHttpHandler.Proxy = proxy;
                socketsHttpHandler.UseProxy = true;
                if (ignoreCertificateValidation)
                {
                    socketsHttpHandler.SslOptions.RemoteCertificateValidationCallback =
                        (sender, cert, chain, sslErrors) => true;
                }
            }
        }
    }
}
