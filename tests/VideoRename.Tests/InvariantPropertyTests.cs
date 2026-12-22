using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 隐含不变量属性测试：核心纯逻辑逐条用确定性种子随机样本 + 边界用例验证。
    // 种子固定，Windows 上可复现；属性失败 = 找到反例 = 真 bug。
    // 首轮实测（2026-12-21，harness 58.9 万样本）抓到 4 个真 bug 并已修复，
    // 反例固化在下方 Regression 用例里：
    // 1. NormalizeTemplate 相邻 token 被整对删掉（{size}{duration} 变空模板）
    // 2. ToTemplate 不认「扩展名」，{ext} 模板经界面往返变字面文字
    // 3. SanitizeFileNamePart 尾点残留（点空格混合尾巴洗不干净，非幂等）
    // 4. BuildNewName 把 {name}-{ext} 产出的 "clip-mp4" 误判已带扩展名，文件丢扩展名
    public class InvariantPropertyTests
    {
        private const int Seed = 20261221;

        private static double GridTime(Random rng, double max, double grid)
        {
            int steps = (int)(max / grid);
            return rng.Next(0, steps + 1) * grid;
        }

        private static List<Segment> RandomSegments(Random rng, int maxCount, double grid)
        {
            int count = rng.Next(0, maxCount + 1);
            var segs = new List<Segment>();
            for (int i = 0; i < count; i++)
            {
                double start = rng.NextDouble() < 0.5? GridTime(rng, 60, grid): GridTime(rng, 600, grid);
                double dur = rng.NextDouble() < 0.1? 0: GridTime(rng, 120, grid);
                segs.Add(new Segment(start, start + dur));
            }
            return segs;
        }

        private static double UnionMeasure(List<Segment> segs)
        {
            var points = new SortedSet<double>();
            foreach (Segment s in segs) { points.Add(s.Start); points.Add(s.End);}
            var pts = points.ToList();
            double total = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double mid = (pts[i] + pts[i + 1]) / 2;
                if (segs.Any(s => mid >= s.Start && mid <= s.End)) total += pts[i + 1] - pts[i];
            }
            return total;
        }

        [Fact]
        public void NormalizeSegments_Property_OrderedIdempotentConservesUnionDuration()
        {
            var rng = new Random(Seed);
            for (int iter = 0; iter < 5000; iter++)
            {
                List<Segment> input = RandomSegments(rng, 8, 0.5);
                var snapshot = input.Select(s => (s.Start, s.End)).ToList();
                List<Segment> output = TrimService.NormalizeSegments(input);

                for (int i = 0; i < output.Count; i++)
                {
                    Assert.True(output[i].End >= output[i].Start);
                    if (i > 0)
                    {
                        Assert.True(output[i].Start >= output[i - 1].Start);
                        // 不重叠（相接允许：相邻段不合并是用户定的规则）
                        Assert.True(output[i].Start >= output[i - 1].End);
                    }
                }
                List<Segment> again = TrimService.NormalizeSegments(output);
                Assert.Equal(output.Count, again.Count);
                for (int i = 0; i < output.Count; i++)
                {
                    Assert.Equal(output[i].Start, again[i].Start);
                    Assert.Equal(output[i].End, again[i].End);
                }
                Assert.Equal(UnionMeasure(input), output.Sum(s => s.Duration), 9);
                Assert.True(output.Count <= input.Count);
                Assert.True(input.Zip(snapshot, (s, p) => s.Start == p.Start && s.End == p.End).All(x => x));
            }
        }

        [Fact]
        public void ShiftForTrim_Property_MatchesDecimalOracleMonotoneInRange()
        {
            var rng = new Random(Seed);
            for (int iter = 0; iter < 2000; iter++)
            {
                List<Segment> segs = TrimService.NormalizeSegments(RandomSegments(rng, 5, 0.5));
                if (segs.Count == 0) continue;
                double totalDur = segs.Sum(s => s.Duration);

                var times = new List<long>();
                for (int i = 0; i < 12; i++)
                {
                    if (rng.NextDouble() < 0.3)
                    {
                        Segment s = segs[rng.Next(segs.Count)];
                        times.Add((long)Math.Round((rng.NextDouble() < 0.5? s.Start: s.End) * 1000));
                    }
                    else times.Add(rng.Next(0, 720000));
                }
                times.Sort();

                long prevOut = -1;
                foreach (long ms in times)
                {
                    string rest = "名" + ms + "*0*thumb";
                    Bookmark.Entry shifted = Bookmark.ShiftForTrim(new Bookmark.Entry(ms, rest), segs);

                    decimal cum = 0;
                    long? expected = null;
                    foreach (Segment s in segs)
                    {
                        decimal start = (decimal)s.Start, end = (decimal)s.End, tt = ms / 1000m;
                        if (tt <= end)
                        {
                            if (tt >= start) expected = (long)Math.Round((tt - start + cum) * 1000m);
                            break;
                        }
                        cum += end - start;
                    }

                    Assert.Equal(expected == null, shifted == null);
                    if (shifted!= null)
                    {
                        Assert.Equal(expected.Value, shifted.TimeMs);
                        Assert.Equal(rest, shifted.Rest);
                        Assert.InRange(shifted.TimeMs, 0, (long)Math.Round(totalDur * 1000));
                        Assert.True(shifted.TimeMs >= prevOut);
                        prevOut = shifted.TimeMs;
                    }
                }
            }
        }

        [Fact]
        public void ShiftForMerge_Property_AddsCumulativeKeepsRest()
        {
            var rng = new Random(Seed);
            for (int iter = 0; iter < 5000; iter++)
            {
                long ms = rng.Next(0, 7200000);
                double cum = rng.NextDouble() * 7200;
                Bookmark.Entry shifted = Bookmark.ShiftForMerge(new Bookmark.Entry(ms, "x*0*t"), cum);
                Assert.NotNull(shifted);
                Assert.Equal(ms + (long)Math.Round(cum * 1000.0), shifted.TimeMs);
                Assert.Equal("x*0*t", shifted.Rest);
            }
        }

        private static string RandomRest(Random rng)
        {
            string[] names = { "A", "精彩瞬间", "A-1", "名 字", "x=y", "",
                "\u0020\u0020前后空格\u0020\u0020", "\u3010标记\u3011", "a.b", "长" + new string('长', 50)};
            string name = names[rng.Next(names.Length)];
            var hex = new StringBuilder();
            for (int i = 0; i < rng.Next(0, 200); i++) hex.Append("0123456789ABCDEF"[rng.Next(16)]);
            return $"{name}*{rng.Next(0, 100)}*{hex}";
        }

        [Fact]
        public void Pbf_Property_RoundTripBadLinesAndFuzz()
        {
            var rng = new Random(Seed);
            using (var tools = new TestTools())
            {
                string pbf = Path.Combine(tools.Dir, "clip.pbf");
                for (int iter = 0; iter < 200; iter++)
                {
                    int count = rng.Next(0, 20);
                    var entries = new List<Bookmark.Entry>();
                    for (int i = 0; i < count; i++)
                    {
                        long ms = rng.NextDouble() < 0.05? -rng.Next(0, 10000): rng.Next(0, 10000000);
                        entries.Add(new Bookmark.Entry(ms, RandomRest(rng)));
                    }
                    Assert.True(Bookmark.Write(pbf, entries));
                    byte[] raw = File.ReadAllBytes(pbf);
                    Assert.Equal(0xFF, raw[0]);
                    Assert.Equal(0xFE, raw[1]);
                    Assert.False(File.Exists(pbf + ".tmp"));
                    List<Bookmark.Entry> read = Bookmark.Read(pbf);
                    Assert.Equal(entries.Count, read.Count);
                    for (int i = 0; i < entries.Count; i++)
                    {
                        Assert.Equal(entries[i].TimeMs, read[i].TimeMs);
                        Assert.Equal(entries[i].Rest, read[i].Rest);
                    }
                }

                for (int iter = 0; iter < 200; iter++)
                {
                    var lines = new List<string> { "[Bookmark]"};
                    var good = new List<(long, string)>();
                    for (int i = 0; i < rng.Next(1, 15); i++)
                    {
                        if (rng.NextDouble() < 0.5)
                        {
                            long ms = rng.Next(0, 1000000);
                            string rest = RandomRest(rng);
                            lines.Add($"{good.Count}={ms}*{rest}");
                            good.Add((ms, rest));
                        }
                        else
                        {
                            string[] bad = { "坏行", "x=123*a", "1=没有星号", "2=abc*a", "=123*a", "", "[Other]", "-1=123*a"};
                            lines.Add(bad[rng.Next(bad.Length)]);
                        }
                    }
                    string text = string.Join("\r\n", lines) + "\r\n";
                    byte[] preamble = Encoding.Unicode.GetPreamble();
                    byte[] body = Encoding.Unicode.GetBytes(text);
                    File.WriteAllBytes(pbf, preamble.Concat(body).ToArray());
                    List<Bookmark.Entry> read = Bookmark.Read(pbf);
                    Assert.Equal(good.Count, read.Count);
                    for (int i = 0; i < good.Count; i++)
                    {
                        Assert.Equal(good[i].Item1, read[i].TimeMs);
                        Assert.Equal(good[i].Item2, read[i].Rest);
                    }
                }

                for (int iter = 0; iter < 500; iter++)
                {
                    var bytes = new byte[rng.Next(0, 2000)];
                    rng.NextBytes(bytes);
                    File.WriteAllBytes(pbf, bytes);
                    Bookmark.Read(pbf); // 不抛异常即可
                }
            }
        }

        private static string RandomMarkName(Random rng)
        {
            string[] pool = { "A", "a", "A-1", "a段", "精彩", "精彩瞬间", "B", "", " ",
                "x.\u0020.", "...", "名字.", "a/b:c*d", "前 后", "\u3010A\u3011",
                "长" + new string('长', 80), "tab\t名", "dot..dot", ".\u0020.\u0020.", "END ", "\u0020\u0020START"};
            return pool[rng.Next(pool.Length)];
        }

        [Fact]
        public void GifFilterAndNaming_Property()
        {
            var rng = new Random(Seed);
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int iter = 0; iter < 5000; iter++)
            {
                string name = RandomMarkName(rng);
                string filter = RandomMarkName(rng);

                Assert.True(GifExportService.MatchesFilter(name, ""));
                Assert.True(GifExportService.MatchesFilter(name, " "));
                Assert.True(GifExportService.MatchesFilter(name, null));
                if (filter.Trim().Length > 0)
                {
                    Assert.False(GifExportService.MatchesFilter("", filter));
                    Assert.False(GifExportService.MatchesFilter(null, filter));
                    Assert.True(GifExportService.MatchesFilter(
                        "xx" + filter.Trim().ToUpperInvariant() + "yy", filter));
                    Assert.False(GifExportService.MatchesFilter(name, name + filter.Trim() + "zzz"));
                    Assert.Equal(
                        GifExportService.MatchesFilter(name, filter),
                        GifExportService.MatchesFilter(name, " " + filter + " "));
                }

                string sanitized = GifExportService.SanitizeFileNamePart(name);
                Assert.True(sanitized.IndexOfAny(invalid) < 0);
                Assert.Equal(sanitized.Trim(), sanitized);
                Assert.False(sanitized.EndsWith("."));
                Assert.Equal(sanitized, GifExportService.SanitizeFileNamePart(sanitized));

                double markSec = rng.NextDouble() * 10000;
                string fileName = GifExportService.BuildOutputFileName("03", name, markSec);
                string part = fileName.Substring(3, fileName.Length - 3 - 4);
                Assert.EndsWith(".gif", fileName);
                Assert.True(part.Length <= 60);
                Assert.True(fileName.IndexOfAny(invalid) < 0);
                Assert.False(part.EndsWith("."));
                if (GifExportService.SanitizeFileNamePart(name).Length == 0)
                {
                    Match m = Regex.Match(part, @"^(?:(\d+)-)?(\d{2})-(\d{2})$");
                    Assert.True(m.Success);
                    long back = (m.Groups[1].Success? long.Parse(m.Groups[1].Value) * 3600: 0)
                    + long.Parse(m.Groups[2].Value) * 60 + long.Parse(m.Groups[3].Value);
                    Assert.Equal((long)Math.Round(markSec), back);
                }
            }
        }

        [Theory]
        [InlineData("x.\u0020.", "x")]
        [InlineData(".\u0020.\u0020.", "")]
        [InlineData("a.\u0020.\u0020.", "a")]
        [InlineData("名字.", "名字")]
        public void SanitizeFileNamePart_Regression_TrailingDotSpaceMix(string name, string expected)
        {
            Assert.Equal(expected, GifExportService.SanitizeFileNamePart(name));
        }

        [Fact]
        public void AssignBatchPath_Property_OnlyBatchOccupancyAdvancesSuffix()
        {
            var rng = new Random(Seed);
            using (var tools = new TestTools())
            {
                for (int iter = 0; iter < 1000; iter++)
                {
                    var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string basePath = Path.Combine(tools.Dir, "03_A.gif");
                    int preAssigned = rng.Next(0, 6);
                    if (preAssigned > 0) assigned.Add(basePath);
                    for (int i = 2; i <= preAssigned; i++)
                        assigned.Add(Path.Combine(tools.Dir, $"03_A ({i}).gif"));

                    // 磁盘上即使已有同名文件，分配位置也不顺延；
                    // 是否跳过由 PlanJobs 对分到的位置判断。
                    string diskPath = Path.Combine(tools.Dir, "03_B.gif");
                    if (!File.Exists(diskPath)) File.WriteAllBytes(diskPath, new byte[] { 1 });
                    Assert.Equal(diskPath,
                        GifExportService.AssignBatchPath(diskPath,
                            new HashSet<string>(StringComparer.OrdinalIgnoreCase)));

                    string result = GifExportService.AssignBatchPath(basePath, assigned);
                    string expected = preAssigned == 0 ? basePath
                        : Path.Combine(tools.Dir, $"03_A ({preAssigned + 1}).gif");
                    Assert.Equal(expected, result);
                    Assert.Contains(result, assigned);
                }
            }
        }

        [Fact]
        public void PlanJobs_Property_DistinctCountedInGifDir()
        {
            var rng = new Random(Seed);
            using (var tools = new TestTools())
            {
                for (int iter = 0; iter < 100; iter++)
                {
                    string dir = Path.Combine(tools.Dir, "case" + iter);
                    Directory.CreateDirectory(dir);
                    int videoCount = rng.Next(1, 5);
                    var videos = new List<string>();
                    int expectedMarks = 0;
                    string filter = new[] { "", "A", "精彩", "不存在的词"}[rng.Next(4)];
                    for (int v = 0; v < videoCount; v++)
                    {
                        string video = Path.Combine(dir, $"0{v}.mp4");
                        File.WriteAllBytes(video, new byte[] { 1});
                        videos.Add(video);
                        if (rng.NextDouble() < 0.2) continue;
                        var entries = new List<Bookmark.Entry>();
                        for (int i = 0; i < rng.Next(0, 8); i++)
                        {
                            string name = RandomMarkName(rng);
                            entries.Add(new Bookmark.Entry(rng.Next(0, 3600000), name + "*0*t"));
                            if (GifExportService.MatchesFilter(name.Trim(), filter)) expectedMarks++;
                        }
                        Bookmark.Write(Path.Combine(dir, $"0{v}.pbf"), entries);
                    }
                    string gifDir = Path.Combine(dir, "gif");
                    if (rng.NextDouble() < 0.5)
                    {
                        Directory.CreateDirectory(gifDir);
                        File.WriteAllBytes(Path.Combine(gifDir, "00_A.gif"), new byte[] { 1});
                    }

                    GifExportService.GifPlan plan = GifExportService.PlanJobs(videos, filter, gifDir);
                    List<GifExportService.GifJob> jobs = plan.Jobs;
                    // 每个命中标记要么规划导出、要么因规划位置已有文件被跳过
                    Assert.Equal(expectedMarks, jobs.Count + plan.SkippedExistingCount);
                    Assert.Equal(jobs.Count,
                        jobs.Select(j => j.OutputPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                    Assert.All(jobs, j =>
                        {
                            Assert.False(File.Exists(j.OutputPath));
                            Assert.Equal(gifDir, Path.GetDirectoryName(j.OutputPath));
                        });
                }
            }
        }

        [Fact]
        public void LadderAndArgs_Property()
        {
            var rng = new Random(Seed);
            var ladder = GifExportService.Ladder;
            for (int i = 1; i < ladder.Length; i++)
            {
                Assert.True(ladder[i].Width <= ladder[i - 1].Width);
                Assert.True(ladder[i].Fps <= ladder[i - 1].Fps);
                Assert.True(ladder[i].Colors <= ladder[i - 1].Colors);
            }

            int prevIdx = -1;
            for (double dur = 0; dur <= 60; dur += 0.01)
            {
                int idx = GifExportService.StartStepIndex(dur);
                Assert.InRange(idx, 0, ladder.Length - 1);
                Assert.True(idx >= prevIdx);
                prevIdx = idx;
            }
            Assert.Equal(0, GifExportService.StartStepIndex(1.5));
            Assert.Equal(1, GifExportService.StartStepIndex(1.500001));
            Assert.Equal(2, GifExportService.StartStepIndex(4));
            Assert.Equal(7, GifExportService.StartStepIndex(8.000001));

            for (int iter = 0; iter < 2000; iter++)
            {
                double start = rng.NextDouble() * 7200;
                double dur = 0.1 + rng.NextDouble() * 30;
                GifExportService.LadderStep step = ladder[rng.Next(ladder.Length)];
                string args = GifExportService.BuildArgs(
                    @"D:\v\03.mp4", start, dur, step, @"D:\v\gif\03_A.gif");
                Assert.Contains("-threads 2", args);
                Assert.Contains("-loop 0", args);
                Assert.DoesNotContain(" -to ", args);
                Match mSs = Regex.Match(args, @"-ss ([0-9.]+)");
                Match mT = Regex.Match(args, @"-t ([0-9.]+)");
                Assert.True(mSs.Success && mT.Success);
                Assert.Equal(start, double.Parse(mSs.Groups[1].Value, CultureInfo.InvariantCulture), 6);
                Assert.Equal(dur, double.Parse(mT.Groups[1].Value, CultureInfo.InvariantCulture), 6);

                // 不变量：-t 必须在 -i 之前（输入侧），否则滤镜链会吃掉整部片子。
                int tIdx = args.IndexOf("-t ", StringComparison.Ordinal);
                int iIdx = args.IndexOf(" -i ", StringComparison.Ordinal);
                Assert.True(tIdx >= 0 && iIdx >= 0 && tIdx < iIdx);
            }
        }

        // 按脚本产出指定大小的假 ffmpeg：验 ExportOne 的超限降档逻辑，
        // 不真编码。输出路径是参数里最后一个引号串。
        private sealed class ScriptedRunner: IMediaProcessRunner
        {
            private readonly Queue<long> _sizes;
            private readonly int _exitCode;
            public int Calls;

            public ScriptedRunner(IEnumerable<long> sizes, int exitCode = 0)
            {
                _sizes = new Queue<long>(sizes);
                _exitCode = exitCode;
            }

            public MediaProcessResult Run(string fileName, string arguments, TimeSpan timeout,
                bool captureStandardOutput = true, bool captureStandardError = false,
                CancellationToken cancellationToken = default, Action<Process> processStarted = null)
            {
                // ffprobe 探测调用不算一次编码：ExportOne 会先探源宽来跳过重复档
                // （GifExportService.ProbeSourceWidth），那次调用不该计入编码档数。
                // 返回空输出=探测失败，源宽未知，走完整阶梯（与本测试的预期一致）。
                if (!string.IsNullOrEmpty(fileName)
                    && fileName.IndexOf("ffprobe", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new MediaProcessResult(0, false, false, Array.Empty<byte>(), string.Empty);
                }
                Calls++;
                if (_exitCode!= 0)
                return new MediaProcessResult(_exitCode, false, false, Array.Empty<byte>(), "fake failure");
                long size = _sizes.Count > 0? _sizes.Dequeue(): 100;
                int lastQuote = arguments.LastIndexOf('"');
                int firstQuote = arguments.LastIndexOf('"', lastQuote - 1);
                string output = arguments.Substring(firstQuote + 1, lastQuote - firstQuote - 1);
                using (var fs = new FileStream(output, FileMode.Create, FileAccess.Write))
                fs.SetLength(size);
                return new MediaProcessResult(0, false, false, Array.Empty<byte>(), string.Empty);
            }

            public Task<MediaProcessResult> RunAsync(string fileName, string arguments, TimeSpan timeout,
                bool captureStandardOutput = true, bool captureStandardError = false,
                CancellationToken cancellationToken = default, Action<Process> processStarted = null)
            => Task.FromResult(Run(fileName, arguments, timeout,
                captureStandardOutput, captureStandardError, cancellationToken, processStarted));
        }

        [Fact]
        public void ExportOne_Property_OversizeNeverLands()
        {
            var rng = new Random(Seed);
            IMediaProcessRunner saved = MediaProcessRunner.Current;
            using (var tools = new TestTools())
            {
                try
                {
                    string video = tools.WriteFile("03.mp4");
                    long over = GifExportService.MaxGifBytes + 1;
                    int rungs = GifExportService.Ladder.Length - GifExportService.StartStepIndex(3);

                    GifExportService.GifJob Job(string name) => new GifExportService.GifJob
                    {
                        VideoPath = video,
                        MarkName = "A",
                        MarkSeconds = 100,
                        OutputPath = Path.Combine(tools.Dir, "gif", name)
                    };

                    // 全档超限：跳过、不落盘、不留 tmp、试遍起始档到末档
                    var runner = new ScriptedRunner(Enumerable.Repeat(over, 50));
                    MediaProcessRunner.Current = runner;
                    GifExportService.GifJob job = Job("over.gif");
                    GifExportService.GifResult r = GifExportService.ExportOne(job, 0, 3, "ffmpeg.stub");
                    Assert.True(r.OversizeSkipped);
                    Assert.False(r.Success);
                    Assert.False(File.Exists(job.OutputPath));
                    Assert.False(File.Exists(job.OutputPath + ".tmp.gif"));
                    Assert.Equal(rungs, runner.Calls);

                    // 恰好 2MB 达标
                    MediaProcessRunner.Current = new ScriptedRunner(new[] { GifExportService.MaxGifBytes});
                    job = Job("exact.gif");
                    r = GifExportService.ExportOne(job, 0, 3, "ffmpeg.stub");
                    Assert.True(r.Success);
                    Assert.Equal(GifExportService.MaxGifBytes, r.Bytes);

                    // ffmpeg 失败：不降档重试、不落盘
                    runner = new ScriptedRunner(new long[0], exitCode: 1);
                    MediaProcessRunner.Current = runner;
                    job = Job("fail.gif");
                    r = GifExportService.ExportOne(job, 0, 3, "ffmpeg.stub");
                    Assert.False(r.Success);
                    Assert.False(r.OversizeSkipped);
                    Assert.Equal(1, runner.Calls);
                    Assert.False(File.Exists(job.OutputPath));

                    // 随机大小序列：成功当且仅当序列里出现达标值，落盘大小 = 第一个达标值
                    for (int iter = 0; iter < 500; iter++)
                    {
                        var sizes = Enumerable.Range(0, rungs)
                        .Select(_ => (long)(rng.NextDouble() * GifExportService.MaxGifBytes * 2)).ToList();
                        MediaProcessRunner.Current = new ScriptedRunner(sizes);
                        job = Job("rand.gif");
                        if (File.Exists(job.OutputPath)) File.Delete(job.OutputPath);
                        r = GifExportService.ExportOne(job, 0, 3, "ffmpeg.stub");
                        long? firstOk = sizes.Cast<long?>()
                        .FirstOrDefault(s => s.Value <= GifExportService.MaxGifBytes && s.Value > 0);
                        if (sizes[0] == 0)
                        {
                            Assert.False(r.Success);
                            Assert.False(File.Exists(job.OutputPath));
                        }
                        else if (firstOk == null)
                        {
                            Assert.True(r.OversizeSkipped);
                            Assert.False(File.Exists(job.OutputPath));
                        }
                        else
                        {
                            Assert.True(r.Success);
                            Assert.Equal(firstOk.Value, r.Bytes);
                            Assert.True(new FileInfo(job.OutputPath).Length <= GifExportService.MaxGifBytes);
                        }
                    }
                }
                finally
                {
                    MediaProcessRunner.Current = saved;
                }
            }
        }

        [Fact]
        public void Formatting_Property()
        {
            var rng = new Random(Seed);
            char[] invalid = Path.GetInvalidFileNameChars();
            var rank = new Dictionary<string, int>
            { ["8K"] = 7, ["4K"] = 6, ["QHD"] = 5, ["FHD"] = 4, ["HD"] = 3, ["SD"] = 2, ["VGA"] = 1};
            int Rank(string s) => rank.TryGetValue(s, out int v)? v: 0;

            for (int iter = 0; iter < 5000; iter++)
            {
                double sec = rng.NextDouble() * 400000 - 100;
                string formatted = TemplateTokens.FormatDuration(sec);
                Match m = Regex.Match(formatted, @"^(?:(\d+)h)?(?:(\d+)m)?(\d+)s$");
                Assert.True(m.Success);
                long back = (m.Groups[1].Success? long.Parse(m.Groups[1].Value) * 3600: 0)
                + (m.Groups[2].Success? long.Parse(m.Groups[2].Value) * 60: 0)
                + long.Parse(m.Groups[3].Value);
                Assert.Equal((long)Math.Round(Math.Max(0, sec)), back);

                int h = rng.Next(-100, 5000);
                Assert.Equal(h > 0? h + "p": "", TemplateTokens.FormatResolutionP(h));

                long bytes = (long)(rng.NextDouble() * 5e12);
                string size = Media.FormatSize(bytes);
                Match ms = Regex.Match(size, @"^(\d+(?:\.\d+)?)(B|KB|MB|GB|TB)$");
                Assert.True(ms.Success);
                double unit = new Dictionary<string, double>
                { ["B"] = 1, ["KB"] = 1024, ["MB"] = 1048576, ["GB"] = 1073741824, ["TB"] = 1099511627776.0}
                [ms.Groups[2].Value];
                double parsed = double.Parse(ms.Groups[1].Value, CultureInfo.InvariantCulture) * unit;
                Assert.True(Math.Abs(parsed - bytes) <= unit * 0.005 + 1);

                int w = rng.Next(0, 9000);
                int hh = rng.Next(0, 5000);
                string res = Media.SimplifyRes(w, hh);
                Assert.False(string.IsNullOrEmpty(res));
                Assert.True(Rank(Media.SimplifyRes(w + rng.Next(0, 4000), hh)) >= Rank(res));
                Assert.True(Rank(Media.SimplifyRes(w, hh + rng.Next(0, 2000))) >= Rank(res));

                string dirty = RandomMarkName(rng) + RandomMarkName(rng);
                string cleaned = Media.CleanName(dirty);
                Assert.True(cleaned.IndexOfAny(invalid) < 0);
                Assert.Equal(cleaned, Media.CleanName(cleaned));
                Assert.Equal(dirty.Length, cleaned.Length);
            }
        }

        [Fact]
        public void TemplateTokens_Property_RoundTripAndNormalize()
        {
            var rng = new Random(Seed);
            string[] tokens = { "{size}", "{resolutionP}", "{resolution}", "{duration}",
                "{frames}", "{fps}", "{date}", "{ext}"};
            string[] seps = { "-", "_", " ", "", "\u3010", "\u3011", "[", "]"};
            int TokenCount(string t) => tokens.Sum(tok => Regex.Matches(t, Regex.Escape(tok)).Count);

            for (int iter = 0; iter < 5000; iter++)
            {
                var sb = new StringBuilder();
                int parts = rng.Next(1, 5);
                for (int i = 0; i < parts; i++)
                {
                    if (i > 0) sb.Append(seps[rng.Next(seps.Length)]);
                    sb.Append(tokens[rng.Next(tokens.Length)]);
                }
                string template = sb.ToString();

                Assert.Equal(template,
                    TemplateTokens.ToTemplate(TemplateTokens.ToDisplay(template)));

                string normalized = TemplateTokens.NormalizeTemplate(template);
                Assert.Equal(normalized, TemplateTokens.NormalizeTemplate(normalized));
                Assert.Equal(TokenCount(template), TokenCount(normalized));
            }

            string[] labels = TemplateTokens.GetFieldLabels();
            for (int iter = 0; iter < 2000; iter++)
            {
                string display = rng.NextDouble() < 0.2? "":
                string.Join("-", Enumerable.Range(0, rng.Next(1, 4))
                    .Select(_ => labels[rng.Next(labels.Length)]))
                + new[] { "", "-", "_", " ", "---"}[rng.Next(5)];
                string label = labels[rng.Next(labels.Length)];
                string result = TemplateTokens.InsertField(display, label);
                Assert.EndsWith(label, result);
                Assert.DoesNotContain("--", result);
                Assert.False(result.StartsWith("-"));
            }
        }

        [Theory]
        [InlineData("{size}{duration}", "{size}-{duration}")]
        [InlineData("{size}{duration}{frames}", "{size}-{duration}-{frames}")]
        [InlineData("{resolutionP}{duration} {duration}{resolution}",
            "{resolutionP}-{duration} {duration}-{resolution}")]
        public void NormalizeTemplate_Regression_AdjacentTokensNotDeleted(string template, string expected)
        {
            Assert.Equal(expected, TemplateTokens.NormalizeTemplate(template));
        }

        [Fact]
        public void ToTemplate_Regression_ExtTokenRoundTrips()
        {
            Assert.Equal("{ext}", TemplateTokens.ToTemplate(TemplateTokens.ToDisplay("{ext}")));
            Assert.Equal("{name}.{ext}",
                TemplateTokens.ToTemplate(TemplateTokens.ToDisplay("{name}.{ext}")));
        }

        [Fact]
        public void BuildNewName_Property_IdempotentKeepsExtension()
        {
            var rng = new Random(Seed);
            char[] invalid = Path.GetInvalidFileNameChars();
            string[] templates =
            {
                "{size}-{resolutionP}-{duration}",
                "{size}",
                "{duration}-{size}",
                "{name}\u3010{size}\u3011",
                "{name}-{ext}",
                "{ext}-{name}",
                "前缀-{size}-后缀",
                "{frames}-{fps}-{date}",
            };
            string[] stems = { "03", "我的视频", "clip\u3010旧标记\u3011", "a[01]",
                "x\u3010A\u3011y\u3010B\u3011", "尾巴…", "\u3010只有标记\u3011", "normal name"};

            using (var tools = new TestTools())
            {
                for (int iter = 0; iter < 200; iter++)
                {
                    string dir = Path.Combine(tools.Dir, "case" + iter);
                    Directory.CreateDirectory(dir);
                    string stem = stems[rng.Next(stems.Length)];
                    string template = templates[rng.Next(templates.Length)];
                    string file = Path.Combine(dir, stem + ".mp4");
                    var content = new byte[rng.Next(0, 5000)];
                    rng.NextBytes(content);
                    File.WriteAllBytes(file, content);

                    string newName = MediaNaming.BuildNewName(
                        file, template, out string skipMsg, "/nonexistent/ffprobe.exe");
                    if (newName == null)
                    {
                        Assert.False(string.IsNullOrEmpty(skipMsg));
                        continue;
                    }
                    Assert.EndsWith(".mp4", newName, StringComparison.OrdinalIgnoreCase);
                    Assert.True(newName.IndexOfAny(invalid) < 0);
                    if (!template.Contains("{name}"))
                    {
                        int groups = Regex.Matches(newName, "\u3010[^\u3011]*\u3011").Count;
                        Assert.True(groups <= 1);
                    }

                    // 对自己的产出再跑（同大小内容）：无 {name} 模板必须幂等，
                    // 不然每点一次「开始处理」名字就多累积一组元数据。
                    string dir2 = Path.Combine(tools.Dir, "case" + iter + "b");
                    Directory.CreateDirectory(dir2);
                    string file2 = Path.Combine(dir2, newName);
                    File.WriteAllBytes(file2, content);
                    string again = MediaNaming.BuildNewName(
                        file2, template, out _, "/nonexistent/ffprobe.exe");
                    if (!template.Contains("{name}"))
                    Assert.True(again == null || again == newName);
                }
            }
        }

        [Fact]
        public void BuildNewName_Regression_NameDashExtKeepsExtension()
        {
            using (var tools = new TestTools())
            {
                string file = tools.WriteFile("clip.mp4");
                string newName = MediaNaming.BuildNewName(
                    file, "{name}-{ext}", out _, "/nonexistent/ffprobe.exe");
                Assert.Equal("clip-mp4.mp4", newName);

                string dotted = MediaNaming.BuildNewName(
                    file, "{name}.{ext}", out string skipMsg, "/nonexistent/ffprobe.exe");
                Assert.True(dotted == null || dotted == "clip.mp4");
            }
        }
    }
}
