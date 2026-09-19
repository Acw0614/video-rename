using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace VideoRename
{
    // ---------------- 配置存储 ----------------
    // ---------------- 重命名结果 ----------------
    public class RenameResult { public bool ok; public string msg; public string newPath; }

    // ---------------- 视频项目 ----------------
    public class VideoItem
    {
        public string path, name, status; public Color statusColor;
        public bool isImage, hasCover;
        public int width, height; public double duration;
        public string resolution, size, durationStr;
    }

    // ---------------- 媒体处理核心 ----------------
    public static class Media
    {
        public delegate string ExtractFrameHandler(string video, out string error);
        public static readonly string[] VIDEO_EXT = { ".mp4",".m4v",".avi",".divx",".mkv",".mov",".qt",".wmv",".asf",".flv",".f4v",".webm",".mpeg",".mpg",".mpe",".m1v",".m2v",".vob",".3gp",".3g2",".ts",".m2ts",".mts",".tp",".trp",".rm",".rmvb",".ogv",".ogm",".mxf",".wtv",".dvr-ms",".nsv",".dav",".mod",".tod",".h264",".h265",".hevc",".ivf" };
        public static readonly string[] IMAGE_EXT = { ".jpg",".jpeg",".png",".webp",".bmp",".gif" };

        public const string DEFAULT_TEMPLATE = TemplateTokens.DEFAULT_TEMPLATE;
        public static string LastError { get; private set; }

        public static string FindTool(string name)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;
            
            // Also check current directory
            string cwd = Directory.GetCurrentDirectory();
            path = Path.Combine(cwd, name);
            if (File.Exists(path)) return path;
            
            // Check PATH environment variable
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv)) {
                foreach (var p in pathEnv.Split(';')) {
                    string fullPath = Path.Combine(p.Trim(), name);
                    if (File.Exists(fullPath)) return fullPath;
                }
            }
            return null;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024 / 1024).ToString("0.##", CultureInfo.InvariantCulture) + "TB";
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.##", CultureInfo.InvariantCulture) + "GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.##", CultureInfo.InvariantCulture) + "MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.##", CultureInfo.InvariantCulture) + "KB";
            return bytes + "B";
        }

        public static string FormatDur(double sec)
        {
            return TemplateTokens.FormatDuration(sec);
        }

        public static string FormatResolutionP(int h)
        {
            return TemplateTokens.FormatResolutionP(h);
        }

        public static string SimplifyRes(int w, int h)
        {
            if (w >= 7680 && h >= 4320) return "8K";
            if (w >= 3840 && h >= 2160) return "4K";
            if (w >= 2560 && h >= 1440) return "QHD";
            if (w >= 1920 && h >= 1080) return "FHD";
            if (w >= 1280 && h >= 720) return "HD";
            if (w >= 720 && h >= 480) return "SD";
            if (w >= 640 && h >= 480) return "VGA";
            double ratio = (double)w / h;
            if (Math.Abs(ratio - 16.0 / 9) < 0.1) return string.Format("{0}p", h);
            if (Math.Abs(ratio - 4.0 / 3) < 0.1) return string.Format("{0}p", h);
            return string.Format("{0}x{1}", w, h);
        }

        public static string CleanName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        public static string ReadResFfprobe(string ffprobe, string file)
        {
            try {
                string args = string.Format("-v quiet -show_streams -select_streams v:0 -show_entries stream=width,height \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return null;
                var m = Regex.Match(result.StandardOutput, @"width=(\d+).*?height=(\d+)", RegexOptions.Singleline);
                if (m.Success) return string.Format("{0}x{1}", m.Groups[1].Value, m.Groups[2].Value);
            } catch { }
            return null;
        }

public static int FindCoverStreamIndex(string ffprobe, string file)
        {
            try {
                string args = string.Format("-v quiet -show_streams -show_entries stream=index:stream_disposition=attached_pic \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return -1;
                foreach (Match blk in Regex.Matches(result.StandardOutput, @"\[STREAM\]([\s\S]*?)\[/STREAM\]")) {
                    string b = blk.Groups[1].Value;
                    if (!Regex.IsMatch(b, @"attached_pic=1")) continue;
                    Match im = Regex.Match(b, @"index=(\d+)");
                    if (im.Success) {
                        int index = int.Parse(im.Groups[1].Value);
                        System.Diagnostics.Debug.WriteLine($"[FindCoverStreamIndex] file={file}, found cover at index={index}");
                        return index;
                    }
                }
            } catch { }
            System.Diagnostics.Debug.WriteLine($"[FindCoverStreamIndex] file={file}, no cover found");
            return -1;
        }

        public static int CountVideoStreams(string ffprobe, string file)
        {
            try {
                string args = string.Format("-v quiet -show_streams -show_entries stream=codec_type \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return 0;
                int count = 0;
                foreach (Match blk in Regex.Matches(result.StandardOutput, @"\[STREAM\]([\s\S]*?)\[/STREAM\]")) {
                    string b = blk.Groups[1].Value;
                    if (Regex.IsMatch(b, @"codec_type=video")) count++;
                }
                System.Diagnostics.Debug.WriteLine($"[CountVideoStreams] file={file}, videoStreamCount={count}");
                return count;
            } catch { }
            return 0;
        }

        public static int CountStreams(string ffprobe, string file)
        {
            try {
                string args = string.Format("-v quiet -show_streams -show_entries stream=index \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return 0;
                int count = 0;
                foreach (Match m in Regex.Matches(result.StandardOutput, @"index=(\d+)")) {
                    if (m.Success) count++;
                }
                return count;
            } catch { }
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
                System.Diagnostics.Debug.WriteLine($"[GetStreamInfos] Exception: {ex.Message}");
                return null;
            }
        }

        public static string GetStreamMappingArgs(string ffprobe, string video, out int newCoverIndex)
        {
            newCoverIndex = -1;

            var streams = GetStreamInfos(ffprobe, video);
            if (streams == null || streams.Count == 0) { System.Diagnostics.Debug.WriteLine("[GetStreamMappingArgs] Failed to get stream info"); return null; }

            // Find main video stream (largest area with main codec, not a cover codec)
            int mainVideoIndex = -1;
            long maxArea = 0;

            foreach (var s in streams)
            {
                if (s.CodecType != "video") continue;

                long area = (long)s.Width * s.Height;
                bool isCoverCodec = s.CodecName == "mjpeg" || s.CodecName == "png" || s.CodecName == "bmp" || s.CodecName == "gif" || s.CodecName == "webp";
                bool isMainCodec = s.CodecName == "h264" || s.CodecName == "hevc" || s.CodecName == "h265" || s.CodecName == "mpeg4" || s.CodecName == "vp9" || s.CodecName == "av1";


                // Main video: largest area with main codec, not a cover codec
                if (area > maxArea && isMainCodec && !isCoverCodec)
                {
                    maxArea = area;
                    mainVideoIndex = s.Index;
                }
                // Fallback: largest non-cover codec video
                else if (mainVideoIndex == -1 && area > maxArea && !isCoverCodec)
                {
                    maxArea = area;
                    mainVideoIndex = s.Index;
                }
            }

            // Mark all other video streams as old covers
            foreach (var s in streams)
            {
                if (s.CodecType == "video" && s.Index != mainVideoIndex)
                {
                    System.Diagnostics.Debug.WriteLine($"[GetStreamMappingArgs] Excluding old cover stream: index={s.Index}, codec={s.CodecName}, {s.Width}x{s.Height}");
                }
            }

            // Build map args
            var mapParts = new List<string>();
            int retainedVideoCount = 0;

            foreach (var s in streams)
            {
                if (s.CodecType == "video" && s.Index != mainVideoIndex)
                {
                    System.Diagnostics.Debug.WriteLine($"[GetStreamMappingArgs] Excluding old cover stream: index={s.Index}, codec={s.CodecName}, {s.Width}x{s.Height}");
                    continue;
                }

                mapParts.Add($"-map 0:{s.Index}");
                if (s.CodecType == "video") retainedVideoCount++;
            }

            if (retainedVideoCount == 0) { System.Diagnostics.Debug.WriteLine("[GetStreamMappingArgs] No main video stream found"); return null; }

            mapParts.Add("-map 1:v:0");
            newCoverIndex = retainedVideoCount;
            System.Diagnostics.Debug.WriteLine($"[GetStreamMappingArgs] newCoverIndex={newCoverIndex}, mapArgs={string.Join(" ", mapParts)}");
            return string.Join(" ", mapParts);
        }
        public static double? ReadDurationSeconds(string ffprobe, string file)
        {
            try {
                string args = string.Format("-v quiet -show_entries format=duration \"{0}\"", file);
                var result = MediaProcessRunner.Run(ffprobe, args, TimeSpan.FromSeconds(5));
                if (result.TimedOut || result.Canceled) return null;
                var match = Regex.Match(result.StandardOutput, @"duration=([\d.]+)");
                if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= 0) return d;
            } catch { }
            return null;
        }

        public static string ReadDurFfprobe(string ffprobe, string file)
        {
            double? d = ReadDurationSeconds(ffprobe, file);
            return d.HasValue ? FormatDur(d.Value) : null;
        }

        public static bool ReadShellInfo(string file, out int w, out int h, out double durSec)
        {
            w = 0; h = 0; durSec = 0;
            bool success = false;
            try {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic folder = shell.NameSpace(Path.GetDirectoryName(file));
                dynamic item = folder.ParseName(Path.GetFileName(file));
                if (item != null) {
                    string details = folder.GetDetailsOf(item, 27); // Width
                    if (!string.IsNullOrEmpty(details)) {
                        var parts = details.Split('x');
                        if (parts.Length >= 1 && int.TryParse(parts[0].Trim(), out w)) success = true;
                    }
                    details = folder.GetDetailsOf(item, 28); // Height
                    if (!string.IsNullOrEmpty(details)) {
                        var parts = details.Split('x');
                        if (parts.Length >= 2 && int.TryParse(parts[1].Trim(), out h)) success = true;
                        else if (parts.Length >= 1 && int.TryParse(parts[0].Trim(), out h)) success = true;
                    }
                    details = folder.GetDetailsOf(item, 21); // Duration
                    if (!string.IsNullOrEmpty(details)) {
                        var parts = details.Split(':');
                        if (parts.Length == 3 && double.TryParse(parts[0], out double h2) && double.TryParse(parts[1], out double m) && double.TryParse(parts[2], out double s)) {
                            durSec = h2 * 3600 + m * 60 + s;
                            success = true;
                        }
                        else if (parts.Length == 2 && double.TryParse(parts[0], out double m2) && double.TryParse(parts[1], out double s2)) {
                            durSec = m2 * 60 + s2;
                            success = true;
                        }
                    }
                }
            } catch { }
            return success;
        }

        public static bool SetCover(string video, string image)
            => SetCover(video, image, null, null);

        public static bool SetCover(string video, string image, string ffprobeOverride, string ffmpegOverride)
        {
            string ffprobe = ffprobeOverride ?? FindTool("ffprobe.exe");
            string mapArgs = GetStreamMappingArgs(ffprobe, video, out int newCoverIndex);
            if (mapArgs == null) { LastError = "无法解析视频流信息，封面写入已取消"; return false; }
            string ffmpeg = ffmpegOverride ?? FindTool("ffmpeg.exe");
            if (ffmpeg == null) { LastError = "找不到 ffmpeg.exe"; return false; }
            // Write temp file in same directory as video to avoid cross-drive move issues
            string videoDir = Path.GetDirectoryName(video);
            string tmp = Path.Combine(videoDir, $"vc_tmp_{Guid.NewGuid():N}.mp4");
            string args = string.Format("-y -fflags +genpts -i \"{0}\" -i \"{1}\" {2} -c copy -disposition:v:{3} attached_pic \"{4}\"", video, image, mapArgs, newCoverIndex, tmp);
            try {
                MediaProcessResult result = MediaProcessRunner.Run(
                    ffmpeg,
                    args,
                    TimeSpan.FromMinutes(30),
                    captureStandardError: true);
                if (result.TimedOut)
                {
                    TryDeleteFile(tmp);
                    LastError = "封面写入超时";
                    return false;
                }
                if (result.Canceled || result.ExitCode != 0)
                {
                    TryDeleteFile(tmp);
                    LastError = string.IsNullOrWhiteSpace(result.StandardError)
                        ? "封面写入失败"
                        : "封面写入失败: " + result.StandardError.Trim();
                    return false;
                }
                try
                {
                    if (File.Exists(tmp))
                    {
                        using (FileStream fs = new FileStream(tmp, FileMode.Open, FileAccess.Write))
                            fs.Flush(true);
                    }
                }
                catch
                {
                }
                if (!File.Exists(tmp)) { LastError = $"ffmpeg未生成输出文件 (视频存在={File.Exists(video)} 图片存在={File.Exists(image)})"; return false; }
                if (!FileOperations.ReplaceWithRetry(tmp, video, 20, 750))
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    LastError = $"文件替换失败: {FileOperations.LastError}";
                    return false;
                }
                LastError = null;
                return true;
            }
            catch (Exception ex) { TryDeleteFile(tmp); LastError = "异常: " + ex.Message; return false; }
            finally
            {
                // Best-effort cleanup of temp file on all exit paths
                TryDeleteFile(tmp);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // Clean up stale vc_tmp_*.mp4 files left by previous failed runs in a directory
        public static void CleanStaleTempFiles(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                foreach (var f in Directory.EnumerateFiles(directory, "vc_tmp_*.mp4"))
                {
                    TryDeleteFile(f);
                }
            }
            catch { }
        }

        public static string BuildNewName(string file, string template, out string skipMsg)
        {
            skipMsg = null;
            string ext = Path.GetExtension(file);
            string nameWithoutExt = Path.GetFileNameWithoutExtension(file);

            int w = 0, h = 0; double durSec = 0;
            bool metaOk = false;

            string ffprobe = FindTool("ffprobe.exe");
            bool useFfprobe = ffprobe != null && File.Exists(ffprobe);

            if (useFfprobe)
            {
                // Try to get duration via ffprobe
                double? dur = ReadDurationSeconds(ffprobe, file);
                if (dur.HasValue)
                {
                    durSec = dur.Value;
                    metaOk = true;
                }
                // Try to get resolution via ffprobe
                string resStr = ReadResFfprobe(ffprobe, file);
                if (!string.IsNullOrEmpty(resStr))
                {
                    // Parse resStr which is in format "widthxheight"
                    var parts = resStr.Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h))
                    {
                        metaOk = true;
                    }
                    else
                    {
                        w = 0; h = 0;
                    }
                }
            }

            // If ffprobe failed or not available, try shell
            if (!metaOk)
            {
                metaOk = ReadShellInfo(file, out w, out h, out durSec);
            }

            string size = FormatSize(new FileInfo(file).Length);
            string res = SimplifyRes(w, h);
            string resP = FormatResolutionP(h);
            string durStr = FormatDur(durSec);

            bool hasName = template.Contains("{name}");
            bool hasExt = template.Contains("{ext}");

            string date = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            string newName = template
                .Replace("{size}", size)
                .Replace("{resolutionP}", resP)
                .Replace("{resolution}", res)
                .Replace("{duration}", durStr)
                .Replace("{name}", nameWithoutExt)
                .Replace("{date}", date)
                .Replace("{ext}", ext.TrimStart('.'));

            newName = CleanName(newName);

            string baseNameWithoutSuffix = Regex.Replace(nameWithoutExt, @"\[[^\]]*\]\s*$", "", RegexOptions.IgnoreCase).Trim();
            baseNameWithoutSuffix = Regex.Replace(baseNameWithoutSuffix, @"【[^】]*】\s*$", "", RegexOptions.IgnoreCase).Trim();

           string finalName;
           if (hasName)
           {
               finalName = newName;
           }
           else
           {
                finalName = baseNameWithoutSuffix + "【" + newName + "】";
           }

            if (hasExt && finalName.EndsWith(ext.TrimStart('.'), StringComparison.OrdinalIgnoreCase))
            {
                return finalName;
            }

            if (finalName == Path.GetFileName(file)) { skipMsg = "文件名未变化"; return null; }
            return finalName + ext;
        }

        public static int RestoreAllCovers(IEnumerable<string> videos, ExtractFrameHandler extractFrame)
            => RestoreAllCovers(videos, extractFrame, null, null);

        public static int RestoreAllCovers(IEnumerable<string> videos, ExtractFrameHandler extractFrame, string ffprobeOverride, string ffmpegOverride)
        {
            int ok = 0;
            int fail = 0;
            foreach (string video in videos)
            {
                if (string.IsNullOrWhiteSpace(video))
                {
                    fail++;
                    continue;
                }

                string tmpFrame = null;
                try
                {
                    if (extractFrame == null)
                    {
                        LastError = "无法提取首帧封面";
                        fail++;
                        continue;
                    }

                    string err;
                    tmpFrame = extractFrame(video, out err);
                    if (tmpFrame == null)
                    {
                        LastError = string.IsNullOrEmpty(err) ? "提取首帧失败" : err;
                        fail++;
                        continue;
                    }

                    if (SetCover(video, tmpFrame, ffprobeOverride, ffmpegOverride))
                    {
                        ok++;
                    }
                    else
                    {
                        fail++;
                    }
                }
                catch
                {
                    fail++;
                }
                finally
                {
                    try { if (tmpFrame != null && File.Exists(tmpFrame)) File.Delete(tmpFrame); } catch { }
                }
            }

            return ok;
        }
    }
}
