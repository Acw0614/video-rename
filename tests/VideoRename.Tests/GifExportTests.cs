using System;
using System.Collections.Generic;
using System.IO;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 书签导出 GIF 的纯逻辑：标记名称解析、名称筛选、输出命名/去重、降档阶梯。
    // ffmpeg 真编码不在这里跑（依赖外部工具），只锁住参数拼装与规划结果。
    public class GifExportTests
    {
        [Theory]
        [InlineData("A*0*thumb", "A")]
        [InlineData("第一条*2*more", "第一条")]
        [InlineData(" A段 *0*x", "A段")]
        [InlineData("", "")]
        [InlineData("无星号名称", "无星号名称")]
        public void EntryName_IsFirstStarField(string rest, string expected)
        {
            Assert.Equal(expected, new Bookmark.Entry(1000, rest).Name);
        }

        [Theory]
        [InlineData("A", "", true)]        // 筛选为空 = 全部
        [InlineData("", "", true)]         // 没起名的标记，空筛选也导出
        [InlineData("A", "A", true)]
        [InlineData("A-1", "A", true)]     // 包含匹配
        [InlineData("a段", "A", true)]     // 忽略大小写
        [InlineData("B", "A", false)]
        [InlineData("", "A", false)]       // 没起名不命中具体筛选
        [InlineData("精彩瞬间", "精彩", true)]
        public void MatchesFilter_ContainsIgnoreCase(string name, string filter, bool expected)
        {
            Assert.Equal(expected, GifExportService.MatchesFilter(name, filter));
        }

        [Theory]
        [InlineData("a/b:c*d", "a_b_c_d")]
        [InlineData("  A段  ", "A段")]
        [InlineData("名字.", "名字")]
        [InlineData("", "")]
        public void SanitizeFileNamePart_ReplacesInvalidChars(string name, string expected)
        {
            Assert.Equal(expected, GifExportService.SanitizeFileNamePart(name));
        }

        [Fact]
        public void BuildOutputFileName_UsesMarkNameOrTimestamp()
        {
            Assert.Equal("03_A.gif", GifExportService.BuildOutputFileName("03", "A", 290));
            // 没起名：用分-秒时间戳占位，290 秒 = 04-50
            Assert.Equal("03_04-50.gif", GifExportService.BuildOutputFileName("03", "", 290));
            // 超过一小时带小时段
            Assert.Equal("03_1-02-03.gif", GifExportService.BuildOutputFileName("03", "", 3723));
        }

        [Fact]
        public void PlanJobs_FiltersByName_AndDedupesOutputs()
        {
            string dir = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string video = Path.Combine(dir, "03.mp4");
                File.WriteAllBytes(video, new byte[] { 1 });
                // 两个同名 A 标记 + 一个 B 标记
                Bookmark.Write(Path.Combine(dir, "03.pbf"), new List<Bookmark.Entry>
                {
                    new Bookmark.Entry(10000, "A*0*t"),
                    new Bookmark.Entry(20000, "A*0*t"),
                    new Bookmark.Entry(30000, "B*0*t"),
                });

                var all = GifExportService.PlanJobs(new[] { video }, "");
                Assert.Equal(3, all.Count);

                var onlyA = GifExportService.PlanJobs(new[] { video }, "A");
                Assert.Equal(2, onlyA.Count);
                Assert.Equal(Path.Combine(dir, "gif", "03_A.gif"), onlyA[0].OutputPath);
                // 同名第二个加序号，不覆盖
                Assert.Equal(Path.Combine(dir, "gif", "03_A (2).gif"), onlyA[1].OutputPath);
                Assert.Equal(10.0, onlyA[0].MarkSeconds);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void PlanJobs_SkipsVideosWithoutBookmarks()
        {
            string dir = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string video = Path.Combine(dir, "01.mp4");
                File.WriteAllBytes(video, new byte[] { 1 });
                Assert.Empty(GifExportService.PlanJobs(new[] { video }, ""));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void Ladder_DescendsFromLargeToSmall()
        {
            // 2MB 内能大则大：阶梯必须从大到小，宽度/帧率单调不增。
            for (int i = 1; i < GifExportService.Ladder.Length; i++)
            {
                Assert.True(GifExportService.Ladder[i].Width <= GifExportService.Ladder[i - 1].Width);
                Assert.True(GifExportService.Ladder[i].Fps <= GifExportService.Ladder[i - 1].Fps);
            }
            // 默认 3 秒从 720 档起步：2MB 内能大则大，超了再降
            Assert.Equal(720, GifExportService.Ladder[GifExportService.StartStepIndex(3)].Width);
            // 短时长可以更大，长时长起步更低
            Assert.True(GifExportService.StartStepIndex(1) < GifExportService.StartStepIndex(3));
            Assert.True(GifExportService.StartStepIndex(10) > GifExportService.StartStepIndex(3));
        }

        [Fact]
        public void BuildArgs_UsesPaletteAndDurationNotTo()
        {
            string args = GifExportService.BuildArgs(
                "D:\\v\\03.mp4", 290, 3,
                new GifExportService.LadderStep(640, 12, 256),
                "D:\\v\\gif\\03_A.gif");

            // 限解码线程：默认帧线程在 4K 源上单进程吃 1.9GB，限 2 线程降到 0.27GB
            Assert.Contains("-threads 2", args);
            Assert.Contains("-ss 290.000000", args);
            Assert.Contains("-t 3.000000", args);
            Assert.DoesNotContain(" -to ", args);
            Assert.Contains("fps=12", args);
            Assert.Contains("scale='min(640,iw)':-2", args);
            Assert.Contains("palettegen=max_colors=256", args);
            Assert.Contains("paletteuse", args);
            Assert.Contains("-loop 0", args);

            // -t 必须在 -i 之前：放输出侧只截断输出、不限制解码量，ffmpeg 会把
            // -ss 之后的整部片子喂进调色板链（AV1 源实测 273 秒 vs 2.9 秒）。
            int tIdx = args.IndexOf("-t ", StringComparison.Ordinal);
            int iIdx = args.IndexOf(" -i ", StringComparison.Ordinal);
            Assert.True(tIdx >= 0 && iIdx >= 0);
            Assert.True(tIdx < iIdx, "-t 必须放在 -i 之前（输入侧），否则会喂全片进滤镜链");
        }
    }
}
