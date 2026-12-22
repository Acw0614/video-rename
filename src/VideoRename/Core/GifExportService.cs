using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Collections.Concurrent;

namespace VideoRename
{
    /// <summary>
    /// 按 PotPlayer 书签（.pbf）标记批量导出 GIF。
    ///
    /// 每个标记一个 GIF：标记点前 before 秒到后 after 秒（默认 0/3）。
    /// 尺寸原则（用户定）：2MB 上限内能大则大 —— 从大档往下试，
    /// 第一个不超 2MB 的档位就是结果；最低档仍超限则跳过并回报，不产出超限文件。
    /// 一次导出的全部 GIF 落同一个输出文件夹（默认第一个视频同目录的 gif
    /// 子文件夹，弹窗里可改、只对本次有效），命名 视频名_标记名.gif。
    /// 规划时先按本批同名顺序占位（基础名、(2)、(3)…），占到的文件若已在
    /// 磁盘上则跳过该标记，不再顺延生成新序号；这样重复导出不会攒出一堆
    /// (2) 文件，跨文件夹同名视频撞名也永不覆盖。
    /// 筛选按标记名称包含匹配（忽略大小写），筛选词为空 = 全部标记。
    /// </summary>
    public static class GifExportService
    {
        public const long MaxGifBytes = 2L * 1024 * 1024;

        // 单次 ffmpeg 编码超时：3 秒 GIF 正常一两秒编完，长时长 + 大档重试也够用。
        private static readonly TimeSpan EncodeTimeout = TimeSpan.FromMinutes(3);

        public sealed class GifJob
        {
            public string VideoPath;
            public string MarkName;
            public double MarkSeconds;
            public string OutputPath;
        }

        public sealed class GifPlan
        {
            public List<GifJob> Jobs = new List<GifJob>();
            // 规划位置上已有文件而跳过的标记数（重复导出时通常就是这一批）。
            public int SkippedExistingCount;
        }

        public sealed class GifResult
        {
            public bool Success;
            // 降到最低档仍超 2MB 而跳过（与真失败区分，汇总时分开报）。
            public bool OversizeSkipped;
            // 规划后文件才出现等竞态下，落盘前发现已存在而跳过。
            public bool ExistingSkipped;
            public string Error;
            public long Bytes;
            public int Width;
            public int Fps;
        }

        internal struct LadderStep
        {
            public int Width;
            public int Fps;
            public int Colors;
            public LadderStep(int width, int fps, int colors) { Width = width; Fps = fps; Colors = colors; }
        }

        // 降档阶梯，从大到小。第一档不一定是起点：按时长挑起始档（见 StartStepIndex），
        // 免得长时长 GIF 在大档上白编好几次。宽度优先保，帧率和颜色数随后让步。
        internal static readonly LadderStep[] Ladder =
        {
            new LadderStep(960, 15, 256),
            new LadderStep(720, 15, 256),
            new LadderStep(720, 12, 256),
            new LadderStep(640, 12, 256),
            new LadderStep(560, 12, 256),
            new LadderStep(480, 12, 256),
            new LadderStep(480, 10, 192),
            new LadderStep(400, 10, 192),
            new LadderStep(360, 8, 128),
            new LadderStep(320, 8, 128),
            new LadderStep(320, 6, 96),
            new LadderStep(256, 6, 64),
            new LadderStep(200, 5, 64),
        };

        /// <summary>按 GIF 时长挑起始档：2MB 内能大则大，起步档尽量高；
        /// 越长越不可能在大档装进 2MB，起步档相应放低，免得白编太多次。</summary>
        internal static int StartStepIndex(double durationSeconds)
        {
            if (durationSeconds <= 1.5) return 0;  // 960/15
            if (durationSeconds <= 2.5) return 1;  // 720/15
            if (durationSeconds <= 4) return 2;    // 720/12
            if (durationSeconds <= 8) return 4;    // 560/12
            return 7;                              // 400/10
        }

