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
        public static string ReadResFfprobe(string ffprobe, string file)
        {
            try
            {
                string args = string.Format("-v quiet -show_streams -select_streams v:0 -show_entries stream=width,height \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return null;
                var m = Regex.Match(result.StandardOutput, @"width=(\d+).*?height=(\d+)", RegexOptions.Singleline);
                if (m.Success) return string.Format("{0}x{1}", m.Groups[1].Value, m.Groups[2].Value);
            }
            catch
            {
                Logger.Warn($"ffprobe分辨率读取失败：{Path.GetFileName(file)}");
            }

            return null;
        }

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

            return null;
        }

        /// <summary>
        /// 读取视频帧信息（{frames} 总帧数与 {fps} 帧率共用这一次 ffprobe）：
        /// 总帧数优先 nb_frames（MP4 常有；MKV/Matroska 常报 N/A），缺失时用 duration × avg_frame_rate 估算；
        /// 帧率取 avg_frame_rate（r_frame_rate 兜底）。两项都可能为 null = 无法解析。
        /// </summary>
        public static (long? Frames, double? Fps) ReadFrameInfo(string ffprobe, string file)
        {
            long? nbFrames = null;
            double fps = 0;

            try
            {
                string args = string.Format("-v quiet -select_streams V -show_entries stream=nb_frames,avg_frame_rate,r_frame_rate:format=duration -of json \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return (null, null);

                using (JsonDocument doc = JsonDocument.Parse(result.StandardOutput))
                {
                    JsonElement root = doc.RootElement;

                    double duration = 0;
                    if (root.TryGetProperty("format", out var fmt) &&
                        fmt.TryGetProperty("duration", out var durEl) &&
                        double.TryParse(durEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0)
                        duration = d;

                    // -select_streams V 只选非附件的视频流（封面附件不算），取第一个即可
                    if (root.TryGetProperty("streams", out var streams))
                    {
                        foreach (var el in streams.EnumerateArray())
                        {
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

                    if (nbFrames == null && fps > 0 && duration > 0)
                        nbFrames = (long)Math.Round(duration * fps);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"ffprobe帧信息读取失败：{Path.GetFileName(file)}: {ex.Message}");
            }

            return (nbFrames, fps > 0 ? fps : (double?)null);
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
