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

            string date = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            string newName = template
                .Replace("{size}", size)
                .Replace("{resolutionP}", resP)
                .Replace("{resolution}", res)
                .Replace("{duration}", durStr)
                .Replace("{name}", nameWithoutExt)
                .Replace("{date}", date)
                .Replace("{ext}", ext.TrimStart('.'));

            newName = Media.CleanName(newName);

            string baseNameWithoutSuffix = Regex.Replace(nameWithoutExt, @"\[[^\]]*\]\s*$", "", RegexOptions.IgnoreCase).Trim();
            baseNameWithoutSuffix = Regex.Replace(baseNameWithoutSuffix, @"【[^】]*】\s*$", "", RegexOptions.IgnoreCase).Trim();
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
