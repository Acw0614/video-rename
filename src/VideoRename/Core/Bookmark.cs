using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VideoRename
{
    /// <summary>
    /// PotPlayer 书签（.pbf）的读取、平移与写出。
    ///
    /// 格式（多文件实测）：UTF-16LE + BOM，首行 [Bookmark]，之后每行一条书签
    ///   N=&lt;时间毫秒&gt;*&lt;名称&gt;*&lt;计数&gt;*&lt;缩略图块&gt;
    /// 缩略图块内嵌 JPEG，但**不需要解析**：内部不含视频路径/文件名/哈希，
    /// PotPlayer 纯靠「同目录 + 同主文件名」绑定书签。
    ///
    /// 所以这里的策略是：时间戳之后的内容（名称、计数、块）**逐字节原样保留**，
    /// 只重写行首的时间数字 —— 不管块里是什么编码都不会碰坏。
    /// 平移规则：
    ///   - 单视频多段剪辑：段内书签按「段内偏移 + 前面各段累计时长」平移；
    ///     剪掉的头部（第一段起点之前）与段间隙、尾部之外的书签删除。
    ///   - 多视频合并：每条书签按「前面所有视频的累计时长」整体平移，不删除。
    /// </summary>
    public static class Bookmark
    {
        /// <summary>一条书签。Rest 是时间戳之后的全部内容，原样保留。</summary>
        public sealed class Entry
        {
            public long TimeMs;
            public string Rest;

            public Entry(long timeMs, string rest)
            {
                TimeMs = timeMs;
                Rest = rest ?? string.Empty;
            }

            /// <summary>标记名称：Rest 的第一个 *-字段（格式 名称*计数*缩略图块）。没起名时为空串。</summary>
            public string Name
            {
                get
                {
                    int star = Rest.IndexOf('*');
                    string name = star >= 0 ? Rest.Substring(0, star) : Rest;
                    return name.Trim();
                }
            }
        }

        /// <summary>找出与视频同目录、同主文件名（忽略大小写）的 .pbf，找不到返回 null。</summary>
        public static string FindForVideo(string videoPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(videoPath)) return null;
                string dir = Path.GetDirectoryName(videoPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
                string stem = Path.GetFileNameWithoutExtension(videoPath);
                foreach (string f in Directory.EnumerateFiles(dir, "*.pbf", SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase))
                        return f;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"书签查找失败：{ex.Message}");
            }
            return null;
        }

        /// <summary>读取 .pbf 全部书签。文件不存在、不是有效书签文件时返回空列表（不抛异常）。</summary>
        public static List<Entry> Read(string pbfPath)
        {
            var result = new List<Entry>();
            try
            {
                if (string.IsNullOrWhiteSpace(pbfPath) || !File.Exists(pbfPath)) return result;

                byte[] raw = File.ReadAllBytes(pbfPath);
                // UTF-16LE；开头若是 BOM（FF FE）会解出 \uFEFF，去掉它。
                string text = Encoding.Unicode.GetString(raw);
                if (!string.IsNullOrEmpty(text) && text[0] == '\uFEFF') text = text.Substring(1);

                foreach (string line in text.Split('\n'))
                {
                    string trimmed = line.TrimEnd('\r');
                    int eq = trimmed.IndexOf('=');
                    if (eq <= 0) continue; // [Bookmark] 头、空行、坏行

                    string head = trimmed.Substring(0, eq);
                    if (!IsAllDigits(head)) continue; // 行号必须是纯数字

                    string body = trimmed.Substring(eq + 1);
                    int star = body.IndexOf('*');
                    if (star <= 0) continue; // 没有 "时间*" 结构，跳过

                    string timeText = body.Substring(0, star);
                    if (!long.TryParse(timeText, out long timeMs)) continue;

                    result.Add(new Entry(timeMs, body.Substring(star + 1)));
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"书签读取失败：{pbfPath} {ex.Message}");
            }
            return result;
        }

        /// <summary>
        /// 单视频多段剪辑的书签平移。
        /// segments 为吸附后的段（秒，已按时间排序且不重叠），输出时间为
        /// 「段内偏移 + 前面各段累计时长」。落在被剪掉区域（首段之前、段间隙、
        /// 末段之后）的书签删除（返回 null）。
        /// </summary>
        public static Entry ShiftForTrim(Entry entry, List<Segment> segments)
        {
            if (entry == null || segments == null || segments.Count == 0) return null;

            double t = entry.TimeMs / 1000.0;
            if (t < segments[0].Start) return null; // 剪头：起点之前的书签随内容一起没了

            double cumulative = 0;
            foreach (Segment seg in segments)
            {
                if (t <= seg.End)
                {
                    if (t < seg.Start) return null; // 落在段间隙里，输出中不存在
                    return new Entry((long)Math.Round((t - seg.Start + cumulative) * 1000.0), entry.Rest);
                }
                // 累计用该段在产物中的实际时长（concat 按临时段文件时长偏移下一段，
                // 与段的源时长差一个容器偏移量）；没测到实际时长时退回源时长。
                cumulative += seg.OutputDuration > 0 ? seg.OutputDuration : seg.Duration;
            }
            return null; // 超出末段结尾（剪尾）：内容被裁掉，书签随之删除
        }

        /// <summary>多视频合并的书签平移：整条书签按累计时长整体后移，不删除。</summary>
        public static Entry ShiftForMerge(Entry entry, double cumulativeSeconds)
        {
            if (entry == null) return null;
            return new Entry(entry.TimeMs + (long)Math.Round(cumulativeSeconds * 1000.0), entry.Rest);
        }

        /// <summary>写出 .pbf（UTF-16LE + BOM），行号从 0 重新编号。返回是否成功。</summary>
        public static bool Write(string pbfPath, List<Entry> entries)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("[Bookmark]");
                for (int i = 0; i < entries.Count; i++)
                    sb.Append(i).Append('=').Append(entries[i].TimeMs).Append('*').Append(entries[i].Rest).AppendLine();

                byte[] preamble = Encoding.Unicode.GetPreamble();
                byte[] body = Encoding.Unicode.GetBytes(sb.ToString());

                byte[] all = new byte[preamble.Length + body.Length];
                Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
                Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);

                // 先写临时文件再替换：避免中途失败留下半个书签文件。
                string tmp = pbfPath + ".tmp";
                File.WriteAllBytes(tmp, all);
                File.Move(tmp, pbfPath, overwrite: true);
                Logger.Info($"书签已写出：{pbfPath}（{entries.Count} 条）");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"书签写出失败：{pbfPath} {ex.Message}");
                return false;
            }
        }

        private static bool IsAllDigits(string s)
        {
            if (s.Length == 0) return false;
            foreach (char c in s)
                if (c < '0' || c > '9') return false;
            return true;
        }
    }

    /// <summary>一个吸附后的剪辑段（秒，闭区间 [Start, End]）。</summary>
    public sealed class Segment
    {
        public double Start;
        public double End;
        /// <summary>
        /// 该段切出后在产物中占的实际时长（秒，临时段文件时长）。
        /// 0 = 未测，书签累计时退回源时长 Duration。
        /// </summary>
        public double OutputDuration;

        public Segment(double start, double end)
        {
            Start = start;
            End = end;
        }

        public double Duration => End - Start;
    }
}
