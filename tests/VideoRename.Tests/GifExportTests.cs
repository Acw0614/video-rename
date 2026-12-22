using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

                var all = GifExportService.PlanJobs(new[] { video }, "", Path.Combine(dir, "gif"));
                Assert.Equal(3, all.Jobs.Count);
                Assert.Equal(0, all.SkippedExistingCount);

                var onlyA = GifExportService.PlanJobs(new[] { video }, "A", Path.Combine(dir, "gif"));
                Assert.Equal(2, onlyA.Jobs.Count);
                Assert.Equal(0, onlyA.SkippedExistingCount);
                Assert.Equal(Path.Combine(dir, "gif", "03_A.gif"), onlyA.Jobs[0].OutputPath);
                // 同批同名第二个加序号，两个都要导出
                Assert.Equal(Path.Combine(dir, "gif", "03_A (2).gif"), onlyA.Jobs[1].OutputPath);
                Assert.Equal(10.0, onlyA.Jobs[0].MarkSeconds);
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
                var plan = GifExportService.PlanJobs(new[] { video }, "", Path.Combine(dir, "gif"));
                Assert.Empty(plan.Jobs);
                Assert.Equal(0, plan.SkippedExistingCount);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Theory]
        // 基础名已存在：单标记跳过，不顺延生成 (2)
        [InlineData("03_A.gif", 1, 0, "")]
        // 同名双标记重跑：基础名和 (2) 都已存在，两个都跳过
        [InlineData("03_A.gif|03_A (2).gif", 2, 0, "")]
        // 只有基础名已存在：第一个跳过，第二个仍导出到自己的 (2) 位置
        [InlineData("03_A.gif", 2, 1, "03_A (2).gif")]
        // 只有 (2) 已存在：第一个导出基础名，第二个跳过
        [InlineData("03_A (2).gif", 2, 1, "03_A.gif")]
        public void PlanJobs_ExistingOutputSkipsWithoutRenumbering(
            string existingNames, int markCount, int expectedJobs, string expectedOutputName)
        {
            string dir = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string video = Path.Combine(dir, "03.mp4");
                File.WriteAllBytes(video, new byte[] { 1 });
                var entries = Enumerable.Range(0, markCount)
                    .Select(i => new Bookmark.Entry(10000 + i * 10000, "A*0*t"))
                    .ToList();
                Bookmark.Write(Path.Combine(dir, "03.pbf"), entries);
                string gifDir = Path.Combine(dir, "gif");
                Directory.CreateDirectory(gifDir);
                foreach (string name in existingNames.Split('|'))
                    File.WriteAllBytes(Path.Combine(gifDir, name), new byte[] { 9 });

                var plan = GifExportService.PlanJobs(new[] { video }, "A", gifDir);

                Assert.Equal(expectedJobs, plan.Jobs.Count);
                Assert.Equal(markCount - expectedJobs, plan.SkippedExistingCount);
                if (expectedJobs > 0)
                    Assert.Equal(Path.Combine(gifDir, expectedOutputName), plan.Jobs[0].OutputPath);
                // 跳过就是跳过：规划不该顺延出 (3) 之类的新名字
                Assert.DoesNotContain(plan.Jobs, j => j.OutputPath.Contains(" (3)"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void PlanJobs_UnifiedOutputDir_CrossFolderSameNameDedupesAndSkips()
        {
            // 多个文件夹导入、同名视频同名标记：全部落一个输出文件夹，
            // 第一个占基础名、第二个 (2)，重跑两个都跳过，永不覆盖。
            string root = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            string dirA = Path.Combine(root, "a");
            string dirB = Path.Combine(root, "b");
            string outDir = Path.Combine(root, "out");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            try
            {
                var videos = new List<string>();
                foreach (string dir in new[] { dirA, dirB })
                {
                    string video = Path.Combine(dir, "03.mp4");
                    File.WriteAllBytes(video, new byte[] { 1 });
                    Bookmark.Write(Path.Combine(dir, "03.pbf"), new List<Bookmark.Entry>
                    {
                        new Bookmark.Entry(10000, "A*0*t"),
                    });
                    videos.Add(video);
                }

                var plan = GifExportService.PlanJobs(videos, "A", outDir);
                Assert.Equal(2, plan.Jobs.Count);
                Assert.Equal(0, plan.SkippedExistingCount);
                Assert.Equal(Path.Combine(outDir, "03_A.gif"), plan.Jobs[0].OutputPath);
                Assert.Equal(Path.Combine(outDir, "03_A (2).gif"), plan.Jobs[1].OutputPath);
                // 规划不创建输出文件夹
                Assert.False(Directory.Exists(outDir));

                // 模拟已导出后重跑：两处都有文件，两个都跳过，不顺延 (3)
                Directory.CreateDirectory(outDir);
                File.WriteAllBytes(Path.Combine(outDir, "03_A.gif"), new byte[] { 9 });
                File.WriteAllBytes(Path.Combine(outDir, "03_A (2).gif"), new byte[] { 9 });
                var rerun = GifExportService.PlanJobs(videos, "A", outDir);
                Assert.Empty(rerun.Jobs);
                Assert.Equal(2, rerun.SkippedExistingCount);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void PlanJobs_NullOutputDir_DefaultsToFirstVideoGifDir()
        {
            // 不给输出文件夹时默认第一个视频同目录的 gif 子文件夹，
            // 后面文件夹的视频也落这里（一次导出一个文件夹）。
            string root = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            string dirA = Path.Combine(root, "a");
            string dirB = Path.Combine(root, "b");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            try
            {
                var videos = new List<string>();
                foreach (string dir in new[] { dirA, dirB })
                {
                    string video = Path.Combine(dir, "03.mp4");
                    File.WriteAllBytes(video, new byte[] { 1 });
                    Bookmark.Write(Path.Combine(dir, "03.pbf"), new List<Bookmark.Entry>
                    {
                        new Bookmark.Entry(10000, "A*0*t"),
                    });
                    videos.Add(video);
                }

                Assert.Equal(Path.Combine(dirA, "gif"), GifExportService.DefaultOutputDir(videos));
                Assert.Null(GifExportService.DefaultOutputDir(new List<string>()));
                Assert.Null(GifExportService.DefaultOutputDir(null));

                var plan = GifExportService.PlanJobs(videos, "A", null);
                Assert.Equal(2, plan.Jobs.Count);
                Assert.All(plan.Jobs, j =>
                    Assert.Equal(Path.Combine(dirA, "gif"), Path.GetDirectoryName(j.OutputPath)));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void ExportOne_ExistingOutputSkipsWithoutOverwriting()
        {
            string dir = Path.Combine(Path.GetTempPath(), "vr_gif_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string video = Path.Combine(dir, "03.mp4");
                File.WriteAllBytes(video, new byte[] { 1 });
                string output = Path.Combine(dir, "gif", "03_A.gif");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllBytes(output, new byte[] { 9, 8, 7 });

                var result = GifExportService.ExportOne(new GifExportService.GifJob
                {
                    VideoPath = video,
                    MarkName = "A",
                    MarkSeconds = 10,
                    OutputPath = output
                }, 0, 3, "ffmpeg.stub");

                Assert.False(result.Success);
                Assert.True(result.ExistingSkipped);
                Assert.Equal(new byte[] { 9, 8, 7 }, File.ReadAllBytes(output));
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

        [Fact]
        public void EffectiveStepIndexes_SkipsDuplicateEffectiveSteps()
        {
            // 源宽 480、起始档 2（720/12）：720/640/560/480 四档有效宽都是 480，
            // 帧率颜色相同，编出来逐字节一样（实测 md5 相同），只留第一档。
            var idx = GifExportService.EffectiveStepIndexes(2, 480);
            Assert.Equal(new[] { 2, 6, 7, 8, 9, 10, 11, 12 }, idx);
        }

        [Fact]
        public void EffectiveStepIndexes_Property_NoDuplicateEffectiveTuples()
        {
            foreach (int srcW in new[] { 0, 200, 320, 480, 720, 1280, 3840 })
            {
                for (int start = 0; start < GifExportService.Ladder.Length; start++)
                {
                    var idx = GifExportService.EffectiveStepIndexes(start, srcW);
                    Assert.Equal(start, idx[0]);
                    Assert.Equal(GifExportService.Ladder.Length - 1, idx[idx.Count - 1]);
                    var seen = new HashSet<string>();
                    for (int k = 0; k < idx.Count; k++)
                    {
                        if (k > 0) Assert.True(idx[k] > idx[k - 1]);
                        var step = GifExportService.Ladder[idx[k]];
                        int eff = srcW > 0 ? Math.Min(step.Width, srcW) : step.Width;
                        Assert.True(seen.Add($"{eff}/{step.Fps}/{step.Colors}"));
                    }
                    if (srcW == 0)
                        Assert.Equal(GifExportService.Ladder.Length - start, idx.Count);
                }
            }
        }

        [Fact]
        public void BuildTmpPath_IsUniqueAndNeverFixedName()
        {
            // 固定临时名会覆盖用户恰好同名的文件，违反永不覆盖。
            var seen = new HashSet<string>();
            for (int i = 0; i < 1000; i++)
            {
                string tmp = GifExportService.BuildTmpPath(@"D:\gif\a_b.gif");
                Assert.NotEqual(@"D:\gif\a_b.gif.tmp.gif", tmp);
                Assert.True(seen.Add(tmp));
            }
        }
    }
}
