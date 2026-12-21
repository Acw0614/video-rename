using System.Collections.Generic;
using System.IO;
using System.Text;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 无损剪辑/合并的书签平移与段规范化此前一条测试都没有：
    // 平移错一位不会报错，只会让 PotPlayer 书签悄悄指到错误画面。
    // 这里锁住用户定的规则：段内平移、被剪掉区域的书签删除、
    // 合并整体后移、相邻段不合并、重叠段合并。
    public class BookmarkTrimTests
    {
        private static List<Segment> TwoSegments()
        {
            // 保留 [10,20] 与 [30,45]，剪掉 [0,10)、(20,30)、(45,∞)
            return new List<Segment> { new Segment(10, 20), new Segment(30, 45) };
        }

        [Theory]
        [InlineData(10000, 0)]      // 第一段起点 → 输出 0
        [InlineData(15000, 5000)]   // 第一段中间
        [InlineData(20000, 10000)]  // 第一段终点
        [InlineData(30000, 10000)]  // 第二段起点 → 第一段时长之后
        [InlineData(40000, 20000)]  // 第二段中间：10 + (40-30)
        [InlineData(45000, 25000)]  // 第二段终点 → 输出总时长
        public void ShiftForTrim_InsideSegments_MapsToOutputTimeline(long timeMs, long expectedMs)
        {
            Bookmark.Entry shifted = Bookmark.ShiftForTrim(new Bookmark.Entry(timeMs, "名称*0*thumb"), TwoSegments());

            Assert.NotNull(shifted);
            Assert.Equal(expectedMs, shifted.TimeMs);
            Assert.Equal("名称*0*thumb", shifted.Rest); // 时间戳之后原样保留
        }

        [Theory]
        [InlineData(0)]      // 剪掉的头部
        [InlineData(9999)]   // 第一段起点之前
        [InlineData(25000)]  // 段间隙
        [InlineData(45001)]  // 末段之后
        public void ShiftForTrim_InCutRegions_DeletesBookmark(long timeMs)
        {
            Assert.Null(Bookmark.ShiftForTrim(new Bookmark.Entry(timeMs, "x"), TwoSegments()));
        }

        [Fact]
        public void ShiftForTrim_NoSegmentsOrEntry_ReturnsNull()
        {
            Assert.Null(Bookmark.ShiftForTrim(new Bookmark.Entry(1000, "x"), new List<Segment>()));
            Assert.Null(Bookmark.ShiftForTrim(null, TwoSegments()));
        }

        [Fact]
        public void ShiftForMerge_AddsCumulativeDuration_KeepsRest()
        {
            Bookmark.Entry shifted = Bookmark.ShiftForMerge(new Bookmark.Entry(5000, "名*1*块"), 62.5);

            Assert.Equal(67500, shifted.TimeMs);
            Assert.Equal("名*1*块", shifted.Rest);
            Assert.Null(Bookmark.ShiftForMerge(null, 10));
        }

        [Fact]
        public void NormalizeSegments_SortsAndMergesOverlaps_ButKeepsAdjacentSeparate()
        {
            var input = new List<Segment>
            {
                new Segment(30, 45),
                new Segment(10, 20),
                new Segment(18, 25),  // 与 [10,20] 真重叠 → 合并为 [10,25]
                new Segment(45, 50),  // 与 [30,45] 首尾相接 → 不合并（列表里仍是两段）
            };

            List<Segment> result = TrimService.NormalizeSegments(input);

            Assert.Equal(3, result.Count);
            Assert.Equal(10, result[0].Start);
            Assert.Equal(25, result[0].End);
            Assert.Equal(30, result[1].Start);
            Assert.Equal(45, result[1].End);
            Assert.Equal(45, result[2].Start);
            Assert.Equal(50, result[2].End);
            // 输入段不被改动（合并只动副本）
            Assert.Equal(20, input[1].End);
        }

        [Fact]
        public void NormalizeSegments_EmptyOrNull_ReturnsEmpty()
        {
            Assert.Empty(TrimService.NormalizeSegments(new List<Segment>()));
            Assert.Empty(TrimService.NormalizeSegments(null));
        }

        [Fact]
        public void WriteThenRead_RoundTrips_Utf16BomAndRestPreserved()
        {
            using (var tools = new TestTools())
            {
                string pbf = Path.Combine(tools.Dir, "clip.pbf");
                var entries = new List<Bookmark.Entry>
                {
                    new Bookmark.Entry(1234, "第一条*0*thumbdata"),
                    new Bookmark.Entry(60000, "第二条*2*more"),
                };

                Assert.True(Bookmark.Write(pbf, entries));

                byte[] raw = File.ReadAllBytes(pbf);
                Assert.Equal(0xFF, raw[0]); // UTF-16LE BOM，PotPlayer 靠它认编码
                Assert.Equal(0xFE, raw[1]);
                Assert.False(File.Exists(pbf + ".tmp")); // 临时文件已替换走，不留残

                List<Bookmark.Entry> read = Bookmark.Read(pbf);
                Assert.Equal(2, read.Count);
                Assert.Equal(1234, read[0].TimeMs);
                Assert.Equal("第一条*0*thumbdata", read[0].Rest);
                Assert.Equal(60000, read[1].TimeMs);
                Assert.Equal("第二条*2*more", read[1].Rest);
            }
        }

        [Fact]
        public void Read_SkipsHeaderAndMalformedLines()
        {
            using (var tools = new TestTools())
            {
                string pbf = Path.Combine(tools.Dir, "clip.pbf");
                string text = "[Bookmark]\r\n" +
                              "0=5000*好*0*t\r\n" +
                              "坏行没有等号\r\n" +
                              "x=6000*行号非数字*0*t\r\n" +
                              "1=没有星号结构\r\n" +
                              "2=abc*时间非数字*0*t\r\n";
                File.WriteAllBytes(pbf, WithBom(text));

                List<Bookmark.Entry> read = Bookmark.Read(pbf);

                Assert.Single(read);
                Assert.Equal(5000, read[0].TimeMs);
            }
        }

        [Fact]
        public void Read_MissingFile_ReturnsEmpty()
        {
            Assert.Empty(Bookmark.Read(Path.Combine(Path.GetTempPath(), "不存在的书签-xyz.pbf")));
            Assert.Empty(Bookmark.Read(null));
        }

        [Fact]
        public void FindForVideo_MatchesSameStem_CaseInsensitively()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("Clip.mp4");
                tools.WriteFile("CLIP.PBF");
                tools.WriteFile("other.pbf");

                string found = Bookmark.FindForVideo(video);

                Assert.NotNull(found);
                Assert.Equal("CLIP.PBF", Path.GetFileName(found));
                Assert.Null(Bookmark.FindForVideo(tools.WriteFile("nobookmark.mp4")));
            }
        }

        private static byte[] WithBom(string text)
        {
            byte[] preamble = Encoding.Unicode.GetPreamble();
            byte[] body = Encoding.Unicode.GetBytes(text);
            var all = new byte[preamble.Length + body.Length];
            System.Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
            System.Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);
            return all;
        }
    }
}
