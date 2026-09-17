using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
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
                    Assert.True(GetGUIThreadInfo(0, ref info), "无法读取时间输入控件的插入符状态");
                    Assert.Equal(
                        IntPtr.Zero,
                        info.hwndCaret);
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
