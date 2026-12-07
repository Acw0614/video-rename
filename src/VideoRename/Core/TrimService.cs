using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VideoRename
{
    /// <summary>
    /// 无损剪辑（流复制、不重编码）与多视频整段拼接。
    ///
    /// 命令与吸附规则沿用实测验证过的无损剪切脚本（trim.ps1）的 3 条关键帧规则：
    ///   - 起点往后吸到 ≤ 请求起点的最近关键帧，终点往前吸到 ≥ 请求终点的最近关键帧
    ///     （没有则分别用第一个关键帧 / 文件尾）；
    ///   - -ss 传吸附后的精确时间戳（F6），-t 传时长 —— 绝不用 -to：
    ///     输入端 -ss 之下 -to 从 seek 后的流起点算起，会切出远长于请求的结果；
    ///   - 关键帧用 ffprobe 读包索引（flags 含 K）获取，不解码，大文件秒级扫完。
    ///
    /// 多段与多视频的合并走 ffmpeg concat 解复用器 + -c copy：同源文件参数一致，
    /// 流复制即无损；不同参数的输入会由 ffmpeg 报错，如实回报给用户。
    /// 临时文件全部落在「视频所在目录」（同盘，避免跨盘退化成整文件复制），
    /// 操作结束（含失败）一律清理。
    /// </summary>
    public static class TrimService
    {
        public sealed class TrimResult
        {
            public bool Success;
            public string Error;
            public string OutputPath;
            public List<string> Notes = new List<string>();
        }

        // 流复制远快于重编码，超时给足但不必像封面写入那么长。
        private static readonly TimeSpan TrimTimeout = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan MergeTimeout = TimeSpan.FromMinutes(30);

        /// <summary>
        /// 扫描视频的关键帧位置（秒，升序）。ffprobe 读包索引，不解码。
        /// 失败（工具缺失/输出异常）返回空列表 —— 调用方按「无关键帧信息」降级处理。
        /// </summary>
        public static List<double> ScanKeyframes(string video, string ffprobeOverride = null)
        {
            var result = new List<double>();
            try
            {
                string ffprobe = ffprobeOverride ?? Media.FindTool("ffprobe.exe");
                if (ffprobe == null)
                {
                    Logger.Warn("无损剪辑：找不到 ffprobe.exe，无法扫描关键帧");
                    return result;
                }

                string args = string.Format(
                    "-v error -select_streams v:0 -show_entries packet=pts_time,flags -of csv=p=0 \"{0}\"",
                    video);
                MediaProcessResult run = MediaProcessRunner.Run(
                    ffprobe, args, TimeSpan.FromSeconds(60),
                    captureStandardOutput: true, captureStandardError: true);
                if (run.ExitCode != 0 || run.TimedOut || run.Canceled)
                {
                    Logger.Warn($"无损剪辑：关键帧扫描失败 exit={run.ExitCode} timedOut={run.TimedOut} stderr={run.StandardError}");
                    return result;
                }

                foreach (string line in Encoding.UTF8.GetString(run.StandardOutputBytes).Split('\n'))
                {
                    string trimmed = line.TrimEnd('\r').Trim();
                    if (trimmed.Length == 0) continue;
                    string[] parts = trimmed.Split(',');
                    if (parts.Length < 2) continue;
                    if (!parts[1].Contains("K")) continue; // flags 含 K 才是关键帧
                    if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double t))
                        result.Add(t);
                }
                result.Sort();
                Logger.Info($"无损剪辑：关键帧扫描完成 {Path.GetFileName(video)}，共 {result.Count} 个");
            }
            catch (Exception ex)
            {
                Logger.Warn($"无损剪辑：关键帧扫描异常：{ex.Message}");
            }
            return result;
        }

        /// <summary>
        /// 把请求区间吸附到关键帧上：起点往后吸、终点往前吸，保证请求内容完整保留。
        /// 无关键帧信息时原样返回请求区间。snappedEnd 不晚于 snappedStart（关键帧全在
        /// 区间外等异常情形）时退回请求区间。
        /// </summary>
        public static Segment SnapSegment(List<double> keyframes, double totalDuration, double askStart, double askEnd, out string note)
        {
            note = string.Empty;
            double snappedStart = askStart;
            double snappedEnd = askEnd;

            if (keyframes != null && keyframes.Count > 0)
            {
                double? backStart = null;
                foreach (double k in keyframes)
                    if (k <= askStart) backStart = k;
                if (backStart == null) backStart = keyframes[0];

                double? fwdEnd = null;
                foreach (double k in keyframes)
                    if (k >= askEnd) { fwdEnd = k; break; }
                if (fwdEnd == null) fwdEnd = totalDuration;

                snappedStart = backStart.Value;
                snappedEnd = fwdEnd.Value;

                double lead = askStart - backStart.Value;
                double tail = fwdEnd.Value - askEnd;
                if (lead > 0.01 && tail > 0.01)
                    note = $"为对齐关键帧，前后各多保留 {lead:F2}s / {tail:F2}s";
                else if (lead > 0.01)
                    note = $"起点对齐关键帧，多保留 {lead:F2}s";
                else if (tail > 0.01)
                    note = $"终点对齐关键帧，多保留 {tail:F2}s";

                if (snappedEnd <= snappedStart)
                {
                    snappedStart = askStart;
                    snappedEnd = askEnd;
                    note = "关键帧不可用，按请求区间剪切";
                }
            }

            return new Segment(snappedStart, snappedEnd);
        }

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
        /// 单视频多段剪辑：逐段流复制切出（吸附后的段），再 concat 无损合并为一个文件。
        /// segments 应为已吸附的段；这里再做一次规范化作为防御（变化会记日志）。
        /// 成功后调用方应接着调 <see cref="ApplyTrimBookmarks"/> 让书签跟着走。
        /// </summary>
        public static TrimResult CutAndConcat(string video, List<Segment> segments, string outputPath, string ffmpegOverride = null)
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

            string videoDir = Path.GetDirectoryName(video);
            string ext = Path.GetExtension(video).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".mp4";
            string tmpPrefix = $"vc_trim_{Guid.NewGuid():N}";

            // 清掉上次崩溃留下的同类临时文件，避免越积越多
            CleanStaleTrimFiles(videoDir);

            try
            {
                // 1. 逐段切出到同目录临时文件
                var tmpFiles = new List<string>();
                for (int i = 0; i < normalized.Count; i++)
                {
                    Segment seg = normalized[i];
                    string tmp = Path.Combine(videoDir, $"{tmpPrefix}_{i}{ext}");
                    string err;
                    if (!CutSegmentToFile(ffmpeg, video, seg, tmp, ext, out err))
                    {
                        result.Error = $"第 {i + 1} 段剪切失败：{err}";
                        return result;
                    }
                    tmpFiles.Add(tmp);
                    Logger.Info($"无损剪辑：第 {i + 1} 段切出完成 {seg.Start:F6}s - {seg.End:F6}s -> {Path.GetFileName(tmp)}");
                }

                // 2. concat 合并。list 文件与临时文件同目录，条目用相对文件名，
                //    避免用户路径里的引号/特殊字符进 concat 解复用器的转义地狱。
                string listPath = Path.Combine(videoDir, tmpPrefix + ".txt");
                var sb = new StringBuilder();
                foreach (string tmp in tmpFiles)
                    sb.Append("file '").Append(Path.GetFileName(tmp)).AppendLine("'");
                File.WriteAllText(listPath, sb.ToString());

                string concatArgs = string.Format(
                    "-hide_banner -loglevel error -f concat -safe 0 -i \"{0}\" -c copy",
                    listPath);
                if (ext == ".mp4" || ext == ".mov" || ext == ".m4v")
                    concatArgs += " -movflags +faststart";
                concatArgs += " \"" + outputPath + "\"";

                MediaProcessResult run = MediaProcessRunner.Run(
                    ffmpeg, concatArgs, MergeTimeout,
                    captureStandardOutput: false, captureStandardError: true);
                Logger.Info($"无损剪辑：concat 合并 exit={run.ExitCode} timedOut={run.TimedOut} stderr={run.StandardError}");
                if (run.TimedOut)
                {
                    result.Error = "合并超时";
                    return result;
                }
                if (run.Canceled)
                {
                    result.Error = "合并已取消";
                    return result;
                }
                if (run.ExitCode != 0)
                {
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
                result.OutputPath = outputPath;
                if (normalized.Count != (segments?.Count ?? 0))
                    result.Notes.Add($"有 {segments?.Count ?? 0} 个段因重叠/相接被合并为 {normalized.Count} 段");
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
                TryDelete(Path.Combine(videoDir, tmpPrefix + ".txt"));
            }
        }

        /// <summary>多视频整段拼接：concat 解复用器 + -c copy，输出到 outputPath。
        /// 各输入参数不一致时 ffmpeg 会报错，如实回报。</summary>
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

            string outDir = Path.GetDirectoryName(outputPath);
            string listPath = Path.Combine(outDir ?? ".", "vc_merge_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                var sb = new StringBuilder();
                foreach (string v in videos)
                    sb.Append("file '").Append(EscapeConcatPath(v)).AppendLine("'");
                File.WriteAllText(listPath, sb.ToString());

                string ext = Path.GetExtension(outputPath).ToLowerInvariant();
                string args = string.Format(
                    "-hide_banner -loglevel error -f concat -safe 0 -i \"{0}\" -c copy",
                    listPath);
                if (ext == ".mp4" || ext == ".mov" || ext == ".m4v")
                    args += " -movflags +faststart";
                args += " \"" + outputPath + "\"";

                MediaProcessResult run = MediaProcessRunner.Run(
                    ffmpeg, args, MergeTimeout,
                    captureStandardOutput: false, captureStandardError: true);
                Logger.Info($"无损剪辑：整段拼接 exit={run.ExitCode} timedOut={run.TimedOut} stderr={run.StandardError}");
                if (run.TimedOut)
                {
                    result.Error = "拼接超时";
                    return result;
                }
                if (run.Canceled)
                {
                    result.Error = "拼接已取消";
                    return result;
                }
                if (run.ExitCode != 0)
                {
                    result.Error = string.IsNullOrWhiteSpace(run.StandardError)
                        ? "拼接失败（各视频编码参数可能不一致）"
                        : "拼接失败: " + ErrorMessages.Friendly(run.StandardError);
                    return result;
                }
                if (!File.Exists(outputPath))
                {
                    result.Error = "拼接后未生成输出文件";
                    return result;
                }

                result.Success = true;
                result.OutputPath = outputPath;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = "异常: " + ex.Message;
                return result;
            }
            finally
            {
                TryDelete(listPath);
            }
        }

        /// <summary>
        /// 单段流复制切出。-ss 用精确时间戳（F6），-t 用时长，不用 -to。
        /// mp4/mov/m4v 输出加 +faststart（mkv 拒绝该旗标）。
        /// </summary>
        private static bool CutSegmentToFile(string ffmpeg, string video, Segment seg, string tmpPath, string ext, out string error)
        {
            error = string.Empty;
            string start = seg.Start.ToString("F6", CultureInfo.InvariantCulture);
            string len = seg.Duration.ToString("F6", CultureInfo.InvariantCulture);
            string args = string.Format(
                "-hide_banner -loglevel error -stats -ss {0} -i \"{1}\" -t {2} -c copy -avoid_negative_ts make_zero",
                start, video, len);
            if (ext == ".mp4" || ext == ".mov" || ext == ".m4v")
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
        /// 单视频剪辑后的书签跟随：源视频的 .pbf 按段平移（被剪掉区域的书签删除），
        /// 写到输出视频旁边的同名 .pbf。源没有书签则无事可做；目标已存在书签时不覆盖。
        /// </summary>
        public static TrimResult ApplyTrimBookmarks(string sourceVideo, string outputVideo, List<Segment> segments)
        {
            var result = new TrimResult();
            string sourcePbf = Bookmark.FindForVideo(sourceVideo);
            if (sourcePbf == null)
            {
                result.Success = true;
                result.Notes.Add("源视频没有书签，无需跟随");
                return result;
            }

            var shifted = new List<Bookmark.Entry>();
            int dropped = 0;
            foreach (Bookmark.Entry entry in Bookmark.Read(sourcePbf))
            {
                Bookmark.Entry next = Bookmark.ShiftForTrim(entry, segments);
                if (next == null) dropped++;
                else shifted.Add(next);
            }
            if (dropped > 0)
                result.Notes.Add($"{dropped} 条书签落在被剪掉的区域，已随内容删除");

            string targetPbf = Path.Combine(
                Path.GetDirectoryName(outputVideo) ?? ".",
                Path.GetFileNameWithoutExtension(outputVideo) + ".pbf");
            if (File.Exists(targetPbf))
            {
                result.Success = true;
                result.Notes.Add("目标位置已有同名书签，未覆盖");
                return result;
            }

            if (!Bookmark.Write(targetPbf, shifted))
            {
                result.Error = "书签写出失败";
                return result;
            }
            result.Success = true;
            result.Notes.Add($"书签已跟随（{shifted.Count} 条）");
            return result;
        }

        /// <summary>
        /// 多视频合并后的书签跟随：各输入视频的 .pbf 按「前面所有视频的累计时长」
        /// 整体平移后合并写入输出视频旁边的 .pbf。任一输入时长探测失败时放弃写书签
        /// （偏移量不可靠，宁可不写也不写错位置）；目标已存在书签时不覆盖。
        /// </summary>
        public static TrimResult ApplyMergeBookmarks(List<string> videos, string outputVideo, string ffprobeOverride = null)
        {
            var result = new TrimResult();
            string ffprobe = ffprobeOverride ?? Media.FindTool("ffprobe.exe");
            if (ffprobe == null)
            {
                result.Error = "找不到 ffprobe.exe，无法计算书签偏移";
                return result;
            }

            var merged = new List<Bookmark.Entry>();
            double cumulative = 0;
            try
            {
                foreach (string video in videos)
                {
                    double? duration = Media.ReadDurationSeconds(ffprobe, video);
                    if (duration == null || duration <= 0)
                    {
                        result.Error = $"无法读取时长，书签偏移不可靠，已跳过书签跟随：{Path.GetFileName(video)}";
                        return result;
                    }

                    string pbf = Bookmark.FindForVideo(video);
                    if (pbf != null)
                    {
                        foreach (Bookmark.Entry entry in Bookmark.Read(pbf))
                            merged.Add(Bookmark.ShiftForMerge(entry, cumulative));
                    }
                    cumulative += duration.Value;
                }
            }
            catch (Exception ex)
            {
                result.Error = "书签合并异常: " + ex.Message;
                return result;
            }

            if (merged.Count == 0)
            {
                result.Success = true;
                result.Notes.Add("各视频都没有书签，无需跟随");
                return result;
            }

            string targetPbf = Path.Combine(
                Path.GetDirectoryName(outputVideo) ?? ".",
                Path.GetFileNameWithoutExtension(outputVideo) + ".pbf");
            if (File.Exists(targetPbf))
            {
                result.Success = true;
                result.Notes.Add("目标位置已有同名书签，未覆盖");
                return result;
            }

            if (!Bookmark.Write(targetPbf, merged))
            {
                result.Error = "书签写出失败";
                return result;
            }
            result.Success = true;
            result.Notes.Add($"书签已合并跟随（{merged.Count} 条）");
            return result;
        }

        /// <summary>concat 解复用器里的路径转义：单引号包裹，内部单引号写成 '\''。</summary>
        private static string EscapeConcatPath(string path)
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
