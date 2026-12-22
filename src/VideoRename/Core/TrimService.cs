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
    ///   - 起止按请求原样传给 ffmpeg，-c copy 的 seek 自行落到关键帧。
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

                // 2. concat 合并。list 文件与临时文件同目录，条目用相对文件名，
                //    避免用户路径里的引号/特殊字符进 concat 解复用器的转义地狱。
                string listPath = Path.Combine(videoDir, tmpPrefix + ".txt");
                var sb = new StringBuilder();
                foreach (string tmp in tmpFiles)
                    sb.Append("file '").Append(Path.GetFileName(tmp)).AppendLine("'");
                File.WriteAllText(listPath, sb.ToString());

                string concatArgs = BuildConcatArgs(listPath, ext, outputPath);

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
                string args = BuildConcatArgs(listPath, ext, outputPath);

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
                    // Invalid data / moov 缺失 = 某个输入根本解析不了（文件损坏、
                    // 下载不完整或扩展名与实际格式不符），与编码参数不一致无关：
                    // 实测分辨率/编码/带封面不一致时 concat 流复制并不报这个错。
                    // 提示要指到真因，别让用户去怀疑选中范围。
                    string stderr = run.StandardError ?? string.Empty;
                    result.Error = string.IsNullOrWhiteSpace(stderr)
                        ? "拼接失败（各视频编码参数可能不一致）"
                        : (stderr.IndexOf("Invalid data", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           stderr.IndexOf("moov atom not found", StringComparison.OrdinalIgnoreCase) >= 0)
                            ? "拼接失败：有输入文件损坏或不是有效视频，请逐个播放检查"
                            : "拼接失败: " + ErrorMessages.Friendly(stderr);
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
                result.Error = "异常: " + ex.Message;
                return result;
            }
            finally
            {
                TryDelete(listPath);
            }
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
        /// 单段流复制切出。-ss 用精确时间戳（F6），-t 用时长，不用 -to。
        /// mp4/mov/m4v 输出加 +faststart（mkv 拒绝该旗标）。
        /// </summary>
        private static bool CutSegmentToFile(string ffmpeg, string video, Segment seg, string tmpPath, string ext, out string error)
        {
            error = string.Empty;
            string start = seg.Start.ToString("F6", CultureInfo.InvariantCulture);
            string len = seg.Duration.ToString("F6", CultureInfo.InvariantCulture);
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
