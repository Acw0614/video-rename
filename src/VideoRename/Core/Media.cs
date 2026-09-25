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
        public static string GetStreamMappingArgs(string ffprobe, string video, out int newCoverIndex) => MediaMetadata.GetStreamMappingArgs(ffprobe, video, out newCoverIndex);
        public static double? ReadDurationSeconds(string ffprobe, string file) => MediaMetadata.ReadDurationSeconds(ffprobe, file);

        public static bool SetCover(string video, string image) => SetCover(video, image, null, null);

        public static bool SetCover(string video, string image, string ffprobeOverride, string ffmpegOverride)
        {
            string ffprobe = ffprobeOverride ?? FindTool("ffprobe.exe");
            string ffmpeg = ffmpegOverride ?? FindTool("ffmpeg.exe");
            if (ffmpeg == null) { LastError = "找不到 ffmpeg.exe"; return false; }

            string videoDir = Path.GetDirectoryName(video);
            // 临时视频必须和原视频在同一目录：同盘改名是瞬时的，
            // 放到 %TEMP%（可能在另一个盘）就会退化成复制整个文件。
            // 代价是万一上次中途崩溃会在这里留下 vc_tmp_*，所以先清一遍陈货。
            CleanStaleTempVideoFiles(videoDir);
            string tmpExt = Path.GetExtension(video);
            if (string.IsNullOrEmpty(tmpExt)) tmpExt = ".tmp";
            string tmp = Path.Combine(videoDir, $"vc_tmp_{Guid.NewGuid():N}{tmpExt}");

            string ext = Path.GetExtension(video).ToLowerInvariant();
            string args;
            if (ext == ".mkv")
            {
                // MKV uses -attach for cover art; no image input or -map 1:v:0 needed.
                // -attach copies the image bytes verbatim, so the declared MIME type
                // has to match the actual image data. The selected-frame cover is PNG
                // data (FramePickForm extracts to PNG) while its temp file is named
                // .jpg, so declaring image/jpeg unconditionally produced a cover that
                // no reader could decode.
                string coverMime = CoverMimeType(image);
                args = string.Format("-y -fflags +genpts -i \"{0}\" -c copy -attach \"{1}\" -metadata:s:t mimetype={2} -metadata:s:t filename=cover.{3} \"{4}\"",
                    video, image, coverMime, CoverMimeExtension(coverMime), tmp);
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

        // Cover art is stored as a Matroska attachment, so the MIME type declared in
        // the metadata must describe the bytes that are actually attached. Detect the
        // format from the file content first (the file name cannot be trusted: the
        // selected-frame cover is PNG data inside a *.jpg temp file), and only fall
        // back to the extension when the header is not recognized.
        private static string CoverMimeType(string image)
        {
            try
            {
                using (FileStream fs = File.OpenRead(image))
                {
                    byte[] head = new byte[12];
                    int n = fs.Read(head, 0, head.Length);
                    if (n >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return "image/jpeg";
                    if (n >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) return "image/png";
                    if (n >= 4 && head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x38) return "image/gif";
                    if (n >= 2 && head[0] == 0x42 && head[1] == 0x4D) return "image/bmp";
                    if (n >= 12 && head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46
                        && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50) return "image/webp";
                }
            }
            catch { }
            switch (Path.GetExtension(image).ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".bmp": return "image/bmp";
                case ".webp": return "image/webp";
                default: return "image/jpeg";
            }
        }

        private static string CoverMimeExtension(string mime)
        {
            switch (mime)
            {
                case "image/png": return "png";
                case "image/gif": return "gif";
                case "image/bmp": return "bmp";
                case "image/webp": return "webp";
                default: return "jpg";
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // 只清理本程序留在「视频所在目录」里的临时文件。
        // 不能直接调 CleanStaleTempFiles：它还会删 vc_cover_* / vframe_* / vthumb_*，
        // 那些本该在 %TEMP% 里；万一调用方正要用的封面图恰好叫这个名字就会被误删。
        // 只清 10 分钟以前的，避免删掉另一个正在进行的操作还没用完的临时文件。
        private static void CleanStaleTempVideoFiles(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                DateTime cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(10);
                foreach (var f in Directory.EnumerateFiles(directory, "vc_tmp_*.*"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(f) < cutoff) TryDeleteFile(f);
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static void CleanStaleTempFiles(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                foreach (var f in Directory.EnumerateFiles(directory, "vc_tmp_*.*")) TryDeleteFile(f);
                foreach (var f in Directory.EnumerateFiles(directory, "vframe_*.jpg")) TryDeleteFile(f);
                foreach (var f in Directory.EnumerateFiles(directory, "vc_cover_*.jpg")) TryDeleteFile(f);
                foreach (var f in Directory.EnumerateFiles(directory, "vthumb_*.jpg")) TryDeleteFile(f);
            }
            catch { }
        }

        public static string BuildNewName(string file, string template, out string skipMsg, string ffprobeOverride = null) => MediaNaming.BuildNewName(file, template, out skipMsg, ffprobeOverride);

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
