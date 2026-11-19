using System;
using System.IO;
using System.Text.RegularExpressions;

namespace VideoRename
{
    public static class MediaNaming
    {
        public static string BuildNewName(string file, string template, out string skipMsg, string ffprobeOverride = null)
        {
            skipMsg = null;

            string ext = Path.GetExtension(file);
            string nameWithoutExt = Path.GetFileNameWithoutExtension(file);
            int w = 0;
            int h = 0;
            double durSec = 0;
            bool metaOk = false;

            string ffprobe = ffprobeOverride ?? Media.FindTool("ffprobe.exe");
            bool useFfprobe = ffprobe != null && File.Exists(ffprobe);

            if (useFfprobe)
            {
                double? dur = MediaMetadata.ReadDurationSeconds(ffprobe, file);
                if (dur.HasValue)
                {
                    durSec = dur.Value;
                    metaOk = true;
                }

                string resStr = MediaMetadata.ReadResFfprobe(ffprobe, file);
                if (!string.IsNullOrEmpty(resStr))
                {
                    var parts = resStr.Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h))
                    {
                        metaOk = true;
                    }
                    else
                    {
                        w = 0;
                        h = 0;
                    }
                }
            }

            if (!metaOk)
                metaOk = ShellMetadataReader.ReadShellInfo(file, out w, out h, out durSec);

            string size = Media.FormatSize(new FileInfo(file).Length);
            string res = Media.SimplifyRes(w, h);
            string resP = Media.FormatResolutionP(h);
            string durStr = Media.FormatDur(durSec);

            bool hasName = template.Contains("{name}");
            bool hasExt = template.Contains("{ext}");
            bool hasFrames = template.Contains("{frames}");
            bool hasFps = template.Contains("{fps}");

            // 帧信息：模板用到 {frames}/{fps} 时才跑 ffprobe——都不用的改名不付出这个代价
            string framesStr = "";
            string fpsStr = "";
            if ((hasFrames || hasFps) && useFfprobe)
            {
                var info = MediaMetadata.ReadFrameInfo(ffprobe, file);
                // 带单位让文件名自解释：帧数 2340帧、帧率 30fps（值拿不到就整体留空，不出孤零零的单位）
                if (info.Frames.HasValue)
                    framesStr = info.Frames.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "帧";
                // 帧率显示取整：30000/1001≈29.97 → 30（口径是「30帧、60帧」这类整数）
                if (info.Fps.HasValue)
                    fpsStr = ((long)Math.Round(info.Fps.Value)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "fps";
            }

            string date = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            string newName = template
                .Replace("{size}", size)
                .Replace("{resolutionP}", resP)
                .Replace("{resolution}", res)
                .Replace("{duration}", durStr)
                .Replace("{frames}", framesStr)
                .Replace("{fps}", fpsStr)
                .Replace("{name}", nameWithoutExt)
                .Replace("{date}", date)
                .Replace("{ext}", ext.TrimStart('.'));

            newName = Media.CleanName(newName);

            string baseNameWithoutSuffix = Regex.Replace(nameWithoutExt, @"\[[^\]]*\]\s*$", "", RegexOptions.IgnoreCase).Trim();
            baseNameWithoutSuffix = Regex.Replace(baseNameWithoutSuffix, @"【[^】]*】\s*$", "", RegexOptions.IgnoreCase).Trim();
            // 【】是本程序写元数据用的符号。手动改名会把旧的【…】推进名字中间
            // （如 t1.mp4【A】.mp4【B】，末尾不再是【】，只剥末尾一层永远剥不到），
            // 每处理一次就累积一组——所以剥完末尾后，把残留的【…】段全部清掉，
            // 保证处理后至多一组元数据。半角[]是用户世界的常见标记（分集号等），
            // 保持只剥末尾一层的既有行为，不动它。
            baseNameWithoutSuffix = Regex.Replace(baseNameWithoutSuffix, @"【[^】]*】", "", RegexOptions.IgnoreCase).Trim();
            baseNameWithoutSuffix = Regex.Replace(baseNameWithoutSuffix, @"…\s*$", "", RegexOptions.IgnoreCase).Trim();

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
                return finalName;

            if (finalName == Path.GetFileName(file))
            {
                skipMsg = "文件名未变化";
                return null;
            }

            return finalName + ext;
        }
    }
}