        /// <summary>
        /// 从起始档往下真正要试的档位序号，跳过「有效参数与上一档完全相同」的档。
        /// scale 是 min(档宽, 原宽) 只缩不放大：源宽 480 时 720/640/560/480 四档
        /// 有效宽都是 480、帧率颜色又相同，编出来逐字节一样（实测 md5 相同、
        /// 每档白编约 0.95 秒）。源宽未知（0）时不跳，保持原阶梯。
        /// </summary>
        internal static List<int> EffectiveStepIndexes(int startIndex, int sourceWidth)
        {
            var result = new List<int>();
            int prevWidth = -1, prevFps = -1, prevColors = -1;
            for (int i = Math.Max(0, startIndex); i < Ladder.Length; i++)
            {
                LadderStep step = Ladder[i];
                int effWidth = sourceWidth > 0 ? Math.Min(step.Width, sourceWidth) : step.Width;
                if (effWidth == prevWidth && step.Fps == prevFps && step.Colors == prevColors)
                    continue;
                result.Add(i);
                prevWidth = effWidth;
                prevFps = step.Fps;
                prevColors = step.Colors;
            }
            return result;
        }

        // 源宽缓存：同一视频多个标记只探一次。键带文件长度+修改时间，
        // 文件被替换后不吃旧值。探不到记 0（不跳档，走原阶梯）。
        private static readonly ConcurrentDictionary<string, int> SourceWidthCache =
            new ConcurrentDictionary<string, int>();

