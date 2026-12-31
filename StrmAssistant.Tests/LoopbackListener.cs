using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// 回环地址 + 临时端口的监听辅助。
    /// Linux（尤其 ARM64 CI 容器）上对 0 端口 bind 偶发 SocketException "Operation canceled"，
    /// 同一用例在 x64 上可通过、单独重跑也能过；这里对瞬时失败做有限重试，避免误杀 CI。
    /// </summary>
    internal static class LoopbackListener
    {
        private const int MaxAttempts = 10;

        public static TcpListener Start()
        {
            for (var attempt = 1; ; attempt++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);

                try
                {
                    listener.Start();
                    return listener;
                }
                catch (SocketException) when (attempt < MaxAttempts)
                {
                    try
                    {
                        listener.Stop();
                    }
                    catch (SocketException)
                    {
                        // 忽略释放失败，重新创建监听器
                    }

                    Thread.Sleep(50 * attempt);
                }
            }
        }
    }
}
