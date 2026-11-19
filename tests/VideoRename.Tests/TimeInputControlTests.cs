using Xunit;
using VideoRename;

namespace VideoRename.Tests
{
    public class TimeInputControlTests
    {
        [Fact]
        public void AdjustMilliseconds_PlainStep_ChangesBy1ms()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.0);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal(5.001, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_LargeStep_ChangesBy100ms()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.0);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(1, 100);

            Assert.Equal(5.1, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_LargeStepDown_ChangesBy100ms()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.1);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(-1, 100);

            Assert.Equal(5.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustSeconds_LargeStep_ChangesBy10s()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.0);
            ctrl.CurrentSegment = 2;

            ctrl.AdjustCurrentSegment(1, 10);

            Assert.Equal(15.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_Overflow_CarriesIntoSeconds()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.999);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal(6.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_LargeStepOverflow_KeepsRemainderAndCarries()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(5.95);
            ctrl.CurrentSegment = 3;

            // 未顶格（950 < 999）：越界部分按取模消化 —— 0.950 + 0.100 = 1.050s
            ctrl.AdjustCurrentSegment(1, 100);

            Assert.Equal(6.05, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_AtMaxWithPlainStep_RollsToNextSecond()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(0.999);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal("00:00:01.000", ctrl.Text);
        }

        [Fact]
        public void AdjustMilliseconds_AtMaxWithControlStep_AlsoRollsToNextSecond()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(0.999);
            ctrl.CurrentSegment = 3;

            // 顶格时步长无关：Ctrl+↑(-100ms) 同样是整格进位，绝不留下 099
            ctrl.AdjustCurrentSegment(1, 100);

            Assert.Equal("00:00:01.000", ctrl.Text);
        }

        [Fact]
        public void AdjustMilliseconds_BorrowAtZero_ComesFromSeconds()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(6.0);
            ctrl.CurrentSegment = 3;

            ctrl.AdjustCurrentSegment(-1, 1);

            Assert.Equal(5.999, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustMilliseconds_LargeStepBorrow_AcrossSecondBoundary()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(6.0);
            ctrl.CurrentSegment = 3;

            // 6.000 - 0.100 = 5.900
            ctrl.AdjustCurrentSegment(-1, 100);

            Assert.Equal(5.9, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustSeconds_Overflow_CarriesIntoMinutes()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(59.0);
            ctrl.CurrentSegment = 2;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal(60.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustSeconds_Overflow_PropagatesThroughMinutesIntoHours()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(3599.0);   // 00:59:59.000
            ctrl.CurrentSegment = 2;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal(3600.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustSeconds_BorrowAtZero_PropagatesThroughMinutesFromHours()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(3600.0);   // 01:00:00.000
            ctrl.CurrentSegment = 2;

            ctrl.AdjustCurrentSegment(-1, 1);

            Assert.Equal(3599.0, ctrl.GetValue(), 3);
        }

        [Fact]
        public void AdjustHours_Overflow_WrapsToZero()
        {
            var ctrl = new TimeInputControl();
            ctrl.SetValue(99 * 3600.0);   // 99:00:00.000，已是小时段上限
            ctrl.CurrentSegment = 0;

            ctrl.AdjustCurrentSegment(1, 1);

            Assert.Equal(0.0, ctrl.GetValue(), 3);
        }
    }
}
