using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace VideoRename.Tests
{
    // 假 ffmpeg：按 -ss 参数决定输出"红帧"（<0.5s）还是"绿帧"（>=0.5s），
    // 并带一段可配置延迟，用来模拟真实 ffmpeg 抽帧耗时（200~400ms）。
    // 预览相关的测试靠它判断"界面上的图有没有换成新的那一帧"。
    internal sealed class PipeFrameTools : IDisposable
    {
        private readonly string _dir;
        private readonly string _oldDelay;
        private readonly string _oldRedPath;
        private readonly string _oldGreenPath;

        public string Ffmpeg { get; }

        public PipeFrameTools()
        {
            _dir = Path.Combine(Path.GetTempPath(), "VideoRename.LivePreview_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);

            string redPath = Path.Combine(_dir, "red.jpg");
            string greenPath = Path.Combine(_dir, "green.jpg");
            WriteFrame(redPath, Color.Red);
            WriteFrame(greenPath, Color.Lime);

            string scriptPath = Path.Combine(_dir, "ffmpeg.ps1");
            File.WriteAllText(scriptPath, FfmpegScript, new UTF8Encoding(false));

            Ffmpeg = Path.Combine(_dir, "ffmpeg.cmd");
            string escapedScriptPath = scriptPath.Replace("'", "''");
            File.WriteAllText(
                Ffmpeg,
                $"@powershell -NoProfile -ExecutionPolicy Bypass -Command \"& '{escapedScriptPath}' @args\" -- %*\r\n",
                new UTF8Encoding(false));

            _oldDelay = Environment.GetEnvironmentVariable("VideoRenameTestFrameDelayMs");
            _oldRedPath = Environment.GetEnvironmentVariable("VideoRenameTestFrameRed");
            _oldGreenPath = Environment.GetEnvironmentVariable("VideoRenameTestFrameGreen");
            Environment.SetEnvironmentVariable("VideoRenameTestFrameDelayMs", "250");
            Environment.SetEnvironmentVariable("VideoRenameTestFrameRed", redPath);
            Environment.SetEnvironmentVariable("VideoRenameTestFrameGreen", greenPath);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("VideoRenameTestFrameDelayMs", _oldDelay);
            Environment.SetEnvironmentVariable("VideoRenameTestFrameRed", _oldRedPath);
            Environment.SetEnvironmentVariable("VideoRenameTestFrameGreen", _oldGreenPath);
            try { Directory.Delete(_dir, true); } catch { }
        }

        private static void WriteFrame(string path, Color color)
        {
            using var bitmap = new Bitmap(64, 36);
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.Clear(color);
            bitmap.Save(path, ImageFormat.Jpeg);
        }

        private const string FfmpegScript = @"
$delay = 0
if ($env:VideoRenameTestFrameDelayMs) { $delay = [int]$env:VideoRenameTestFrameDelayMs }
if ($delay -gt 0) { Start-Sleep -Milliseconds $delay }

$seconds = 0.0
for ($i = 0; $i -lt $args.Length - 1; $i++) {
    if ($args[$i] -eq '-ss') {
        $seconds = [double]::Parse($args[$i + 1], [Globalization.CultureInfo]::InvariantCulture)
        break
    }
}

$framePath = if ($seconds -ge 0.5) { $env:VideoRenameTestFrameGreen } else { $env:VideoRenameTestFrameRed }
$bytes = [IO.File]::ReadAllBytes($framePath)
$stdout = [Console]::OpenStandardOutput()
$stdout.Write($bytes, 0, $bytes.Length)
$stdout.Flush()
exit 0
";
    }
}
