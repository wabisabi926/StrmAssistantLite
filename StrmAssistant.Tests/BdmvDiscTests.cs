using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using StrmAssistant.Common;
using Xunit;

namespace StrmAssistant.Tests
{
    /// <summary>
    /// BDMV / VIDEO_TS 目录（未封装成 ISO 的碟片结构）解析用例。
    /// 夹具在运行期生成：只造出解析器真正读取的那几个结构，避免把二进制样本提交进仓库。
    /// </summary>
    public class BdmvDiscTests : IDisposable
    {
        private readonly string _root;

        public BdmvDiscTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "lite-disc-" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, true);
            }
            catch
            {
                // 清理失败不影响用例结论
            }
        }

        [Theory]
        [InlineData("/media/movie/BDMV")]
        [InlineData("/media/movie/BDMV/index.bdmv")]
        [InlineData("/media/movie/BDMV/STREAM/00001.m2ts")]
        [InlineData(@"D:\media\movie\BDMV\PLAYLIST\00001.mpls")]
        public void LooksLikeBdmvPath_RecognisesDiscLayout(string path)
        {
            Assert.True(IsoMounter.LooksLikeBdmvPath(path));
            Assert.True(IsoMounter.LooksLikeDiscPath(path));
            Assert.False(IsoMounter.LooksLikeIsoPath(path));
        }

        [Theory]
        [InlineData("/media/dvd/VIDEO_TS")]
        [InlineData("/media/dvd/VIDEO_TS/video_ts.ifo")]
        [InlineData("/media/dvd/VIDEO_TS/VTS_01_1.VOB")]
        public void LooksLikeVideoTsPath_RecognisesDvdLayout(string path)
        {
            Assert.True(IsoMounter.LooksLikeVideoTsPath(path));
            Assert.True(IsoMounter.LooksLikeDiscPath(path));
        }

        [Fact]
        public void LooksLikeDiscPath_StillAcceptsIso()
        {
            Assert.True(IsoMounter.LooksLikeDiscPath("/media/movie.iso"));
            Assert.False(IsoMounter.LooksLikeBdmvPath("/media/movie.iso"));
            Assert.False(IsoMounter.LooksLikeVideoTsPath("/media/movie.iso"));
        }

        [Theory]
        [InlineData("/media/movie/BDMV", "/media/movie")]
        [InlineData("/media/movie/BDMV/index.bdmv", "/media/movie")]
        [InlineData("/media/movie/BDMV/STREAM/00001.m2ts", "/media/movie")]
        [InlineData("/media/dvd/VIDEO_TS/VTS_01_1.VOB", "/media/dvd")]
        [InlineData(@"D:\media\movie\BDMV\PLAYLIST\00001.mpls", "D:/media/movie")]
        public void ResolveDiscRoot_ReturnsLibraryRoot(string input, string expected)
        {
            Assert.Equal(expected, IsoMounter.ResolveDiscRoot(input));
        }

        [Fact]
        public void ResolveDiscRoot_ReturnsNullWithoutDiscMarker()
        {
            Assert.Null(IsoMounter.ResolveDiscRoot("/media/movie/00001.mkv"));
            Assert.Null(IsoMounter.ResolveDiscRoot(string.Empty));
        }

        [Fact]
        public void ResolveFromDirectory_PicksPlaylistTitleInsteadOfLargestStream()
        {
            CreateBlurayFixture();

            var info = UdfTitleResolver.ResolveFromDirectory(_root);

            Assert.NotNull(info);
            Assert.True(info.IsBluray);
            // 99999.m2ts 体积更大，但 playlist 指向的是 00001.m2ts —— 必须按 playlist 选片
            Assert.Equal(@"BDMV\STREAM\00001.m2ts", info.RelativePath);
            Assert.Equal("00001.mpls", info.SourceName);
            Assert.Equal(10.0, info.DurationSeconds, 1);
        }

        [Fact]
        public void ResolveFromDirectory_ReadsChaptersFromPlayListMark()
        {
            CreateBlurayFixture();

            var info = UdfTitleResolver.ResolveFromDirectory(_root);

            Assert.NotNull(info);
            Assert.Equal(2, info.Chapters.Count);
            Assert.Equal(0.0, info.Chapters[0], 1);
            Assert.Equal(5.0, info.Chapters[1], 1);
        }

        [Fact]
        public void ResolveFromDirectory_PrefersVts01MainTitle()
        {
            var videoTs = Path.Combine(_root, "VIDEO_TS");
            Directory.CreateDirectory(videoTs);
            File.WriteAllBytes(Path.Combine(videoTs, "VTS_01_1.VOB"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(videoTs, "VTS_02_1.VOB"), new byte[8192]);

            var info = UdfTitleResolver.ResolveFromDirectory(_root);

            Assert.NotNull(info);
            Assert.False(info.IsBluray);
            Assert.Equal(@"VIDEO_TS\VTS_01_1.VOB", info.RelativePath);
        }

        // ---------- 碟片根目录（库条目路径） ----------

        [Fact]
        public void LooksLikeDiscDirectory_AcceptsLibraryRootFolder()
        {
            CreateBlurayFixture();

            Assert.True(IsoMounter.LooksLikeDiscDirectory(_root));
            Assert.True(IsoMounter.LooksLikeDiscPath(_root));
        }

        [Fact]
        public void LooksLikeDiscDirectory_RejectsPlainAndMissingDirectories()
        {
            var plain = Path.Combine(_root, "plain");
            Directory.CreateDirectory(plain);

            Assert.False(IsoMounter.LooksLikeDiscDirectory(plain));
            Assert.False(IsoMounter.LooksLikeDiscPath(plain));
            Assert.False(IsoMounter.LooksLikeDiscDirectory(Path.Combine(_root, "missing")));
            // ISO 文件仍只按扩展名判定，不受目录探测影响
            Assert.True(IsoMounter.LooksLikeDiscPath("/media/movie.iso"));
        }

        [Fact]
        public void ResolveRootDirectory_NormalisesLibraryRootFolder()
        {
            CreateBlurayFixture();

            var root = IsoMounter.ResolveRootDirectory(_root + Path.DirectorySeparatorChar);

            Assert.NotNull(root);
            Assert.DoesNotContain("\\", root);
            Assert.Null(IsoMounter.ResolveRootDirectory(Path.Combine(_root, "missing")));
        }

        // ---------- 多段 playlist 的目录采样 ----------

        [Fact]
        public void WriteProbeSampleFromDirectory_WritesMultiClipSample()
        {
            CreateMultiClipFixture(clips: 3, secondsPerClip: 2);

            var destination = Path.Combine(_root, "sample.ts");
            var title = UdfTitleResolver.WriteProbeSampleFromDirectory(_root, destination, 64L * 1024 * 1024);

            Assert.NotNull(title);
            Assert.Null(title.UnsupportedReason);
            Assert.Equal(3, title.TotalClips);
            Assert.Equal(3, title.SampledClips);
            Assert.Equal(6.0, title.DurationSeconds, 3);
            Assert.Equal(3 * 1024, title.TotalBytes);
            Assert.True(new FileInfo(destination).Length > 0);
        }

        [Fact]
        public void GetProbePath_MultiClipDirectoryFallsBackToSample()
        {
            CreateMultiClipFixture(clips: 3, secondsPerClip: 2);

            var probePath = IsoMounter.GetProbePath(_root);

            try
            {
                Assert.NotNull(probePath);
                Assert.EndsWith(".ts", probePath, StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(probePath));
            }
            finally
            {
                if (!string.IsNullOrEmpty(probePath)) File.Delete(probePath);
            }
        }

        [Fact]
        public void GetProbePath_SingleClipDirectoryReturnsStreamFile()
        {
            CreateBlurayFixture();

            var probePath = IsoMounter.GetProbePath(_root);

            Assert.NotNull(probePath);
            Assert.EndsWith("00001.m2ts", probePath, StringComparison.OrdinalIgnoreCase);
        }

        private void CreateBlurayFixture()
        {
            var playlistDir = Path.Combine(_root, "BDMV", "PLAYLIST");
            var streamDir = Path.Combine(_root, "BDMV", "STREAM");
            Directory.CreateDirectory(playlistDir);
            Directory.CreateDirectory(streamDir);

            File.WriteAllBytes(Path.Combine(_root, "BDMV", "index.bdmv"), new byte[64]);
            File.WriteAllBytes(Path.Combine(streamDir, "00001.m2ts"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(streamDir, "99999.m2ts"), new byte[8192]);
            File.WriteAllBytes(Path.Combine(playlistDir, "00001.mpls"),
                BuildMpls("00001", 10.0, new[] { 0.0, 5.0 }));
        }

        /// <summary>多段 playlist 的碟片目录夹具（真实原盘的常态：正片由许多 m2ts 片段拼成）。</summary>
        private void CreateMultiClipFixture(int clips, int secondsPerClip)
        {
            var playlistDir = Path.Combine(_root, "BDMV", "PLAYLIST");
            var streamDir = Path.Combine(_root, "BDMV", "STREAM");
            Directory.CreateDirectory(playlistDir);
            Directory.CreateDirectory(streamDir);

            for (var i = 1; i <= clips; i++)
                File.WriteAllBytes(Path.Combine(streamDir, i.ToString("D5") + ".m2ts"), new byte[1024]);

            File.WriteAllBytes(Path.Combine(playlistDir, "00000.mpls"),
                BuildMultiClipMpls(clips, secondsPerClip));
        }

        private static byte[] BuildMultiClipMpls(int clips, double secondsPerClip)
        {
            const int headerSize = 16;
            const int stnSize = 16;
            const int playItemBodySize = 32;
            const int itemLength = playItemBodySize + stnSize;
            var playlistBodySize = 6 + clips * (2 + itemLength);
            var markStart = headerSize + 4 + playlistBodySize;

            var data = new byte[markStart + 4 + 2];
            var pos = 0;

            WriteAscii(data, ref pos, "MPLS0200");
            WriteUInt32(data, ref pos, headerSize);
            WriteUInt32(data, ref pos, (uint)markStart);

            WriteUInt32(data, ref pos, (uint)playlistBodySize);
            WriteUInt16(data, ref pos, 0);              // 保留
            WriteUInt16(data, ref pos, (ushort)clips);  // PlayItem 数
            WriteUInt16(data, ref pos, 0);              // SubPath 数

            for (var i = 0; i < clips; i++)
            {
                WriteUInt16(data, ref pos, itemLength);
                WriteAscii(data, ref pos, (i + 1).ToString("D5"));
                WriteAscii(data, ref pos, "M2TS");
                WriteUInt16(data, ref pos, 0);          // 保留 + multi_angle + connection_condition
                data[pos++] = 0;                        // stc_id
                WriteUInt32(data, ref pos, 0);          // IN_time
                WriteUInt32(data, ref pos, (uint)Math.Round(secondsPerClip * 45000));
                pos += 8;                               // UO_mask_table
                data[pos++] = 0;                        // random_access_flag
                data[pos++] = 0;                        // still_mode
                pos += 2;                               // still_time

                WriteUInt16(data, ref pos, stnSize - 2); // STN_table 长度
                WriteUInt16(data, ref pos, 0);
                pos += 8;                               // 8 类流计数全 0
                pos += 4;                               // 保留
            }

            WriteUInt32(data, ref pos, 2);              // PlayListMark 长度（仅 mark 数）
            WriteUInt16(data, ref pos, 0);              // mark 数 = 0

            return data;
        }

        /// <summary>
        /// 造一个最小可解析的 MPLS：单 PlayItem + 2 个章节标记 + 空 STN 表。
        /// 布局按 BD-ROM 规范与被测解析器的读取顺序逐字节对应。
        /// </summary>
        private static byte[] BuildMpls(string clipName, double durationSeconds, IReadOnlyList<double> chapterSeconds)
        {
            const int headerSize = 16;
            const int stnSize = 16;                     // 长度2 + 保留2 + 8 流计数 + 保留4
            const int playItemBodySize = 32;            // itemLength 之后的固定字段
            var itemLength = playItemBodySize + stnSize;
            var playlistLength = 2 + 2 + 2 + 2 + itemLength;
            var markStart = headerSize + 4 + playlistLength;
            var markCount = chapterSeconds?.Count ?? 0;
            var markLength = 2 + 14 * markCount;

            var total = markStart + 4 + markLength;
            var data = new byte[total];
            var pos = 0;

            WriteAscii(data, ref pos, "MPLS0200");
            WriteUInt32(data, ref pos, headerSize);
            WriteUInt32(data, ref pos, (uint)markStart);

            // PlayList()
            WriteUInt32(data, ref pos, (uint)playlistLength);
            WriteUInt16(data, ref pos, 0);              // 保留
            WriteUInt16(data, ref pos, 1);              // PlayItem 数
            WriteUInt16(data, ref pos, 0);              // SubPath 数

            // PlayItem()
            WriteUInt16(data, ref pos, (ushort)itemLength);
            WriteAscii(data, ref pos, clipName);
            WriteAscii(data, ref pos, "M2TS");
            WriteUInt16(data, ref pos, 0);              // 保留11 + multi_angle1 + connection_condition4
            data[pos++] = 0;                            // stc_id
            WriteUInt32(data, ref pos, 0);              // IN_time
            WriteUInt32(data, ref pos, (uint)Math.Round(durationSeconds * 45000));
            pos += 8;                                   // UO_mask_table
            data[pos++] = 0;                            // random_access_flag + 保留
            data[pos++] = 0;                            // still_mode
            pos += 2;                                   // still_time

            // STN_table()
            WriteUInt16(data, ref pos, stnSize - 2);
            WriteUInt16(data, ref pos, 0);
            pos += 8;                                   // 8 个流计数全 0
            pos += 4;                                   // 保留

            // PlayListMark()
            WriteUInt32(data, ref pos, (uint)markLength);
            WriteUInt16(data, ref pos, (ushort)markCount);

            foreach (var chapter in chapterSeconds ?? Array.Empty<double>())
            {
                data[pos++] = 0;                        // 保留
                data[pos++] = 1;                        // mark_type = 1（entry mark / 章节）
                WriteUInt16(data, ref pos, 0);          // PlayItem_ref
                WriteUInt32(data, ref pos, (uint)Math.Round(chapter * 45000));
                WriteUInt32(data, ref pos, 0);          // duration
                WriteUInt16(data, ref pos, 0xFFFF);     // entry_ES_PID
            }

            return data;
        }

        private static void WriteAscii(byte[] data, ref int pos, string value)
        {
            var bytes = Encoding.ASCII.GetBytes(value);
            Buffer.BlockCopy(bytes, 0, data, pos, bytes.Length);
            pos += bytes.Length;
        }

        private static void WriteUInt16(byte[] data, ref int pos, ushort value)
        {
            data[pos++] = (byte)(value >> 8);
            data[pos++] = (byte)value;
        }

        private static void WriteUInt32(byte[] data, ref int pos, uint value)
        {
            data[pos++] = (byte)(value >> 24);
            data[pos++] = (byte)(value >> 16);
            data[pos++] = (byte)(value >> 8);
            data[pos++] = (byte)value;
        }
    }
}
