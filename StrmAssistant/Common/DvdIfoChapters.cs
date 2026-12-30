using MediaBrowser.Common;
using MediaBrowser.Model.IO;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace StrmAssistant.Common
{
    /// <summary>
    /// VIDEO_TS 章节补写：解析 <c>VIDEO_TS\VTS_xx_0.IFO</c> 的 PGC 节目链，得到章节起点与总时长。
    ///
    /// VOB 是 MPEG-PS 容器，没有章节原子，ffprobe 也读不到章节；章节只存在于 IFO 的
    /// Program Chain（节目链）里：每个 Program 对应一个章节，起点等于它之前所有 Cell 的播放时长之和。
    ///
    /// 解析复用 Emby 自带的 DvdLib（随 DvdMounter 插件分发），通过反射调用：
    /// - 不把第三方程序集变成编译期依赖；
    /// - DvdMounter 缺失或 IFO 结构异常时静默返回 false，探测结果保持原样。
    /// </summary>
    internal static class DvdIfoChapters
    {
        private const string DvdLibAssembly = "DvdMounter";
        private const string DvdLibType = "DvdLib.Ifo.Dvd";

        /// <summary>按 VTS 号解析章节：<paramref name="vtsNumber"/> 取不到时退回章节数最多的 title。</summary>
        public static bool TryResolve(string root, int vtsNumber, out List<double> chapters,
            out double durationSeconds)
        {
            chapters = null;
            durationSeconds = 0;

            try
            {
                if (string.IsNullOrEmpty(root)) return false;

                var assembly = FindDvdLib();
                var dvdType = assembly?.GetType(DvdLibType, false);
                var ctor = dvdType?.GetConstructor(new[] { typeof(string), typeof(IFileSystem) });
                var fileSystem = Plugin.Instance?.ApplicationHost?.Resolve<IFileSystem>();
                if (ctor == null || fileSystem == null) return false;

                var dvd = ctor.Invoke(new object[] { root, fileSystem });
                if (dvd == null) return false;

                var titlesField = dvdType.GetField("Titles", BindingFlags.Public | BindingFlags.Instance);
                if (!(titlesField?.GetValue(dvd) is IEnumerable titles)) return false;

                var titleList = titles.Cast<object>().ToList();
                var title = titleList.FirstOrDefault(t => ReadByte(t, "VideoTitleSetNumber") == vtsNumber) ??
                            titleList.OrderByDescending(t => ReadUShort(t, "ChapterCount")).FirstOrDefault();
                if (title == null) return false;

                var pgc = GetProperty(title, "EntryProgramChain");
                if (pgc == null) return false;

                if (!(GetField(pgc, "Cells") is IList cells) || cells.Count == 0) return false;

                // 每个 Cell 的累计起点：Program 的首 Cell 位置即章节起点
                var cumulative = new double[cells.Count];
                var cellIndex = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
                var total = 0.0;

                for (var i = 0; i < cells.Count; i++)
                {
                    cumulative[i] = total;
                    cellIndex[cells[i]] = i;
                    total += CellSeconds(cells[i]);
                }

                if (total <= 0) return false;

                var starts = new List<double> { 0 };

                if (GetField(pgc, "Programs") is IList programs)
                {
                    foreach (var program in programs)
                    {
                        if (!(GetField(program, "Cells") is IList programCells) || programCells.Count == 0) continue;
                        if (!cellIndex.TryGetValue(programCells[0], out var index)) continue;

                        var start = cumulative[index];
                        if (start <= 0.5) continue;
                        if (starts.Any(existing => Math.Abs(existing - start) < 1)) continue;

                        starts.Add(Math.Round(start, 3));
                    }
                }

                chapters = starts;
                durationSeconds = Math.Round(total, 3);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Instance?.Logger?.Debug("DvdIfoChapters - resolve failed: " + e.Message);
                return false;
            }
        }

        private static Assembly FindDvdLib()
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, DvdLibAssembly, StringComparison.Ordinal));
            if (loaded != null) return loaded;

            var pluginsPath = Plugin.Instance?.ApplicationPaths?.PluginsPath;
            if (string.IsNullOrEmpty(pluginsPath)) return null;

            var path = Path.Combine(pluginsPath, DvdLibAssembly + ".dll");
            if (!File.Exists(path)) return null;

            try
            {
                return Assembly.LoadFrom(path);
            }
            catch (Exception e)
            {
                Plugin.Instance?.Logger?.Debug("DvdIfoChapters - load DvdMounter failed: " + e.Message);
                return null;
            }
        }

        private static double CellSeconds(object cell)
        {
            var playbackInfo = GetProperty(cell, "PlaybackInfo");
            var time = playbackInfo == null ? null : GetField(playbackInfo, "PlaybackTime");
            if (time == null) return 0;

            double seconds = ReadByte(time, "Hour") * 3600 + ReadByte(time, "Minute") * 60 +
                             ReadByte(time, "Second");
            var frames = ReadByte(time, "Frames");
            var frameRate = ReadByte(time, "FrameRate");
            if (frameRate > 0 && frames > 0) seconds += frames / (double)frameRate;

            return seconds;
        }

        private static object GetProperty(object instance, string name) =>
            instance?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(instance);

        private static object GetField(object instance, string name) =>
            instance?.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(instance);

        private static byte ReadByte(object instance, string name) =>
            instance == null ? (byte)0 : Convert.ToByte(GetField(instance, name) ?? (byte)0);

        private static ushort ReadUShort(object instance, string name) =>
            instance == null ? (ushort)0 : Convert.ToUInt16(GetProperty(instance, name) ?? (ushort)0);

        /// <summary>按引用比较 Cell 实例，避免 DvdLib 未重写 Equals 时碰撞。</summary>
        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

            public new bool Equals(object x, object y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
