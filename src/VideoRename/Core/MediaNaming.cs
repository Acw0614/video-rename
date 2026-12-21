using System;
using System.IO;
using System.Text.RegularExpressions;

namespace VideoRename
{
    public static class MediaNaming
    {
        /// <summary>模板是否需要 ffprobe 元数据（分辨率/时长/帧信息）。只用 {name}/{size}/{date}/{ext} 时不探测。</summary>
        internal static bool TemplateNeedsMetadata(string template)
        {
            return template != null &&
                (template.Contains("{resolutionP}") || template.Contains("{resolution}") ||
                 template.Contains("{duration}") || template.Contains("{frames}") || template.Contains("{fps}"));
        }

        public static string BuildNewName(string file, string template, out string skipMsg, string ffprobeOverride = null)
        {
            return BuildNewName(file, template, out skipMsg, ffprobeOverride, null);
        }

        internal static string BuildNewName(
            string file, string template, out string skipMsg, string ffprobeOverride,
            (int Width, int Height, double? Duration, long? Frames, double? Fps, bool MetaOk)? precomputedMeta)
        {
            skipMsg = null;

            string ext = Path.GetExtension(file);
            string nameWithoutExt = Path.GetFileNameWithoutExtension(file);
            int w = 0;
            int h = 0;
            double durSec = 0;
            bool metaOk = false;

            bool needsMetadata = TemplateNeedsMetadata(template);
            string ffprobe = needsMetadata && precomputedMeta == null
                ? ffprobeOverride ?? Media.FindTool("ffprobe.exe")
                : null;
            bool useFfprobe = ffprobe != null && File.Exists(ffprobe);

            // 改名元数据一次取全：分辨率/时长/帧数/帧率共用一次 ffprobe（见 ReadNameMetadata），
            // 之前是时长、分辨率、帧信息各发一次子进程
            (int Width, int Height, double? Duration, long? Frames, double? Fps, bool MetaOk) meta =
                (0, 0, null, null, null, false);
            if (precomputedMeta.HasValue)
            {
                meta = precomputedMeta.Value;
            }
            else if (useFfprobe)
            {
                meta = MediaMetadata.ReadNameMetadata(ffprobe, file);
            }
            if (needsMetadata)
            {
                w = meta.Width;
                h = meta.Height;
                if (meta.Duration.HasValue) durSec = meta.Duration.Value;
                metaOk = meta.MetaOk;
                if (!metaOk)
                    metaOk = ShellMetadataReader.ReadShellInfo(file, out w, out h, out durSec);
            }

            string size = Media.FormatSize(new FileInfo(file).Length);
            string res = Media.SimplifyRes(w, h);
            string resP = TemplateTokens.FormatResolutionP(h);
            string durStr = TemplateTokens.FormatDuration(durSec);

            bool hasName = template.Contains("{name}");
            bool hasExt = template.Contains("{ext}");
            bool hasFrames = template.Contains("{frames}");
            bool hasFps = template.Contains("{fps}");

            // 帧信息来自上面那一次探测（不再单独发 ffprobe）；模板不用 {frames}/{fps} 时值留空
            string framesStr = "";
            string fpsStr = "";
            if (hasFrames || hasFps)
            {
                // 带单位让文件名自解释：帧数 2340帧、帧率 30fps（值拿不到就整体留空，不出孤零零的单位）
                if (meta.Frames.HasValue)
                    framesStr = meta.Frames.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "帧";
                // 帧率显示取整：30000/1001≈29.97 → 30（口径是「30帧、60帧」这类整数）
                if (meta.Fps.HasValue)
                    fpsStr = ((long)Math.Round(meta.Fps.Value)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "fps";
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

            // 只有真以「.扩展名」结尾才算已带扩展名。只比对裸扩展名的话，
            // {name}-{ext} 产出的 "clip-mp4" 会被误判，文件直接丢扩展名。
            if (hasExt && ext.Length > 0 && finalName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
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
