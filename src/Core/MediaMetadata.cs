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

        public static int CountVideoStreams(string ffprobe, string file)
        {
            try
            {
                string args = string.Format("-v quiet -show_streams -show_entries stream=codec_type \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return 0;
                int count = 0;
                foreach (Match blk in Regex.Matches(result.StandardOutput, @"\[STREAM\]([\s\S]*?)\[/STREAM\]"))
                {
                    if (Regex.IsMatch(blk.Groups[1].Value, @"codec_type=video")) count++;
                }
                return count;
            }
            catch
            {
                Logger.Warn($"视频流计数失败：{Path.GetFileName(file)}");
            }

            return 0;
        }

        public static int CountStreams(string ffprobe, string file)
        {
            try
            {
                string args = string.Format("-v quiet -show_streams -show_entries stream=index \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return 0;
                int count = 0;
                foreach (Match m in Regex.Matches(result.StandardOutput, @"index=(\d+)"))
                {
                    if (m.Success) count++;
                }

                return count;
            }
            catch
            {
                Logger.Warn($"媒体流计数失败：{Path.GetFileName(file)}");
            }

            return 0;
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

        public static string ReadDurFfprobe(string ffprobe, string file)
        {
            double? d = ReadDurationSeconds(ffprobe, file);
            return d.HasValue ? TemplateTokens.FormatDuration(d.Value) : null;
        }

    }
}
