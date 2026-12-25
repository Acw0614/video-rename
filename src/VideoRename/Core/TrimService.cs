using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace VideoRename
{
    /// <summary>
    /// 无损剪辑（流复制、不重编码）与多视频整段拼接。
    ///
    /// 切段命令沿用实测验证过的无损剪切脚本（trim.ps1）的规则：
    ///   - -ss 传精确时间戳（F6），-t 传时长 —— 绝不用 -to：
    ///     输入端 -ss 之下 -to 从 seek 后的流起点算起，会切出远长于请求的结果；
    ///   - 段起点先吸附到其之前最近的关键帧再传给 ffmpeg：-c copy 只能从
    ///     关键帧切，请求起点在 GOP 中间时 ffmpeg 本来就会回退到关键帧、
    ///     产物多带一段段头；吸附只是把账算到实际切点上，产物逐字节不变，
    ///     但书签平移与多段累计从此与画面对齐（2026-12-25 书签慢 5 秒的根因）。
    ///
    /// 多段与多视频的合并：先探测各输入参数，一致就走 concat 解复用器 + -c copy
    /// （流复制即无损）；不一致就退回 concat filter 重编码（能出正确结果，只是慢）。
    /// 临时文件全部落在「视频所在目录」（同盘，避免跨盘退化成整文件复制），
    /// 操作结束（含失败）一律清理。
    /// </summary>
    public static class TrimService
    {
        public sealed class TrimResult
        {
            public bool Success;
            public string Error;
            /// <summary>本次合并因参数不一致走了重编码（不是无损流复制）。</summary>
            public bool ReEncoded;
            /// <summary>参数差异的短描述（写状态栏用），如「分辨率/帧率不一致」。</summary>
            public string Note = string.Empty;
            /// <summary>
            /// 实际切出的段（起点已吸附到关键帧，多段时带各段实际时长）。
            /// 书签平移必须用这个，不能用用户请求的段——两者差最多一个 GOP。
            /// </summary>
            public List<Segment> ActualSegments;
        }

        // 流复制远快于重编码，超时给足但不必像封面写入那么长。
        private static readonly TimeSpan TrimTimeout = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan MergeTimeout = TimeSpan.FromMinutes(30);


        /// <summary>段规范化：按时间排序，重叠或相接的段合并（避免拼接时重复搬运一段画面）。</summary>
        public static List<Segment> NormalizeSegments(List<Segment> segments)
        {
            var sorted = new List<Segment>(segments ?? new List<Segment>());
            sorted.Sort((a, b) => a.Start.CompareTo(b.Start));

            var result = new List<Segment>();
            foreach (Segment seg in sorted)
            {
                if (result.Count > 0 && seg.Start < result[result.Count - 1].End)
                {
                    // 真正重叠才合并（起点 < 上一段终点），终点取两者最大。
                    // 首尾相接（起点 == 上一段终点）不合并——不然列表里两段变一段，
                    // 看着就像后加的段覆盖了前一段。
                    Segment last = result[result.Count - 1];
                    if (seg.End > last.End) last.End = seg.End;
                }
                else
                {
                    result.Add(new Segment(seg.Start, seg.End));
                }
            }
            return result;
        }

        /// <summary>
        /// 单视频多段剪辑：逐段流复制切出，再 concat 无损合并为一个文件。
        /// 只有一段时直接切到输出，省一次 concat（少一次 ffmpeg + 一次中间文件往返）；
        /// 多段并行切（各段是独立的 ffmpeg 流复制，写不同的临时文件，互不干扰）。
        /// 这里再做一次规范化作为防御。成功后调用方（MainForm）接着做书签跟随（见 SyncTrimBookmarks）。
        /// </summary>
        public static TrimResult CutAndConcat(string video, List<Segment> segments, string outputPath, string ffmpegOverride = null, string ffprobeOverride = null)
        {
            var result = new TrimResult();
            if (string.IsNullOrWhiteSpace(video) || !File.Exists(video))
            {
                result.Error = "源视频不存在";
                return result;
            }
            var normalized = NormalizeSegments(segments);
            if (normalized.Count == 0)
            {
                result.Error = "没有可剪辑的段";
                return result;
            }

            string ffmpeg = ffmpegOverride ?? Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                result.Error = "找不到 ffmpeg.exe";
                return result;
            }

            // 段起点吸附到关键帧（探不到 ffprobe / 关键帧时原样切，退回旧行为：
            // 产物不变，只是书签基准仍按请求起点）。吸附后的段随结果带回给书签平移。
            string ffprobe = ffprobeOverride ?? Media.FindTool("ffprobe.exe");
            if (ffprobe != null)
                SnapSegmentStarts(ffprobe, video, normalized);
            result.ActualSegments = normalized;

            string videoDir = Path.GetDirectoryName(video);
            string ext = Path.GetExtension(video).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".mp4";
            string tmpPrefix = $"vc_trim_{Guid.NewGuid():N}";
            string listPath = null;

            // 清掉上次崩溃留下的同类临时文件，避免越积越多
            CleanStaleTrimFiles(videoDir);

            try
            {
                // 1. 逐段切出到同目录临时文件；只有一段时直接切到输出，省一次 concat。
                //    多段并行：各段是独立的 ffmpeg 流复制，临时文件名各不相同，互不干扰。
                bool singleSegment = normalized.Count == 1;
                var tmpFiles = new string[normalized.Count];
                string cutError = null;
                object cutErrorLock = new object();
                Parallel.For(0, normalized.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
                {
                    Segment seg = normalized[i];
                    string tmp = singleSegment ? outputPath : Path.Combine(videoDir, $"{tmpPrefix}_{i}{ext}");
                    if (!CutSegmentToFile(ffmpeg, video, seg, tmp, ext, out string err))
                    {
                        lock (cutErrorLock)
                        {
                            if (cutError == null) cutError = $"第 {i + 1} 段剪切失败：{err}";
                        }
                        if (singleSegment) TryDelete(tmp); // 失败别留半截产物
                        return;
                    }
                    tmpFiles[i] = tmp;
                    Logger.Info($"无损剪辑：第 {i + 1} 段切出完成 {seg.Start:F6}s - {seg.End:F6}s -> {Path.GetFileName(tmp)}");
                });
                if (cutError != null)
                {
                    result.Error = cutError;
                    return result;
                }
                if (singleSegment)
                {
                    result.Success = true;
                    return result;
                }

                // 各临时段的实际时长记回段上：concat 按文件时长偏移下一段，
                // 书签累计要用这个数，源时长会差一个容器偏移（每段约 0.1 秒）。
                if (ffprobe != null)
                {
                    for (int i = 0; i < tmpFiles.Length; i++)
                    {
                        double? actual = MediaMetadata.ReadDurationSeconds(ffprobe, tmpFiles[i]);
                        if (actual.HasValue && actual.Value > 0)
                            normalized[i].OutputDuration = actual.Value;
                    }
                }

                // 2. concat 合并。list 写到系统临时目录、条目用绝对路径：
                //    ffmpeg 把 list 路径当 URL 解析，目录名含 # 时路径在 # 处
                //    被截断（2026-12-25 实测），list 放用户目录必中招。
                listPath = WriteConcatList(tmpFiles);

                string concatArgs = BuildConcatArgs(listPath, ext, outputPath);

                MediaProcessResult run = MediaProcessRunner.Run(
                    ffmpeg, concatArgs, MergeTimeout,
                    captureStandardOutput: false, captureStandardError: true);
                Logger.Info($"无损剪辑：concat 合并 exit={run.ExitCode} timedOut={run.TimedOut} stderr={run.StandardError}");
                if (run.TimedOut)
                {
                    result.Error = "合并超时";
                    TryDelete(outputPath); // 半成品不留（与 MergeVideos 同规矩）
                    return result;
                }
                if (run.Canceled)
                {
                    result.Error = "合并已取消";
                    TryDelete(outputPath);
                    return result;
                }
                if (run.ExitCode != 0)
                {
                    TryDelete(outputPath);
                    result.Error = string.IsNullOrWhiteSpace(run.StandardError)
                        ? "合并失败"
                        : "合并失败: " + ErrorMessages.Friendly(run.StandardError);
                    return result;
                }
                if (!File.Exists(outputPath))
                {
                    result.Error = "合并后未生成输出文件";
                    return result;
                }

                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = "异常: " + ex.Message;
                return result;
            }
            finally
            {
                foreach (string tmp in tmpFilesSafe(videoDir, tmpPrefix))
                    TryDelete(tmp);
                if (listPath != null) TryDelete(listPath);
            }
        }

        /// <summary>
        /// 多视频整段拼接。两条路：
        ///   1. 参数一致 → concat 解复用器 + -c copy（无损、快）；
        ///   2. 参数不一致（分辨率/帧率/编码/音轨格式不同）→ concat filter 重编码，
        ///      统一到第一个视频的分辨率与帧率后再拼（慢，但结果正确）。
        ///
        /// 为什么要探测：流复制只是把码流首尾相接，不重算时间戳。各段帧长不同
        /// （1/30s vs 1/60s）时时间戳刻度对不上，写 mp4 trailer 时索引失败，ffmpeg 报
        /// 「Error writing trailer: Invalid data found when processing input」——
        /// 看着像"文件损坏"，实际是参数不一致。
        /// 探测不出来（没有 ffprobe / 文件读不了）时先试流复制，失败再如实回报 ffmpeg 原话。
        /// </summary>
        public static TrimResult MergeVideos(List<string> videos, string outputPath, string ffmpegOverride = null)
        {
            var result = new TrimResult();
            if (videos == null || videos.Count == 0)
            {
                result.Error = "没有要合并的视频";
                return result;
            }
            foreach (string v in videos)
            {
                if (string.IsNullOrWhiteSpace(v) || !File.Exists(v))
                {
                    result.Error = "有输入文件不存在，已取消合并";
                    return result;
                }
            }

            string ffmpeg = ffmpegOverride ?? Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                result.Error = "找不到 ffmpeg.exe";
                return result;
            }

            // 参数探测（决定走无损还是重编码）。探测不了就按老路走流复制。
            MergeProbe.Report probe = MergeProbe.Probe(videos, Media.FindTool("ffprobe.exe"));
            bool reencode = probe.Probed && !probe.SameParameters;

            string listPath = null;
            try
            {
                string args;
                if (reencode)
                {
                    args = BuildReencodeMergeArgs(probe, outputPath);
                    result.ReEncoded = true;
                    result.Note = probe.Summary;
                    Logger.Info($"无损剪辑：拼接参数不一致（{probe.Summary}），改走重编码拼接");
                    Logger.Info($"无损剪辑：拼接差异明细 {probe.Difference}");
                }
                else
                {
                    listPath = WriteConcatList(videos);
                    args = BuildConcatArgs(listPath, Path.GetExtension(outputPath).ToLowerInvariant(), outputPath);
                }

                MediaProcessResult run = MediaProcessRunner.Run(
                    ffmpeg, args, MergeTimeout,
                    captureStandardOutput: false, captureStandardError: true);
                Logger.Info($"无损剪辑：整段拼接 exit={run.ExitCode} timedOut={run.TimedOut} stderr={run.StandardError}");
                if (run.TimedOut)
                {
                    result.Error = "拼接超时";
                    TryDelete(outputPath);
                    return result;
                }
                if (run.Canceled)
                {
                    result.Error = "拼接已取消";
                    TryDelete(outputPath);
                    return result;
                }
                if (run.ExitCode != 0)
                {
                    // 半成品不留：失败的合并会留下一个坏文件（音轨乱码/索引错误），
                    // 用户看到「文件已生成」却打不开，比直接失败更难查。
                    TryDelete(outputPath);
                    string stderr = run.StandardError ?? string.Empty;
                    result.Error = BuildMergeErrorMessage(stderr, reencode, probe);
                    return result;
                }
                if (!File.Exists(outputPath))
                {
                    result.Error = "拼接后未生成输出文件";
                    return result;
                }

                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                TryDelete(outputPath);
                result.Error = "异常: " + ex.Message;
                return result;
            }
            finally
            {
                if (listPath != null) TryDelete(listPath);
            }
        }

        /// <summary>拼接失败的文案：先说清真因（参数不一致），别让用户去怀疑文件损坏。</summary>
        private static string BuildMergeErrorMessage(string stderr, bool reencode, MergeProbe.Report probe)
        {
            if (string.IsNullOrWhiteSpace(stderr))
                return reencode
                    ? "拼接失败：重编码时出错"
                    : "拼接失败（各视频编码参数可能不一致）";

            // 「moov atom not found」= 输入根本解析不了（文件损坏、下载不完整、
            // 扩展名与实际格式不符），这个才是真的文件问题。
            if (stderr.IndexOf("moov atom not found", StringComparison.OrdinalIgnoreCase) >= 0)
                return "拼接失败：有输入文件损坏或不是有效视频，请逐个播放检查";

            // 「Invalid data found when processing input」在拼接场景里是「时间戳刻度对不上」
            // （各段帧长不同），不是文件损坏——不能按通用映射说成「格式无法识别」。
            bool invalidData = stderr.IndexOf("Invalid data", StringComparison.OrdinalIgnoreCase) >= 0;

            if (probe.Probed && !probe.SameParameters)
                return "拼接失败：" + probe.Summary + "，无法拼成一条" +
                    (invalidData ? "（各段帧长不同，时间戳对不齐）" : "");

            if (invalidData)
                return "拼接失败：各视频的编码参数不一致，无法无损拼成一条" +
                    "（分辨率/帧率/音轨格式不同就会这样）";

            return "拼接失败: " + ErrorMessages.Friendly(stderr);
        }

        /// <summary>
        /// 参数不一致时的重编码拼接命令：concat filter 把各路统一到第一个视频的
        /// 分辨率与帧率后再拼。音轨用 aformat 统一成 44100Hz 立体声；
        /// 没有音轨的输入用 anullsrc 补一段等长静音（否则 concat filter 音视频条数对不上）。
        /// 视频流用绝对索引 [i:index] 取主流——[i:v:0] 在带封面流的文件上会选到封面。
        /// </summary>
        internal static string BuildReencodeMergeArgs(MergeProbe.Report probe, string outputPath)
        {
            var args = new StringBuilder();
            args.Append("-hide_banner -loglevel error -y");

            var inputs = probe.Inputs;
            for (int i = 0; i < inputs.Count; i++)
            {
                args.Append(" -i \"").Append(inputs[i].Path).Append('"');
            }
            // 没有音轨的输入要补静音源，lavfi 输入排在所有文件输入之后。
            int lavfiBase = inputs.Count;
            foreach (MergeProbe.InputSpec spec in inputs)
            {
                if (spec.HasAudio) continue;
                // 时长兜底：-t 0 的 anullsrc 会让 concat filter 挂死（实测），
                // 探测层已拦无音轨无时长，这里再钳一层防手工构造的 Report。
                args.Append(" -f lavfi -t ")
                    .Append(Math.Max(spec.Duration, 0.1).ToString("F3", CultureInfo.InvariantCulture))
                    .Append(" -i anullsrc=r=44100:cl=stereo");
            }

            MergeProbe.InputSpec reference = probe.Reference;
            int width = reference != null && reference.Width > 0 ? reference.Width : 1280;
            int height = reference != null && reference.Height > 0 ? reference.Height : 720;
            // yuv420p + libx264 要求偶数宽高；奇数参考尺寸（如 719 宽）向下取偶，
            // 不靠 ffmpeg 静默裁边（实测 719 会被裁成 718 且不报错，结果不可控）。
            width = Math.Max(2, width - width % 2);
            height = Math.Max(2, height - height % 2);
            double fps = reference != null ? MergeProbe.ParseRational(reference.FrameRate) : 0;
            if (fps <= 0) fps = 30;
            string fpsText = fps.ToString("0.###", CultureInfo.InvariantCulture);

            var filters = new List<string>();
            var concatParts = new List<string>();
            int lavfiCursor = lavfiBase;
            for (int i = 0; i < inputs.Count; i++)
            {
                MergeProbe.InputSpec spec = inputs[i];
                filters.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}:{1}]scale={2}:{3}:force_original_aspect_ratio=decrease,pad={2}:{3}:(ow-iw)/2:(oh-ih)/2,fps={4},format=yuv420p[v{5}]",
                    i, spec.VideoStreamIndex, width, height, fpsText, i));
                if (spec.HasAudio)
                {
                    filters.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "[{0}:{1}]aresample=44100,aformat=sample_fmts=fltp:channel_layouts=stereo[a{2}]",
                        i, spec.AudioStreamIndex, i));
                    concatParts.Add(string.Format(CultureInfo.InvariantCulture, "[v{0}][a{0}]", i));
                }
                else
                {
                    filters.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "[{0}:0]aformat=sample_fmts=fltp:channel_layouts=stereo[as{1}]",
                        lavfiCursor, i));
                    lavfiCursor++;
                    concatParts.Add(string.Format(CultureInfo.InvariantCulture, "[v{0}][as{0}]", i));
                }
            }
            filters.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}concat=n={1}:v=1:a=1[v][a]",
                string.Concat(concatParts),
                inputs.Count));

            args.Append(" -filter_complex \"").Append(string.Join(";", filters)).Append('"');
            args.Append(" -map \"[v]\" -map \"[a]\"");
            args.Append(" -c:v libx264 -preset veryfast -crf 20");
            args.Append(" -c:a aac -b:a 128k -ar 44100 -ac 2");
            args.Append(" \"").Append(outputPath).Append('"');
            return args.ToString();
        }

        /// <summary>只有 mp4/mov/m4v 输出才加 +faststart（mkv 拒绝该旗标）。三处共用。</summary>
        internal static bool NeedsFaststart(string ext) => ext == ".mp4" || ext == ".mov" || ext == ".m4v";

        /// <summary>concat 解复用器合并命令：切段合并与多视频拼接共用同一套参数。</summary>
        internal static string BuildConcatArgs(string listPath, string ext, string outputPath)
        {
            string args = string.Format(
                "-hide_banner -loglevel error -f concat -safe 0 -i \"{0}\" -c copy",
                listPath);
            if (NeedsFaststart(ext))
                args += " -movflags +faststart";
            return args + " \"" + outputPath + "\"";
        }

        /// <summary>
        /// 把每段起点吸附到其之前最近的关键帧。探不到的段保持原起点
        /// （ffmpeg 仍会自行回退，产物不变，只是该段书签基准退回请求起点）。
        /// </summary>
        private static void SnapSegmentStarts(string ffprobe, string video, List<Segment> segments)
        {
            foreach (Segment seg in segments)
            {
                double? keyframe = FindPreviousKeyframe(ffprobe, video, seg.Start);
                if (keyframe.HasValue && keyframe.Value < seg.Start)
                {
                    Logger.Info($"无损剪辑：段起点吸附 {seg.Start:F6}s -> 关键帧 {keyframe.Value:F6}s");
                    seg.Start = keyframe.Value;
                }
            }
        }

        /// <summary>
        /// 查 start 之前（含）最近的关键帧时刻，查不到返回 null。
        /// 只扫起点前 30 秒窗口的包（demux 不解码，很快）；read_intervals 的
        /// seek 会落到窗口起点之前的关键帧并从那里输出，所以 GOP 超过
        /// 30 秒时那个落点关键帧也在输出里，照样找得到。
        /// V:0 是「第一条非附件视频流」，带封面的文件不会探到封面流上。
        /// </summary>
        internal static double? FindPreviousKeyframe(string ffprobe, string video, double start)
        {
            try
            {
                double windowStart = Math.Max(0, start - 30);
                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "-v quiet -select_streams V:0 -show_entries packet=pts_time,flags -of csv=p=0 -read_intervals \"{0:F6}%{1:F6}\" \"{2}\"",
                    windowStart, start + 1, video);
                MediaProcessResult result = MediaProcessRunner.Run(
                    ffprobe, args, TimeSpan.FromSeconds(30),
                    captureStandardOutput: true, captureStandardError: false);
                if (result.TimedOut || result.Canceled || result.ExitCode != 0) return null;
                return ParsePreviousKeyframe(result.StandardOutput, start);
            }
            catch (Exception ex)
            {
                Logger.Warn($"关键帧探测失败：{Path.GetFileName(video)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 从 ffprobe packet csv（每行 pts_time,flags）里挑 start 之前最近的
        /// 关键帧（flags 含 K）。纯函数，单独拆出来是为了能测。
        /// 容差 1ms：起点正好压在关键帧上时，pts_time 的微秒舍入不该把它排除。
        /// </summary>
        internal static double? ParsePreviousKeyframe(string csvOutput, double start)
        {
            if (string.IsNullOrEmpty(csvOutput)) return null;
            double? best = null;
            foreach (string line in csvOutput.Split('\n'))
            {
                string[] parts = line.Trim().Split(',');
                if (parts.Length < 2 || parts[1].IndexOf('K') < 0) continue;
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double pts))
                    continue;
                if (pts <= start + 0.001 && (!best.HasValue || pts > best.Value))
                    best = pts;
            }
            return best;
        }

        /// <summary>
        /// 单段流复制切出。-ss 用精确时间戳（F6），-t 用时长，不用 -to。
        /// mp4/mov/m4v 输出加 +faststart（mkv 拒绝该旗标）。
        /// -ss 传吸附起点 +1µs、-t 相应减 1µs：pts_time 微秒舍入可能比
        /// 关键帧实际时刻低一丁点，seek 目标低于关键帧就会再回退一个 GOP；
        /// +1µs 保证落到目标关键帧，产物与不加时逐字节一致（实测）。
        /// </summary>
        private static bool CutSegmentToFile(string ffmpeg, string video, Segment seg, string tmpPath, string ext, out string error)
        {
            error = string.Empty;
            string start = (seg.Start + 0.000001).ToString("F6", CultureInfo.InvariantCulture);
            string len = Math.Max(seg.Duration - 0.000001, 0.000001).ToString("F6", CultureInfo.InvariantCulture);
            string args = string.Format(
                "-hide_banner -loglevel error -ss {0} -i \"{1}\" -t {2} -c copy -avoid_negative_ts make_zero",
                start, video, len);
            if (NeedsFaststart(ext))
                args += " -movflags +faststart";
            args += " \"" + tmpPath + "\"";

            MediaProcessResult run = MediaProcessRunner.Run(
                ffmpeg, args, TrimTimeout,
                captureStandardOutput: false, captureStandardError: true);
            Logger.Info($"无损剪辑：剪切 exit={run.ExitCode} stderr={run.StandardError} args={args}");
            if (run.TimedOut)
            {
                error = "剪切超时";
                return false;
            }
            if (run.Canceled)
            {
                error = "剪切已取消";
                return false;
            }
            if (run.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(run.StandardError)
                    ? "ffmpeg 剪切失败"
                    : ErrorMessages.Friendly(run.StandardError);
                return false;
            }
            if (!File.Exists(tmpPath))
            {
                error = "ffmpeg 未生成该段文件";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 把 concat list 写到系统临时目录，条目用绝对路径。
        /// 不能写在用户目录：ffmpeg 把 list 路径当 URL 解析，目录名含 #
        /// 时路径在 # 处被截断、临时段全找不到（2026-12-25 实测 exit=-2）；
        /// 条目路径含 # 本身没事（单引号包裹内不解析），实测通过。
        /// </summary>
        internal static string WriteConcatList(IEnumerable<string> files)
        {
            var sb = new StringBuilder();
            foreach (string f in files)
                sb.Append("file '").Append(EscapeConcatPath(Path.GetFullPath(f))).AppendLine("'");
            string listPath = Path.Combine(Path.GetTempPath(),
                "vc_concat_" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(listPath, sb.ToString());
            return listPath;
        }

        /// <summary>concat 解复用器里的路径转义：单引号包裹，内部单引号写成 '\''。</summary>
        internal static string EscapeConcatPath(string path)
        {
            return path.Replace("'", "'\\''");
        }

        private static List<string> tmpFilesSafe(string dir, string prefix)
        {
            var list = new List<string>();
            try
            {
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.EnumerateFiles(dir, prefix + "_*"))
                        list.Add(f);
                }
            }
            catch { }
            return list;
        }

        private static void CleanStaleTrimFiles(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                foreach (string f in Directory.EnumerateFiles(directory, "vc_trim_*.*"))
                    TryDelete(f);
            }
            catch { }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
