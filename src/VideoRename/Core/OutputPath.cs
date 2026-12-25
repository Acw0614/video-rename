using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VideoRename
{
    /// <summary>
    /// 剪辑/合并产物路径。正常情况「原名_trimmed.ext / 目标名_merged.ext」；
    /// 但 PotPlayer 只能绑定全路径 ≤259 字符的同名 .pbf（2026-12-25 实测：
    /// 258/259 正常，260 起静默读不到，书签像消失了一样）。源文件路径本来
    /// 就贴着上限时，加 _trimmed 后缀会把产物 pbf 顶过线——这种情况下截短
    /// 主名并加 6 位哈希后缀（按原完整文件名算，同源每次同名、异源不撞名），
    /// 把 pbf 路径压回 259 以内。没超长的产物名一点不变。
    /// </summary>
    internal static class OutputPath
    {
        internal const int MaxPbfPathLength = 259;

        internal static string Build(string sourcePath, string suffix, out bool shortened)
        {
            string dir = Path.GetDirectoryName(sourcePath);
            if (string.IsNullOrEmpty(dir)) dir = ".";
            string ext = Path.GetExtension(sourcePath);
            string stem = Path.GetFileNameWithoutExtension(sourcePath);

            string pbfPath = Path.Combine(dir, stem + suffix + ".pbf");
            shortened = pbfPath.Length > MaxPbfPathLength;
            if (!shortened)
                return Path.Combine(dir, stem + suffix + ext);

            // 截短后主名 = 原主名前段 + "_" + 6 位哈希；总长卡到 pbf 恰好 ≤259。
            string hash = ShortHash(Path.GetFileName(sourcePath));
            int fixedLength = Path.Combine(dir, "_" + hash + suffix + ".pbf").Length;
            int keep = Math.Max(1, MaxPbfPathLength - fixedLength);
            if (keep > stem.Length) keep = stem.Length;
            // 别把代理对（emoji 等）从中间劈开。
            if (keep > 1 && char.IsHighSurrogate(stem[keep - 1])) keep--;
            string shortStem = stem.Substring(0, keep) + "_" + hash;
            return Path.Combine(dir, shortStem + suffix + ext);
        }

        private static string ShortHash(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
                var sb = new StringBuilder(6);
                for (int i = 0; i < 3; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
