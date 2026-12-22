using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 滚动条整体隐藏后靠滚轮滚动：偏移钳制与滚轮换算锁在这里。
    public class ScrollMathTests
    {
        [Theory]
        [InlineData(0, 1000, 400, 0)]
        [InlineData(300, 1000, 400, 300)]
        [InlineData(600, 1000, 400, 600)]   // 正好到底
        [InlineData(9999, 1000, 400, 600)]  // 超底钳住
        [InlineData(-50, 1000, 400, 0)]     // 超顶钳住
        [InlineData(100, 300, 400, 0)]      // 内容不足一屏恒 0
        [InlineData(100, 0, 400, 0)]
        public void ClampOffset_ClampsToContent(int offset, int content, int viewport, int expected)
        {
            Assert.Equal(expected, ScrollMath.ClampOffset(offset, content, viewport));
        }

        [Fact]
        public void WheelDelta_OneNotchDown_ScrollsStepPixels()
        {
            int remainder = 0;
            // delta 负 = 向下滚，偏移增量为正
            Assert.Equal(84, ScrollMath.WheelOffsetDelta(-120, 84, ref remainder));
            Assert.Equal(0, remainder);
            Assert.Equal(-84, ScrollMath.WheelOffsetDelta(120, 84, ref remainder));
        }

        [Fact]
        public void WheelDelta_SmallDeltasAccumulate()
        {
            int remainder = 0;
            int total = 0;
            // 触控板碎 delta：每次 10，12 次凑满一格
            for (int i = 0; i < 12; i++)
                total += ScrollMath.WheelOffsetDelta(-10, 84, ref remainder);
            Assert.Equal(84, total);
            Assert.Equal(0, remainder);
        }

        [Fact]
        public void WheelDelta_ReverseCancelsRemainder()
        {
            int remainder = 0;
            int down = ScrollMath.WheelOffsetDelta(-10, 84, ref remainder);
            int back = ScrollMath.WheelOffsetDelta(10, 84, ref remainder);
            Assert.Equal(0, down + back);
            Assert.Equal(0, remainder);
        }
    }
}
