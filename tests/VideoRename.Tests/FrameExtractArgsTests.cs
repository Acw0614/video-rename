using Xunit;
using VideoRename;

namespace VideoRename.Tests
{
    public class FrameExtractArgsTests
    {
        [Theory]
        [InlineData(240, 5, true)]
        [InlineData(480, 3, false)]
        [InlineData(0, 2, false)]
        public void BuildFrameExtractArgs_UsesPngOutput(int scaleWidth, int quality, bool singleThread)
        {
            string args = FramePickForm.BuildFrameExtractArgs("test.mp4", "1.5", scaleWidth, quality, singleThread);

            Assert.Contains("-vcodec png", args);
            Assert.DoesNotContain("mjpeg", args);
            Assert.DoesNotContain("yuvj420p", args);
        }

        [Fact]
        public void BuildFrameExtractArgs_DragQuality_Has240Scale()
        {
            string args = FramePickForm.BuildFrameExtractArgs("test.mp4", "1.5", 240, 5, true);

            Assert.Contains("scale=240:-2", args);
            Assert.Contains("threads 1", args);
        }

        [Fact]
        public void BuildFrameExtractArgs_HighQuality_NoScale()
        {
            string args = FramePickForm.BuildFrameExtractArgs("test.mp4", "1.5", 0, 2);

            Assert.DoesNotContain("scale=", args);
            Assert.Contains("-vcodec png", args);
        }

        [Theory]
        [InlineData(10.880, 10.800)]
        [InlineData(10.900, 10.800)]
        [InlineData(0.100, 0.100)]
        [InlineData(0.010, 0.050)]
        public void ClampSeekSeconds_KeepsFrameInsideExtractableWindow(double seek, double expected)
        {
            Assert.Equal(expected, FramePickForm.ClampSeekSeconds(10.880, seek), 3);
        }
    }
}
