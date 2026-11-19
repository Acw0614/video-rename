using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    // 见 FramePickFormCaretTests：同 collection 串行，避免多个 TopMost 窗体互相抢前台焦点。
    [Collection("FramePickFormUi")]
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

        [Fact]
        public void TypingContinuously_ShowsUpdatedFrameBeforeInputStops()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    RunTypingPreviewScenario();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "连续输入时的预览测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
        }

        // 回归：以前时间栏每改一次就把 400ms 防抖"重启"，所以只要用户不停手（比如按住 ↑ 调毫秒），
        // 预览就永远不生成。现在改成节流 + 合并式生成，输入过程中就必须能看到更新。
        private static void RunTypingPreviewScenario()
        {
            using var tools = new PipeFrameTools();
            using var form = new FramePickForm(
                "typing-preview.mp4",
                3,
                "typing-preview.mp4",
                tools.Ffmpeg)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(40, 40),
                ShowInTaskbar = false,
                TopMost = true
            };

            form.Show();
            Application.DoEvents();

            PictureBox preview = FindControl<PictureBox>(form);
            TimeInputControl time = FindControl<TimeInputControl>(form);
            Assert.NotNull(preview);
            Assert.NotNull(time);

            Assert.True(
                WaitUntil(() => IsRed(preview.Image), TimeSpan.FromSeconds(5)),
                "初始预览帧没有显示");

            // 起点 0.400s（<0.5s，假 ffmpeg 输出红帧），然后每 100ms 把毫秒 +100，
            // 一路推到 >=0.5s 就该出现绿帧 —— 全程不松手。
            time.SetValue(0.4);
            time.CurrentSegment = 3;

            bool updatedWhileInputting = false;
            for (int i = 0; i < 20 && !updatedWhileInputting; i++)
            {
                time.AdjustCurrentSegment(1, 100);
                Application.DoEvents();
                if (WaitUntil(() => IsGreen(preview.Image), TimeSpan.FromMilliseconds(90)))
                    updatedWhileInputting = true;
                Thread.Sleep(10);
            }

            Assert.True(updatedWhileInputting, "连续调整时间期间预览始终没有更新（生成被反复取消）");

            form.Close();
            Application.DoEvents();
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
    }
}
