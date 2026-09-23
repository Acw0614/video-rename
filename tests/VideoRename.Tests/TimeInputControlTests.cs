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
    }
}
