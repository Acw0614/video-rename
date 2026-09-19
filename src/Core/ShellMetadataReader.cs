using System;
using System.Globalization;
using System.IO;

namespace VideoRename
{
    public static class ShellMetadataReader
    {
        public static bool ReadShellInfo(string file, out int w, out int h, out double durSec)
        {
            w = 0;
            h = 0;
            durSec = 0;
            bool success = false;

            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic folder = shell.NameSpace(Path.GetDirectoryName(file));
                dynamic item = folder.ParseName(Path.GetFileName(file));
                if (item != null)
                {
                    string details = folder.GetDetailsOf(item, 27);
                    if (!string.IsNullOrEmpty(details))
                    {
                        var parts = details.Split('x');
                        if (parts.Length >= 1 && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int width))
                            w = width;
                    }

                    details = folder.GetDetailsOf(item, 28);
                    if (!string.IsNullOrEmpty(details))
                    {
                        var parts = details.Split('x');
                        if (parts.Length >= 2 && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
                            h = height;
                        else if (parts.Length >= 1 && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int singleHeight))
                            h = singleHeight;
                    }

                    details = folder.GetDetailsOf(item, 21);
                    if (!string.IsNullOrEmpty(details))
                    {
                        var parts = details.Split(':');
                        if (parts.Length == 3 &&
                            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double hh) &&
                            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) &&
                            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double ss))
                        {
                            durSec = hh * 3600 + mm * 60 + ss;
                            success = true;
                        }
                        else if (parts.Length == 2 &&
                            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double mm2) &&
                            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ss2))
                        {
                            durSec = mm2 * 60 + ss2;
                        }
                    }

                    success = success || w > 0 || h > 0 || durSec > 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Shell元数据读取失败：{Path.GetFileName(file)} -> {ex.Message}");
            }

            return success;
        }
    }
}
