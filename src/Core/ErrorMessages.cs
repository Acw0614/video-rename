using System;

namespace VideoRename
{
    internal static class ErrorMessages
    {
        public static string Friendly(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "处理失败";

            string text = raw.Trim();
            if (text.Length > 240)
                text = text.Substring(0, 240);

            if (ContainsAny(text, "No such file", "No such file or directory", "找不到路径", "找不到文件"))
                return "文件不存在或已被移动";
            if (ContainsAny(text, "Permission denied", "access denied", "拒绝访问", "被占用", "正在由另一程序使用", "SharingViolation"))
                return "文件被占用，请关闭播放器或预览窗格后重试";
            if (ContainsAny(text, "No space left on device", "There is not enough space", "磁盘空间不足"))
                return "磁盘空间不足";
            if (ContainsAny(text, "Invalid data found when processing input", "moov atom not found", "Unknown header"))
                return "视频格式或编码无法识别";
            if (ContainsAny(text, "timeout", "超时"))
                return "处理超时，请重试";
            if (ContainsAny(text, "找不到 ffmpeg", "找不到 ffprobe"))
                return "未找到 ffmpeg/ffprobe，请将工具放到程序目录";

            return text;
        }

        private static bool ContainsAny(string text, params string[] values)
        {
            foreach (string value in values)
            {
                if (text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
