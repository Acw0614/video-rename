using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    // 用户报告：在时间输入栏里键入时间后，必须点到输入栏外（失焦）预览才会更新。
    // 关键点：这一组必须走**真实键盘消息**（WM_CHAR / WM_KEYDOWN）。
    // 直接调 AdjustCurrentSegment 会绕过打字这条链路，测不出用户实际遇到的行为。
    // 同 collection 串行，避免 TopMost 窗体互相抢前台焦点（见 FramePickFormCaretTests）。
    [Collection("FramePickFormUi")]
    public class FramePickFormTypingTests
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_CHAR = 0x0102;
        private const int VK_RIGHT = 0x27;

        [Fact]
        public void TypingTime_UpdatesPreviewWithoutLeavingTheField()
        {
            RunOnStaThread(TypingUpdatesPreviewScenario);
        }

        private static void TypingUpdatesPreviewScenario()
        {
            using var tools = new PipeFrameTools();
            using var form = new FramePickForm(
                "typing-preview.mp4",
                100,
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
            form.Activate();
            Application.DoEvents();

            PictureBox preview = Find<PictureBox>(form);
            TimeInputControl time = Find<TimeInputControl>(form);
            TrackBar track = Find<TrackBar>(form);
            Assert.NotNull(preview);
            Assert.NotNull(time);

            Assert.True(
                WaitUntil(() => IsRed(preview.Image), TimeSpan.FromSeconds(5)),
                "初始预览帧没有显示");

            Assert.True(time.Focus(), "时间输入控件无法获得焦点");
            Application.DoEvents();
            Assert.True(time.Focused, "测试前提失败：时间输入栏没有焦点，无法模拟打字");

            // 把光标挪到"秒"段（用户按右键或点一下时间串里的秒位）
            SendMessage(time.Handle, WM_KEYDOWN, new IntPtr(VK_RIGHT), IntPtr.Zero);
            SendMessage(time.Handle, WM_KEYDOWN, new IntPtr(VK_RIGHT), IntPtr.Zero);
            Application.DoEvents();

            // 键入 '5' → 00:00:50.000 → 50s（>=0.5s，假 ffmpeg 输出绿帧）
            SendMessage(time.Handle, WM_CHAR, new IntPtr('5'), IntPtr.Zero);
            Application.DoEvents();

            Assert.NotEqual("00:00:00.000", time.Text);

            // 3 秒是"实时"的宽松上限：真实 ffmpeg 抽帧本身要 200~400ms。
            // 而"必须点到输入栏外才更新"这种行为无论等多久都不会自己变，所以这个上限仍有鉴别力。
            Assert.True(
                WaitUntil(() => IsGreen(preview.Image), TimeSpan.FromSeconds(3)),
                $"在输入栏里键入时间后，预览没有实时更新（用户还得点到输入栏外才会更新）。"
                + $" text={time.Text} track={track.Value} focused={time.Focused}"
                + $" pixel={ReadCenterPixel(preview.Image)}");

            // 全程没离开过输入栏：这条断言把"实时"这个要求写进测试里
            Assert.True(time.Focused, "输入过程中焦点不该离开时间输入栏");

            form.Close();
            Application.DoEvents();
        }

        private static void RunOnStaThread(Action scenario)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    scenario();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "打字实时预览测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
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

        private static T Find<T>(Control parent) where T : Control
        {
            foreach (Control child in parent.Controls)
            {
                if (child is T match)
                    return match;

                T nested = Find<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
