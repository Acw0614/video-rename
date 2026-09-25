using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace VideoRename
{
    public static class Media
    {
        public delegate string ExtractFrameHandler(string video, out string error);

        public static readonly string[] VIDEO_EXT = { ".mp4", ".m4v", ".avi", ".divx", ".mkv", ".mov", ".qt", ".wmv", ".asf", ".flv", ".f4v", ".webm", ".mpeg", ".mpg", ".mpe", ".m1v", ".m2v", ".vob", ".3gp", ".3g2", ".ts", ".m2ts", ".mts", ".tp", ".trp", ".rm", ".rmvb", ".ogv", ".ogm", ".mxf", ".wtv", ".dvr-ms", ".nsv", ".dav", ".mod", ".tod", ".h264", ".h265", ".hevc", ".ivf" };
        public static readonly string[] IMAGE_EXT = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };
        public const string DEFAULT_TEMPLATE = TemplateTokens.DEFAULT_TEMPLATE;
        public static string LastError { get; private set; }

        public static string FindTool(string name)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;

            string cwd = Directory.GetCurrentDirectory();
            path = Path.Combine(cwd, name);
            if (File.Exists(path)) return path;

            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                foreach (var p in pathEnv.Split(';'))
                {
                    string fullPath = Path.Combine(p.Trim(), name);
                    if (File.Exists(fullPath)) return fullPath;
                }
            }
            return null;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024 / 1024).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "TB";
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "KB";
            return bytes + "B";
        }

        public static string FormatDur(double sec) => TemplateTokens.FormatDuration(sec);
        public static string FormatResolutionP(int h) => TemplateTokens.FormatResolutionP(h);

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

        public static string ReadResFfprobe(string ffprobe, string file) => MediaMetadata.ReadResFfprobe(ffprobe, file);
        public static int FindCoverStreamIndex(string ffprobe, string file) => MediaMetadata.FindCoverStreamIndex(ffprobe, file);
        public static int CountVideoStreams(string ffprobe, string file) => MediaMetadata.CountVideoStreams(ffprobe, file);
        public static int CountStreams(string ffprobe, string file) => MediaMetadata.CountStreams(ffprobe, file);
        public static string GetStreamMappingArgs(string ffprobe, string video, out int newCoverIndex) => MediaMetadata.GetStreamMappingArgs(ffprobe, video, out newCoverIndex);
        public static double? ReadDurationSeconds(string ffprobe, string file) => MediaMetadata.ReadDurationSeconds(ffprobe, file);
        public static string ReadDurFfprobe(string ffprobe, string file) => MediaMetadata.ReadDurFfprobe(ffprobe, file);
        public static bool ReadShellInfo(string file, out int w, out int h, out double durSec) => ShellMetadataReader.ReadShellInfo(file, out w, out h, out durSec);

        public static bool SetCover(string video, string image) => SetCover(video, image, null, null);

        public static bool SetCover(string video, string image, string ffprobeOverride, string ffmpegOverride)
        {
            string ffprobe = ffprobeOverride ?? FindTool("ffprobe.exe");
            string ffmpeg = ffmpegOverride ?? FindTool("ffmpeg.exe");
            if (ffmpeg == null) { LastError = "找不到 ffmpeg.exe"; return false; }

            string videoDir = Path.GetDirectoryName(video);
            string tmpExt = Path.GetExtension(video);
            if (string.IsNullOrEmpty(tmpExt)) tmpExt = ".tmp";
            string tmp = Path.Combine(videoDir, $"vc_tmp_{Guid.NewGuid():N}{tmpExt}");

            string ext = Path.GetExtension(video).ToLowerInvariant();
            string args;
            if (ext == ".mkv")
            {
                // MKV uses -attach for cover art; no image input or -map 1:v:0 needed
                args = string.Format("-y -fflags +genpts -i \"{0}\" -c copy -attach \"{1}\" -metadata:s:t mimetype=image/jpeg -metadata:s:t filename=cover.jpg \"{2}\"", video, image, tmp);
            }
            else
            {
                // MP4 and other containers use stream mapping + disposition
                string mapArgs = GetStreamMappingArgs(ffprobe, video, out int newCoverIndex);
                if (mapArgs == null) { LastError = "无法解析视频流信息，封面写入已取消"; return false; }
                args = string.Format("-y -fflags +genpts -i \"{0}\" -i \"{1}\" {2} -c copy -disposition:v:{3} attached_pic \"{4}\"", video, image, mapArgs, newCoverIndex, tmp);
            }
            Logger.Info($"SetCover: ext={ext} video={video} image={image} args={args}");
            try
            {
                MediaProcessResult result = MediaProcessRunner.Run(ffmpeg, args, TimeSpan.FromMinutes(30), captureStandardOutput: false, captureStandardError: true);
                Logger.Info($"SetCover: exit={result.ExitCode} timedOut={result.TimedOut} canceled={result.Canceled} stderr={result.StandardError}");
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
                        : "封面写入失败: " + ErrorMessages.Friendly(result.StandardError);
                    return false;
                }
                if (!File.Exists(tmp))
                {
                    LastError = $"ffmpeg未生成输出文件 (视频存在={File.Exists(video)} 图片存在={File.Exists(image)})";
                    return false;
                }
                Logger.Info($"SetCover: tmp exists={File.Exists(tmp)} size={new FileInfo(tmp).Length}");
                if (!FileOperations.ReplaceWithRetry(tmp, video, 20, 750))
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    LastError = $"文件替换失败: {ErrorMessages.Friendly(FileOperations.LastError)}";
                    return false;
                }
                Logger.Info($"SetCover: success");
                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tmp);
                LastError = "异常: " + ex.Message;
                return false;
            }
            finally
            {
                TryDeleteFile(tmp);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public static void CleanStaleTempFiles(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                foreach (var f in Directory.EnumerateFiles(directory, "vc_tmp_*.*")) TryDeleteFile(f);
                foreach (var f in Directory.EnumerateFiles(directory, "vframe_*.jpg")) TryDeleteFile(f);
                foreach (var f in Directory.EnumerateFiles(directory, "vc_cover_*.jpg")) TryDeleteFile(f);
            }
            catch { }
        }

        public static string BuildNewName(string file, string template, out string skipMsg) => MediaNaming.BuildNewName(file, template, out skipMsg);

        public static int RestoreAllCovers(IEnumerable<string> videos, ExtractFrameHandler extractFrame) => RestoreAllCovers(videos, extractFrame, null, null);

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
