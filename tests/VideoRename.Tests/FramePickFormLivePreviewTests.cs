using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    public class FramePickFormLivePreviewTests
    {
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int MK_LBUTTON = 0x0001;

        [Fact]
        public void DraggingTrackBar_WhenPreviewFrameFinishes_UpdatesBeforeMouseUp()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    RunLivePreviewScenario();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "拖动实时预览测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
        }

        private static void RunLivePreviewScenario()
        {
            using var tools = new PipeFrameTools();
            using var form = new FramePickForm(
                "live-preview.mp4",
                2,
                "live-preview.mp4",
                tools.Ffmpeg)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(40, 40),
                ShowInTaskbar = false,
                TopMost = true
            };

            form.Show();
            Application.DoEvents();

            TrackBar trackBar = FindControl<TrackBar>(form);
            PictureBox preview = FindControl<PictureBox>(form);
            Assert.NotNull(trackBar);
            Assert.NotNull(preview);

            Assert.True(
                WaitUntil(() => IsRed(preview.Image), TimeSpan.FromSeconds(5)),
                "初始预览帧没有显示");

            int x = Math.Max(0, trackBar.ClientSize.Width - 12);
            int y = trackBar.ClientSize.Height / 2;
            IntPtr position = new IntPtr((y << 16) | (x & 0xffff));

            SendMessage(trackBar.Handle, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), position);
            try
            {
                Assert.True(
                    WaitUntil(() => IsGreen(preview.Image), TimeSpan.FromSeconds(4)),
                    "松开鼠标前预览图没有更新");
            }
            finally
            {
                SendMessage(trackBar.Handle, WM_LBUTTONUP, IntPtr.Zero, position);
            }

            form.Close();
            Application.DoEvents();
        }

        private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                Application.DoEvents();
                if (condition())
                    return true;
                Thread.Sleep(20);
            }

            Application.DoEvents();
            return condition();
        }

        private static bool IsRed(Image image)
        {
            Color pixel = ReadCenterPixel(image);
            return pixel.R > 180 && pixel.G < 100 && pixel.B < 100;
        }

        private static bool IsGreen(Image image)
        {
            Color pixel = ReadCenterPixel(image);
            return pixel.G > 150 && pixel.R < 100 && pixel.B < 100;
        }

        private static Color ReadCenterPixel(Image image)
        {
            if (image == null)
                return Color.Empty;

            return image is Bitmap bitmap
                ? bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2)
                : Color.Empty;
        }

        private static T FindControl<T>(Control parent) where T : Control
        {
            foreach (Control child in parent.Controls)
            {
                if (child is T match)
                    return match;

                T nested = FindControl<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private sealed class PipeFrameTools : IDisposable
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
}
