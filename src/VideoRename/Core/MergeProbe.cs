using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace VideoRename
{
    /// <summary>
    /// 合并前的输入参数探测：判断这批视频能不能「无损」（流复制）拼在一起。
    ///
    /// 为什么必须先探测：concat 解复用器 + -c copy 只是把各文件的码流首尾相接，
    /// 不重算时间戳。各段参数不一致时时间戳刻度对不上（帧长 1/30s vs 1/60s），
    /// 写 mp4 trailer 时索引失败，ffmpeg 报
    /// 「Error writing trailer: Invalid data found when processing input」——
    /// 看着像"文件损坏"，其实是参数不一致。音频侧同理：aac LC（1024 样本/包）
    /// 与 HE-AACv2（2048 样本/包）混拼会产出坏音轨。
    ///
    /// 所以规则是：参数一致 → 无损流复制；参数不一致 → 退回重编码拼接
    /// （能出正确结果，只是慢一点）。探测不出来（没 ffprobe / 文件读不了）
    /// 就照旧先试流复制，失败再按 ffmpeg 原始报错如实回报。
    /// </summary>
    internal static class MergeProbe
    {
        internal sealed class InputSpec
        {
            public string Path = string.Empty;
            public string VideoCodec = string.Empty;
            public int VideoStreamIndex = -1;
            public int Width;
            public int Height;
            /// <summary>r_frame_rate 原样，如 "30/1"、"30000/1001"。</summary>
            public string FrameRate = string.Empty;
            public string AudioCodec = string.Empty;
            public string AudioProfile = string.Empty;
            public int AudioStreamIndex = -1;
            public int SampleRate;
            public int Channels;
            /// <summary>format.duration（秒）。给没有音轨的输入补静音时要用。</summary>
            public double Duration;

            public bool HasVideo => VideoStreamIndex >= 0;
            public bool HasAudio => AudioStreamIndex >= 0;

            public string AudioSignature =>
                HasAudio ? $"{AudioCodec}/{AudioProfile} {SampleRate}Hz {Channels}ch" : "无音轨";
        }

        internal sealed class Report
        {
            public readonly List<InputSpec> Inputs = new List<InputSpec>();
            /// <summary>全部输入都探测成功（探测不了就不做参数判断）。</summary>
            public bool Probed;
            public bool SameParameters;
            /// <summary>差异明细（写日志用）。</summary>
            public string Difference = string.Empty;
            /// <summary>差异短描述（状态栏用）。</summary>
            public string Summary = string.Empty;
            /// <summary>重编码时的目标参数以第一个输入为准。</summary>
            public InputSpec Reference => Inputs.Count > 0 ? Inputs[0] : null;
        }

        /// <summary>
        /// 探测一批输入的参数。返回的 Report.Probed=false 表示探测不全，
        /// 调用方不要据此改走别的路径。
        /// </summary>
        public static Report Probe(List<string> videos, string ffprobe)
        {
            var report = new Report();
            if (videos == null || videos.Count == 0) return report;
            if (string.IsNullOrWhiteSpace(ffprobe) || !File.Exists(ffprobe)) return report;

            // 各文件探测互不依赖，并行跑（实测单次 ffprobe 启动约 65ms，
            // 串行探 10 个文件要 0.65s；并行 4 路约 0.38s）。顺序保持输入顺序，
            // 任一探测失败整批按未探测处理，语义与串行版一致。
            var specs = new InputSpec[videos.Count];
            Parallel.For(0, videos.Count,
                new ParallelOptions { MaxDegreeOfParallelism = 4 },
                i => specs[i] = ProbeOne(ffprobe, videos[i]));
            foreach (InputSpec spec in specs)
            {
                if (spec == null) return report;
                report.Inputs.Add(spec);
            }

            report.Probed = true;
            report.SameParameters = DescribeDifference(report.Inputs, out string detail, out string summary);
            report.Difference = detail;
            report.Summary = summary;
            return report;
        }

        /// <summary>
        /// 比较一批输入的参数是否一致。纯函数（不碰 ffprobe），单独拆出来是为了能测。
        /// </summary>
        internal static bool DescribeDifference(List<InputSpec> specs, out string detail, out string summary)
        {
            detail = string.Empty;
            summary = string.Empty;
            if (specs == null || specs.Count == 0) return true;
            if (specs.Count == 1) return true;

            InputSpec first = specs[0];
            var reasons = new List<string>();
            var kinds = new List<string>();

            foreach (InputSpec s in specs)
            {
                string name = Path.GetFileName(s.Path);
                if (!SameText(s.VideoCodec, first.VideoCodec))
                {
                    reasons.Add($"{name} 视频编码 {s.VideoCodec}（其余 {first.VideoCodec}）");
                    AddKind(kinds, "视频编码");
                }
                if (s.Width != first.Width || s.Height != first.Height)
                {
                    reasons.Add($"{name} 分辨率 {s.Width}x{s.Height}（其余 {first.Width}x{first.Height}）");
                    AddKind(kinds, "分辨率");
                }
                // 帧率按数值比，不按字符串比："60/2" 与 "30/1" 是同一个帧率，
                // 字符串不同就误判不一致、白白退回重编码（慢几十倍）。
                if (Math.Abs(ParseRational(s.FrameRate) - ParseRational(first.FrameRate)) > 0.001)
                {
                    reasons.Add($"{name} 帧率 {FormatFps(s.FrameRate)}（其余 {FormatFps(first.FrameRate)}）");
                    AddKind(kinds, "帧率");
                }
                if (s.HasAudio != first.HasAudio)
                {
                    reasons.Add($"{name} {s.AudioSignature}（其余 {first.AudioSignature}）");
                    AddKind(kinds, "有无音轨");
                }
                else if (s.HasAudio &&
                         (!SameText(s.AudioCodec, first.AudioCodec) ||
                          !SameText(s.AudioProfile, first.AudioProfile) ||
                          s.SampleRate != first.SampleRate ||
                          s.Channels != first.Channels))
                {
                    reasons.Add($"{name} 音频 {s.AudioSignature}（其余 {first.AudioSignature}）");
                    AddKind(kinds, "音频格式");
                }
            }

            detail = string.Join("；", reasons);
            summary = kinds.Count > 0 ? string.Join("/ ", kinds) + "不一致" : string.Empty;
            return reasons.Count == 0;
        }

        private static void AddKind(List<string> kinds, string kind)
        {
            if (!kinds.Contains(kind)) kinds.Add(kind);
        }

        // ffprobe 缺字段时 GetString() 给 null，与空字符串是同一回事，别误判差异。
        private static bool SameText(string a, string b)
        {
            return string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);
        }

        private static InputSpec ProbeOne(string ffprobe, string video)
        {
            try
            {
                // format=duration 必须一起要：只写 stream=... 时 ffprobe 不输出 format 段，
                // 输入时长会取不到（无音轨输入补静音时要用这个时长）。
                // attached_pic 用 stream_disposition= 单独列，写进 stream= 里
                // ffprobe 不输出（见 MediaMetadata.Probe 的注释）。
                string entries = "stream=index,codec_type,codec_name,profile,width,height,r_frame_rate,sample_rate,channels:stream_disposition=attached_pic:format=duration";
                string args = string.Format("-v quiet -show_entries {0} -of json \"{1}\"", entries, video);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(10));
                if (result.TimedOut || result.Canceled || result.ExitCode != 0) return null;

                using (JsonDocument doc = JsonDocument.Parse(result.StandardOutput))
                {
                    var spec = new InputSpec { Path = video };
                    if (!doc.RootElement.TryGetProperty("streams", out var streams)) return null;

                    if (doc.RootElement.TryGetProperty("format", out var fmt) &&
                        fmt.TryGetProperty("duration", out var durEl) &&
                        double.TryParse(durEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double dur) &&
                        dur > 0)
                        spec.Duration = dur;

                    long maxArea = 0;
                    foreach (var el in streams.EnumerateArray())
                    {
                        string codecType = el.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
                        int index = el.TryGetProperty("index", out var ix) ? ix.GetInt32() : -1;
                        string codecName = (el.TryGetProperty("codec_name", out var cn) ? cn.GetString() : null) ?? string.Empty;
                        string profile = (el.TryGetProperty("profile", out var pf) ? pf.GetString() : null) ?? string.Empty;
                        int width = el.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                        int height = el.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                        int attachedPic = 0;
                        if (el.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap))
                            attachedPic = ap.GetInt32();

                        if (codecType == "video")
                        {
                            // 主视频流 = 画面最大的主流编码流；带封面的 attached_pic 不算。
                            bool isCover = attachedPic == 1 ||
                                codecName == "mjpeg" || codecName == "png" || codecName == "bmp" ||
                                codecName == "gif" || codecName == "webp";
                            if (isCover) continue;
                            long area = (long)width * height;
                            if (spec.VideoStreamIndex < 0 || area > maxArea)
                            {
                                spec.VideoStreamIndex = index;
                                spec.VideoCodec = codecName;
                                spec.Width = width;
                                spec.Height = height;
                                spec.FrameRate = el.TryGetProperty("r_frame_rate", out var rf) ? rf.GetString() : string.Empty;
                                maxArea = area;
                            }
                        }
                        else if (codecType == "audio")
                        {
                            if (spec.AudioStreamIndex < 0)
                            {
                                spec.AudioStreamIndex = index;
                                spec.AudioCodec = codecName;
                                spec.AudioProfile = profile;
                                // ffprobe 的 sample_rate 是字符串、channels 是数字，
                                // 直接 GetInt32 会在 sample_rate 上抛类型异常（探测整条链会挂）。
                                spec.SampleRate = ReadInt(el, "sample_rate");
                                spec.Channels = ReadInt(el, "channels");
                            }
                        }
                    }

                    if (spec.VideoStreamIndex < 0) return null;
                    // 没有音轨又读不到时长：重编码补静音要靠时长定 -t，
                    // 时长为 0 时 anullsrc -t 0 会让 concat filter 挂死到超时
                    // （实测 20 秒不返回）。这种情况按探测失败处理，走老路流复制。
                    if (!spec.HasAudio && spec.Duration <= 0) return null;
                    return spec;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"合并参数探测失败：{Path.GetFileName(video)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// ffprobe 的 JSON 里同一个字段可能是数字也可能是字符串（sample_rate 是字符串，
        /// channels 是数字，nb_frames 是字符串）。两种都收，读不到返回 0。
        /// </summary>
        private static int ReadInt(JsonElement el, string name)
        {
            if (!el.TryGetProperty(name, out JsonElement value)) return 0;
            if (value.ValueKind == JsonValueKind.Number) return value.GetInt32();
            if (value.ValueKind == JsonValueKind.String)
            {
                int parsed;
                if (int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
            }
            return 0;
        }

        /// <summary>"30/1" → "30fps"，"30000/1001" → "29.97fps"。</summary>
        internal static string FormatFps(string frameRate)
        {
            double value = ParseRational(frameRate);
            if (value <= 0) return string.Empty;
            return value.ToString("0.##", CultureInfo.InvariantCulture) + "fps";
        }

        internal static double ParseRational(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0;
            string[] parts = s.Split('/');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double num) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double den) &&
                den != 0)
                return num / den;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double single))
                return single;
            return 0;
        }
    }
}
