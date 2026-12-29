using System;

namespace StrmAssistant.Core
{
    /// <summary>
    /// Emby API 版本档位。Lite 只支持 4.11.0.28 及以上，
    /// 因此只保留「未知」与「4.11」两档，不再维护 4.8/4.9/4.10 的兼容分支。
    ///
    /// 数值编码规则（保证与 <see cref="Version"/> 同序）：
    ///     major * 1_000_000 + minor * 100_000 + build * 1_000 + revision
    /// 例：4.9.1.90 = 4_900_000 + 90 = 4_901_090；4.10.0.0 = 5_000_000。
    /// 这样 4.10.x 恒大于所有 4.9.x，避免“4.10 被当成比 4.9 旧”的排序反转。
    /// </summary>
    public enum EmbyApiVersion
    {
        /// <summary>未知版本（不受支持，插件会在加载时被拒绝）</summary>
        Unknown = 0,

        /// <summary>4.11.x（实现层重度混淆；契约层不变）</summary>
        V4_11 = 5100000
    }
}