        private static int ProbeSourceWidth(string videoPath)
        {
            try
            {
                var info = new FileInfo(videoPath);
                string key = videoPath + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                return SourceWidthCache.GetOrAdd(key, _ =>
                {
                    MergeProbe.Report report = MergeProbe.Probe(
                        new List<string> { videoPath }, Media.FindTool("ffprobe.exe"));
                    return report.Probed && report.Inputs.Count > 0
                        ? report.Inputs[0].Width
                        : 0;
                });
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>标记名称是否命中筛选词：筛选为空全中；否则包含匹配、忽略大小写。</summary>
        public static bool MatchesFilter(string markName, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            if (string.IsNullOrEmpty(markName)) return false;
            return markName.IndexOf(filter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 默认输出文件夹：清单里第一个视频同目录的 gif 子文件夹。
        /// 清单为空或全是空路径时返回 null。
        /// </summary>
        public static string DefaultOutputDir(IEnumerable<string> videoPaths)
        {
            if (videoPaths == null) return null;
            foreach (string video in videoPaths)
            {
                if (string.IsNullOrWhiteSpace(video)) continue;
                string dir = Path.GetDirectoryName(video);
                return Path.Combine(dir ?? string.Empty, "gif");
            }
            return null;
        }

        /// <summary>
        /// 规划一批导出任务：逐个视频找同名 .pbf、读标记、按名称筛选、
        /// 定输出路径（全部落 outputDir 这一个文件夹；outputDir 为空时用
        /// DefaultOutputDir 推导）。不创建文件夹、不写文件，弹窗里数个数
        /// 和真正导出共用同一份规划，数出来的就是将要生成的。
        /// </summary>
        public static GifPlan PlanJobs(IEnumerable<string> videoPaths, string filter, string outputDir)
        {
            var plan = new GifPlan();
            // assigned 记录本批每个标记占到的规划位置，包括因磁盘已存在被跳过的：
            // 同名双标记依次占基础名与 (2)，重跑时两处都有文件，于是两个都跳过；
            // 若只有基础名已有，第二个仍按自己的 (2) 位置判断，不被第一个带偏。
            // 全部落一个文件夹后，跨文件夹同名视频同名标记也走同一套占位。
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (videoPaths == null) return plan;
            // 推导默认输出目录要先看第一个视频，清单物化一份免得枚举两遍。
            var videos = videoPaths as IList<string> ?? new List<string>(videoPaths);
            string outDir = string.IsNullOrWhiteSpace(outputDir)
                ? DefaultOutputDir(videos)
                : outputDir;
            if (outDir == null) return plan;

            foreach (string video in videos)
            {
                if (string.IsNullOrWhiteSpace(video)) continue;
                string pbf = Bookmark.FindForVideo(video);
                if (pbf == null) continue;

                string stem = Path.GetFileNameWithoutExtension(video);

                foreach (Bookmark.Entry entry in Bookmark.Read(pbf))
                {
                    string name = entry.Name;
                    if (!MatchesFilter(name, filter)) continue;
                    double markSeconds = entry.TimeMs / 1000.0;
                    string output = Path.Combine(outDir, BuildOutputFileName(stem, name, markSeconds));
                    output = AssignBatchPath(output, assigned);
                    if (File.Exists(output) || Directory.Exists(output))
                    {
                        plan.SkippedExistingCount++;
                        continue;
                    }
                    plan.Jobs.Add(new GifJob
                    {
                        VideoPath = video,
                        MarkName = name,
                        MarkSeconds = markSeconds,
                        OutputPath = output
                    });
                }
            }
            return plan;
        }

        /// <summary>输出文件名：视频名_标记名.gif；标记没起名时用时间戳（分-秒）占位。</summary>
        internal static string BuildOutputFileName(string videoStem, string markName, double markSeconds)
        {
            string part = SanitizeFileNamePart(markName);
            if (part.Length == 0)
            {
                int total = Math.Max(0, (int)Math.Round(markSeconds));
                part = total >= 3600
                    ? string.Format(CultureInfo.InvariantCulture, "{0}-{1:00}-{2:00}", total / 3600, total / 60 % 60, total % 60)
                    : string.Format(CultureInfo.InvariantCulture, "{0:00}-{1:00}", total / 60, total % 60);
            }
            if (part.Length > 60) part = part.Substring(0, 60).TrimEnd('.', ' ', '\t');
            return videoStem + "_" + part + ".gif";
        }

        /// <summary>把标记名洗成能进文件名的样子：非法字符换下划线，去掉首尾空格和点。</summary>
        internal static string SanitizeFileNamePart(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = name.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
            // 尾部的点和空格要成串去掉：只 TrimEnd('.') 再 Trim，
            // "x. ." 会剩 "x."（尾点残留，且再洗一次结果又变）。
            return new string(chars).Trim().TrimEnd('.', ' ', '\t');
        }

        /// <summary>
        /// 给本批标记分配规划位置：只看本批已占位置，同名依次加 " (2)"、" (3)"…。
        /// 磁盘上是否已有文件不在这里顺延，由 PlanJobs 对分到的位置做跳过判断。
        /// </summary>
        internal static string AssignBatchPath(string path, HashSet<string> assigned)
        {
            if (assigned.Add(path)) return path;
            string dir = Path.GetDirectoryName(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 2; ; i++)
            {
                string candidate = Path.Combine(dir ?? string.Empty, stem + " (" + i + ")" + ext);
                if (assigned.Add(candidate)) return candidate;
            }
        }

        /// <summary>
        /// 导出一个标记的 GIF。从起始档往下试，第一个不超 2MB 的落盘；
        /// ffmpeg 硬失败（源坏、标记超出时长等）直接回报，不降档重试。
        /// </summary>
        public static GifResult ExportOne(GifJob job, double beforeSeconds, double afterSeconds, string ffmpegOverride = null)
        {
            var result = new GifResult();
            if (job == null || string.IsNullOrWhiteSpace(job.VideoPath) || !File.Exists(job.VideoPath))
            {
                result.Error = "源视频不存在";
                return result;
            }

            if (File.Exists(job.OutputPath) || Directory.Exists(job.OutputPath))
            {
                result.ExistingSkipped = true;
                result.Error = "GIF 已存在，已跳过";
                return result;
            }

            string ffmpeg = ffmpegOverride ?? Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                result.Error = "找不到 ffmpeg.exe";
                return result;
            }

            double start = Math.Max(0, job.MarkSeconds - Math.Max(0, beforeSeconds));
            double duration = job.MarkSeconds + Math.Max(0, afterSeconds) - start;
            if (duration < 0.1)
            {
                result.Error = "GIF 时长太短（标记点前后秒数之和至少 0.1 秒）";
                return result;
            }

            string outDir = Path.GetDirectoryName(job.OutputPath);
            try { Directory.CreateDirectory(outDir); }
            catch (Exception ex)
            {
                result.Error = "无法创建输出文件夹：" + ex.Message;
                return result;
            }

            // 先编到同目录临时文件，达标再改名落盘：失败/超限不留半成品，
            // 也不会把已有的同名 GIF 冲掉。
            // 临时名带随机后缀：固定名会把用户恰好同名的文件（如 x.gif.tmp.gif）
            // 覆盖掉再删掉，违反永不覆盖已有文件的规矩。
            string tmp = BuildTmpPath(job.OutputPath);
            try
            {
                foreach (int i in EffectiveStepIndexes(StartStepIndex(duration), ProbeSourceWidth(job.VideoPath)))
                {
                    LadderStep step = Ladder[i];
                    string args = BuildArgs(job.VideoPath, start, duration, step, tmp);
                    MediaProcessResult run = MediaProcessRunner.Run(
                        ffmpeg, args, EncodeTimeout,
                        captureStandardOutput: false, captureStandardError: true);

                    if (run.TimedOut) { result.Error = "导出超时"; return result; }
                    if (run.Canceled) { result.Error = "导出已取消"; return result; }
                    if (run.ExitCode != 0)
                    {
                        result.Error = string.IsNullOrWhiteSpace(run.StandardError)
                            ? "ffmpeg 导出 GIF 失败"
                            : ErrorMessages.Friendly(run.StandardError);
                        return result;
                    }
                    if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0)
                    {
                        result.Error = "未生成 GIF（标记点可能超出视频时长）";
                        return result;
                    }

                    long bytes = new FileInfo(tmp).Length;
                    if (bytes <= MaxGifBytes)
                    {
                        // 规划之后、编码期间若同名文件出现，宁可跳过也不覆盖。
                        if (File.Exists(job.OutputPath) || Directory.Exists(job.OutputPath))
                        {
                            result.ExistingSkipped = true;
                            result.Error = "GIF 已存在，已跳过";
                            return result;
                        }
                        File.Move(tmp, job.OutputPath, overwrite: false);
                        result.Success = true;
                        result.Bytes = bytes;
                        result.Width = step.Width;
                        result.Fps = step.Fps;
                        Logger.Info($"GIF 已导出：{job.OutputPath}（{bytes / 1024}KB，档 {step.Width}w/{step.Fps}fps）");
                        return result;
                    }
                    // 超限：删临时文件，降一档再试。
                    TryDelete(tmp);
                }

                result.OversizeSkipped = true;
                result.Error = "降到最低档仍超过 2MB，已跳过";
                return result;
            }
            catch (Exception ex)
            {
                result.Error = "导出 GIF 失败：" + ex.Message;
                return result;
            }
            finally
            {
                TryDelete(tmp);
            }
        }

        /// <summary>
        /// ffmpeg GIF 参数：两遍调色板（palettegen/paletteuse）画质最好。
        /// scale 用 min(档宽, 原宽) 保证只缩不放大；-ss 在 -i 前快速定位、
        /// 重编码时 ffmpeg 会精确丢帧到起点；-t 管时长，绝不用 -to（同剪辑规则）。
        /// -threads 2 必须加：默认帧线程解码会缓冲大量全分辨率帧，4K 源实测
        /// 单个 ffmpeg 吃 1.9GB 内存，限 2 线程降到 0.27GB 且速度不变；
        /// 批量并行时不加这个限制会把机器内存吃爆、整机卡顿换页。
        ///
        /// ⚠️ -t 必须在 -i 之前（输入侧）：放在输出侧只截断输出、不限制解码量，
        /// ffmpeg 会把 -ss 之后的整部片子喂进调色板链。实测 AV1 源（2560x1440
        /// libaom-av1）导出 3 秒 GIF：输出侧 -t 要 273 秒，输入侧 -t 只要 2.9 秒，
        /// 慢约 94 倍；而且慢到会撞上 3 分钟超时，整批导出直接失败。
        /// 两种写法产出的 GIF 帧数一致（12fps×3s=36 帧、时长 3.000s）。
        /// </summary>
        internal static string BuildArgs(string video, double start, double duration, LadderStep step, string outputPath)
        {
            string s = start.ToString("F6", CultureInfo.InvariantCulture);
            string d = duration.ToString("F6", CultureInfo.InvariantCulture);
            string filter = string.Format(CultureInfo.InvariantCulture,
                "[0:v]fps={0},scale='min({1},iw)':-2:flags=lanczos,split[a][b];" +
                "[a]palettegen=max_colors={2}:stats_mode=diff[p];" +
                "[b][p]paletteuse=dither=bayer:bayer_scale=5",
                step.Fps, step.Width, step.Colors);
            return string.Format(CultureInfo.InvariantCulture,
                "-hide_banner -loglevel error -y -threads 2 -ss {0} -t {2} -i \"{1}\" -filter_complex \"{3}\" -loop 0 \"{4}\"",
                s, video, d, filter, outputPath);
        }

        internal static string BuildTmpPath(string outputPath)
        {
            return outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp.gif";
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
