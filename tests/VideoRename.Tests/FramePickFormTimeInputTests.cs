using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    // 这一组必须走"窗体"这一层：控件的调整会经过 FramePickForm 的
    // ValueChanged → ApplyTimeFromSingleField → UpdateTimeDisplay 回写一次。
    // 只单测 TimeInputControl 会绕过这条回写链，漏掉"回写把结果覆盖掉"的问题。
    [Collection("FramePickFormUi")]
    public class FramePickFormTimeInputTests
    {
        [Fact]
        public void TimeInput_AtMax_PressingUp_AdvancesToNextSecond()
        {
            RunOnStaThread(RunAtMaxScenario);
        }

        private static void RunAtMaxScenario()
        {
            using var form = new FramePickForm(
                "time-input.mp4",
                60,
                "time-input.mp4",
                "missing-ffmpeg-for-test.exe")
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(40, 40),
                ShowInTaskbar = false
            };

            form.Show();
            Application.DoEvents();

            TimeInputControl time = FindControl<TimeInputControl>(form);
            Assert.NotNull(time);

            time.SetValue(0.999);
            time.CurrentSegment = 3;
            Assert.Equal("00:00:00.999", time.Text);

            time.AdjustCurrentSegment(1, 1);
            Application.DoEvents();

            Assert.Equal("00:00:01.000", time.Text);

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

            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "时间输入窗体测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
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
    }
}
