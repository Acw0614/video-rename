using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoRename
{
    public static class MediaMetadata
    {
        public static int FindCoverStreamIndex(string ffprobe, string file)
        {
            try
            {
                string args = string.Format("-v quiet -show_streams -show_entries stream=index:stream_disposition=attached_pic \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return -1;
                foreach (Match blk in Regex.Matches(result.StandardOutput, @"\[STREAM\]([\s\S]*?)\[/STREAM\]"))
                {
                    string b = blk.Groups[1].Value;
                    if (!Regex.IsMatch(b, @"attached_pic=1")) continue;
                    Match im = Regex.Match(b, @"index=(\d+)");
                    if (im.Success)
                    {
                        int index = int.Parse(im.Groups[1].Value);
                        Debug.WriteLine($"[FindCoverStreamIndex] file={file}, found cover at index={index}");
                        return index;
                    }
                }
            }
            catch
            {
                Logger.Warn($"附加封面流查找失败：{Path.GetFileName(file)}");
            }

            Debug.WriteLine($"[FindCoverStreamIndex] file={file}, no cover found");
            return -1;
        }

        private class StreamInfo
        {
            public int Index { get; set; }
            public string CodecType { get; set; }
            public int AttachedPic { get; set; }
            public string CodecName { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
        }

        private static List<StreamInfo> GetStreamInfos(string ffprobe, string video)
        {
            try
            {
                string args = string.Format("-v quiet -show_streams -show_entries stream=index,codec_type,codec_name,width,height,disposition.attached_pic -of json \"{0}\"", video);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return null;

                var streams = new List<StreamInfo>();
                using (JsonDocument doc = JsonDocument.Parse(result.StandardOutput))
                {
                    foreach (var element in doc.RootElement.GetProperty("streams").EnumerateArray())
                    {
                        int index = element.GetProperty("index").GetInt32();
                        string codecType = element.GetProperty("codec_type").GetString();
                        string codecName = element.TryGetProperty("codec_name", out var cn) ? cn.GetString() : "";
                        int width = element.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                        int height = element.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                        int attachedPic = 0;
                        if (element.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap))
                        {
                            attachedPic = ap.GetInt32();
                        }

                        streams.Add(new StreamInfo { Index = index, CodecType = codecType, CodecName = codecName, Width = width, Height = height, AttachedPic = attachedPic });
                    }
                }

                streams.Sort((a, b) => a.Index.CompareTo(b.Index));
                return streams;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GetStreamInfos] Exception: {ex.Message}");
                return null;
            }
        }

        public static string GetStreamMappingArgs(string ffprobe, string video, out int newCoverIndex)
        {
            newCoverIndex = -1;
            var streams = GetStreamInfos(ffprobe, video);
            if (streams == null || streams.Count == 0)
            {
                Debug.WriteLine("[GetStreamMappingArgs] Failed to get stream info");
                return null;
            }

            int mainVideoIndex = -1;
            long maxArea = 0;

            foreach (var s in streams)
            {
                if (s.CodecType != "video") continue;

                long area = (long)s.Width * s.Height;
                bool isCoverCodec = s.CodecName == "mjpeg" || s.CodecName == "png" || s.CodecName == "bmp" || s.CodecName == "gif" || s.CodecName == "webp";
                bool isMainCodec = s.CodecName == "h264" || s.CodecName == "hevc" || s.CodecName == "h265" || s.CodecName == "mpeg4" || s.CodecName == "vp9" || s.CodecName == "av1";

                if (area > maxArea && isMainCodec && !isCoverCodec)
                {
                    maxArea = area;
                    mainVideoIndex = s.Index;
                }
                else if (mainVideoIndex == -1 && area > maxArea && !isCoverCodec)
                {
                    maxArea = area;
                    mainVideoIndex = s.Index;
                }
            }

            foreach (var s in streams)
            {
                if (s.CodecType == "video" && s.Index != mainVideoIndex)
                    Debug.WriteLine($"[GetStreamMappingArgs] Excluding old cover stream: index={s.Index}, codec={s.CodecName}, {s.Width}x{s.Height}");
            }

            var mapParts = new List<string>();
            int retainedVideoCount = 0;

            foreach (var s in streams)
            {
                if (s.CodecType == "video" && s.Index != mainVideoIndex)
                {
                    Debug.WriteLine($"[GetStreamMappingArgs] Excluding old cover stream: index={s.Index}, codec={s.CodecName}, {s.Width}x{s.Height}");
                    continue;
                }

                mapParts.Add($"-map 0:{s.Index}");
                if (s.CodecType == "video") retainedVideoCount++;
            }

            if (retainedVideoCount == 0)
            {
                Debug.WriteLine("[GetStreamMappingArgs] No main video stream found");
                return null;
            }

            mapParts.Add("-map 1:v:0");
            newCoverIndex = retainedVideoCount;
            Debug.WriteLine($"[GetStreamMappingArgs] newCoverIndex={newCoverIndex}, mapArgs={string.Join(" ", mapParts)}");
            return string.Join(" ", mapParts);
        }

        public static double? ReadDurationSeconds(string ffprobe, string file)
        {
            try
            {
                string args = string.Format("-v quiet -show_entries format=duration \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return null;
                var match = Regex.Match(result.StandardOutput, @"duration=([\d.]+)");
                if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= 0) return d;
            }
            catch
            {
            }

            // format=duration 读不到（有文件报 N/A）时，用 JSON 探针兜底（和改名读时长同一路）。
            try
            {
                var meta = ReadNameMetadata(ffprobe, file);
                if (meta.Duration.HasValue) return meta.Duration.Value;
            }
            catch
            {
            }

            return null;
        }

        /// <summary>
        /// 改名用的元数据一次取全（{resolutionP}/{duration}/{frames}/{fps} 共用这一次 ffprobe）：
        /// 之前 BuildNewName 要发 3 次 ffprobe（时长、分辨率、帧信息各一次），每次都是一次子进程启动；
        /// 现在一次 JSON 探测取回全部字段。语义与旧的三次调用一致：
        /// 分辨率取第一条视频流（旧 -select_streams v:0），帧信息取第一条非附件视频流（旧 -select_streams V），
        /// 时长取 format.duration。MetaOk 表示「时长或分辨率至少读到一项」（旧 BuildNewName 的 metaOk 口径）。
        /// 任一字段读不到时对应项为 0/null，调用方按旧逻辑回退到 Shell 元数据。
        /// </summary>
        public static (int Width, int Height, double? Duration, long? Frames, double? Fps, bool MetaOk) ReadNameMetadata(string ffprobe, string file)
        {
            int width = 0, height = 0;
            double? duration = null;
            long? nbFrames = null;
            double fps = 0;
            bool hasRes = false;
            double durSec = 0;

            try
            {
                string args = string.Format("-v quiet -show_entries stream=index,codec_type,width,height,nb_frames,avg_frame_rate,r_frame_rate,disposition.attached_pic:format=duration -of json \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return (0, 0, null, null, null, false);

                using (JsonDocument doc = JsonDocument.Parse(result.StandardOutput))
                {
                    JsonElement root = doc.RootElement;

                    if (root.TryGetProperty("format", out var fmt) &&
                        fmt.TryGetProperty("duration", out var durEl) &&
                        double.TryParse(durEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= 0)
                    {
                        durSec = d;
                        duration = d;
                    }

                    if (root.TryGetProperty("streams", out var streams))
                    {
                        bool seenFirstVideo = false;
                        foreach (var el in streams.EnumerateArray())
                        {
                            string codecType = el.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
                            if (codecType != "video") continue;

                            // 分辨率只看第一条视频流（旧 -select_streams v:0）；它没有宽高就是没有，不看后面的流
                            if (!seenFirstVideo)
                            {
                                seenFirstVideo = true;
                                if (el.TryGetProperty("width", out var wEl) && el.TryGetProperty("height", out var hEl))
                                {
                                    width = wEl.GetInt32();
                                    height = hEl.GetInt32();
                                    hasRes = true;
                                }
                            }

                            int attachedPic = 0;
                            if (el.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap))
                                attachedPic = ap.GetInt32();
                            if (attachedPic == 1) continue;

                            // 帧信息：第一条非附件视频流（旧 -select_streams V）；帧数与帧率可来自不同流，齐了才停
                            if (nbFrames == null &&
                                el.TryGetProperty("nb_frames", out var nbEl) &&
                                long.TryParse(nbEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && n > 0)
                                nbFrames = n;

                            if (fps <= 0)
                            {
                                if (el.TryGetProperty("avg_frame_rate", out var avgEl))
                                    fps = ParseRational(avgEl.GetString());
                                if (fps <= 0 && el.TryGetProperty("r_frame_rate", out var rEl))
                                    fps = ParseRational(rEl.GetString());
                            }

                            if (nbFrames != null && fps > 0) break;
                        }
                    }

                    // 总帧数缺失时用 duration × avg_frame_rate 估算（MKV 常缺 nb_frames）
                    if (nbFrames == null && fps > 0 && durSec > 0)
                        nbFrames = (long)Math.Round(durSec * fps);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"ffprobe改名元数据读取失败：{Path.GetFileName(file)}: {ex.Message}");
                return (0, 0, null, null, null, false);
            }

            return (width, height, duration, nbFrames, fps > 0 ? fps : (double?)null, duration.HasValue || hasRes);
        }

        private static double ParseRational(string s)
        {
            // ffprobe 的帧率是 "30000/1001" 形式的有理数
            if (string.IsNullOrEmpty(s)) return 0;
            var parts = s.Split('/');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double num) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double den) &&
                den != 0)
                return num / den;
            return 0;
        }

    }
}
