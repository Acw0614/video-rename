using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    // 与 FramePickFormLivePreviewTests 同属一个 collection：这两个测试都要弹 TopMost 窗体抢前台焦点，
    // xUnit 默认并行跑不同测试类，会让彼此读不到自己的 hwndFocus → 随机变红。
    [Collection("FramePickFormUi")]
    public class FramePickFormCaretTests
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_CHAR = 0x0102;
        private const int VK_RIGHT = 0x27;
        private const int GUI_CARETBLINKING = 0x00000001;

        [Fact]
        public void TimeInput_WhenFocusedAndTyping_DoesNotBlinkNativeCaret()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    RunTimeInputCaretScenario();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "时间输入控件测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
        }

        private static void RunTimeInputCaretScenario()
        {
            // 注意：必须查「本测试线程」的光标状态，不能传 0。
            // GetGUIThreadInfo 的 idThread=0 表示「当前前台窗口所属的线程」——
            // 那是别的程序（用户切到浏览器/终端时）的线程，会读到别人的光标，
            // 导致本测试随机变红。本测试要验证的是：我们自己的输入框
            // 不要再画出系统光标（产品已改用自绘光标）。
            uint uiThreadId = GetCurrentThreadId();

            using (var form = new FramePickForm(
                "caret-test.mp4",
                1,
                "caret-test.mp4",
                "missing-ffmpeg-for-test.exe")
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(40, 40),
                ShowInTaskbar = false,
                TopMost = true
            })
            {
                form.Show();
                Application.DoEvents();
                form.Activate();
                Application.DoEvents();

                Control timeInput = FindByAccessibleName(form, "时间输入");
                Assert.NotNull(timeInput);
                Assert.True(timeInput.Focus(), "时间输入控件无法获得焦点");
                Application.DoEvents();

                SendMessage(timeInput.Handle, WM_KEYDOWN, new IntPtr(VK_RIGHT), IntPtr.Zero);
                SendMessage(timeInput.Handle, WM_CHAR, new IntPtr('1'), IntPtr.Zero);
                Application.DoEvents();
                Assert.NotEqual("00:00:00.000", timeInput.Text);

                Thread.Sleep(300);
                Application.DoEvents();

                var stopwatch = Stopwatch.StartNew();
                while (stopwatch.Elapsed < TimeSpan.FromMilliseconds(1600))
                {
                    Thread.Sleep(10);
                    Application.DoEvents();

                    var info = new GuiThreadInfo { cbSize = Marshal.SizeOf<GuiThreadInfo>() };
                    Assert.True(GetGUIThreadInfo(uiThreadId, ref info), "无法读取时间输入控件的插入符状态");
                    // 前提校验：必须真的取到本线程的状态，否则 hwndCaret=0 只是因为什么都没查到，
                    // 后面的断言就成了空断言（永远通过）。
                    Assert.True(info.hwndFocus != IntPtr.Zero,
                        "没取到本线程的焦点窗口（hwndFocus=0），插入符断言将失去意义");
                    Assert.True(
                        info.hwndCaret == IntPtr.Zero,
                        $"时间输入控件上出现了系统光标 hwndCaret={info.hwndCaret}");
                }

                form.Close();
                Application.DoEvents();
            }
        }

        private static Control FindByAccessibleName(Control parent, string accessibleName)
        {
            foreach (Control child in parent.Controls)
            {
                if (string.Equals(child.AccessibleName, accessibleName, StringComparison.Ordinal))
                    return child;

                Control nested = FindByAccessibleName(child, accessibleName);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo lpgui);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public Rect rcCaret;
        }
    }
}
