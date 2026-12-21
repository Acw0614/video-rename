using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VideoRename
{
    internal static class TemplateTokens
    {
        public const string DEFAULT_TEMPLATE = "{size}-{resolutionP}-{duration}";

        private static readonly (string Label, string Template)[] Fields =
        {
            ("大小", "{size}"),
            ("清晰度P", "{resolutionP}"),
            ("清晰度等级", "{resolution}"),
            ("时长", "{duration}"),
            ("年月日", "{date}"),
            ("帧数", "{frames}"),
            ("帧率", "{fps}")
        };

        public static string[] GetFieldLabels()
        {
            string[] labels = new string[Fields.Length];
            for (int i = 0; i < Fields.Length; i++) labels[i] = Fields[i].Label;
            return labels;
        }

        public static string ToTemplate(string display)
        {
            if (string.IsNullOrWhiteSpace(display))
                return "";

            string result = display;
            foreach (var item in Fields)
            {
                result = result.Replace(item.Label, item.Template);
            }

            // ToDisplay 把 {ext} 显示成「扩展名」，这里必须认回去，
            // 不然手写进 config 的 {ext} 模板经界面一加载就变成字面文字。
            return result.Replace("扩展名", "{ext}").Replace("空格", " ");
        }

        public static string ToDisplay(string template)
        {
            if (template == null)
                return "";

            return template
                .Replace("{ext}", "扩展名")
                .Replace("{size}", "大小")
                .Replace("{resolutionP}", "清晰度P")
                .Replace("{resolution}", "清晰度等级")
                .Replace("{duration}", "时长")
                .Replace("{frames}", "帧数")
                .Replace("{fps}", "帧率")
                .Replace("{date}", "年月日");
        }

        public static string InsertField(string display, string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return display ?? "";

            string current = display ?? "";
            if (current.Length == 0)
                return label;

            // Strip trailing separators before appending
            while (current.Length > 0 && (current[current.Length - 1] == '-' || current[current.Length - 1] == '_' || current[current.Length - 1] == ' '))
                current = current.Substring(0, current.Length - 1);

            return current + "-" + label;
        }

        public static string NormalizeTemplate(string template)
        {
            if (string.IsNullOrWhiteSpace(template))
                return template ?? string.Empty;

            string result = template;
            // 循环到稳定：相邻 token 一次只能隔开一对（{size}{duration}{frames}
            // 第一遍只隔开前两个），{{ 也要多遍才收敛。规范化必须是幂等的，
            // 不然每次加载 config 模板都会再变一次。
            for (int pass = 0; pass < 10; pass++)
            {
                string next = result
                    .Replace("[{size}-{resolution}-{duration}]", "{size}-{resolutionP}-{duration}")
                    .Replace("{{", "{")
                    .Replace("}}", "}")
                    .Replace("{resolution}-{duration}", "{resolutionP}-{duration}");

                // 相邻 token 之间补分隔符。替换串必须是 $1-$2：
                // 写成 "-" 会把两个 token 一起删掉（{size}{duration} 变空模板）。
                next = Regex.Replace(next, @"(\{(?:name|ext|size|resolutionP|resolution|duration|frames|fps|date)\})(\{(?:name|ext|size|resolutionP|resolution|duration|frames|fps|date)\})", "$1-$2");

                if (next == result) break;
                result = next;
            }

            // Strip trailing separators
            while (result.Length > 0 && (result[result.Length - 1] == '-' || result[result.Length - 1] == '_' || result[result.Length - 1] == ' '))
                result = result.Substring(0, result.Length - 1);

            return result;
        }

        public static string FormatDuration(double sec)
        {
            if (sec < 0)
                sec = 0;

            int total = (int)Math.Round(sec);
            int h = total / 3600;
            int m = (total % 3600) / 60;
            int s = total % 60;

            if (h > 0)
                return string.Format(CultureInfo.InvariantCulture, "{0}h{1}m{2}s", h, m, s);
            if (m > 0)
                return string.Format(CultureInfo.InvariantCulture, "{0}m{1}s", m, s);
            return string.Format(CultureInfo.InvariantCulture, "{0}s", s);
        }

        public static string FormatResolutionP(int height)
        {
            if (height <= 0)
                return "";
            return string.Format(CultureInfo.InvariantCulture, "{0}p", height);
        }
    }
}



