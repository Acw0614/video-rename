using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VideoRename
{
    internal static class TemplateTokens
    {
        public const string DEFAULT_TEMPLATE = "{size}-{resolutionP}-{duration}";

        private static readonly (string Label, string Template)[] Fields =
        {
            ("扩展名", "{ext}"),
            ("大小", "{size}"),
            ("清晰度P", "{resolutionP}"),
            ("清晰度等级", "{resolution}"),
            ("时长", "{duration}"),
            ("年月日", "{date}")
        };

        public static string[] GetFieldLabels()
        {
            string[] labels = new string[Fields.Length];
            for (int i = 0; i < Fields.Length; i++) labels[i] = Fields[i].Label;
            return labels;
        }

        public static string[] GetSeparatorLabels()
        {
            return new[] { "-", "_", "空格" };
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

            return result.Replace("空格", " ");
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

            string result = template
                .Replace("[{size}-{resolution}-{duration}]", "{size}-{resolutionP}-{duration}")
                .Replace("{{", "{")
                .Replace("}}", "}")
                .Replace("{resolution}-{duration}", "{resolutionP}-{duration}");

            result = Regex.Replace(result, @"(\{(?:name|ext|size|resolutionP|resolution|duration|date)\})(\{(?:name|ext|size|resolutionP|resolution|duration|date)\})", "-");

            // Strip trailing separators
            while (result.Length > 0 && (result[result.Length - 1] == '-' || result[result.Length - 1] == '_' || result[result.Length - 1] == ' '))
                result = result.Substring(0, result.Length - 1);

            return result;
        }
        public static string ResolveTemplate(string template, string nameWithoutExt, string ext, string size, string resolutionLevel, string resolutionP, double durationSeconds)
        {
            string date = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            string duration = FormatDuration(durationSeconds);

            if (template == null)
                return "";

            return template
                .Replace("{name}", nameWithoutExt ?? "")
                .Replace("{ext}", (ext ?? "").TrimStart('.'))
                .Replace("{size}", size ?? "")
                .Replace("{resolutionP}", resolutionP ?? "")
                .Replace("{resolution}", resolutionLevel ?? "")
                .Replace("{duration}", duration)
                .Replace("{date}", date);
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



