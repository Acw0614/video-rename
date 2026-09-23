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
        public void BuildFrameExtractArgs_IncludesYuvj420p(int scaleWidth, int quality, bool singleThread)
        {
            string args = FramePickForm.BuildFrameExtractArgs("test.mp4", "1.5", scaleWidth, quality, singleThread);

            Assert.Contains("format=yuvj420p", args);
            Assert.Contains("pix_fmt yuvj420p", args);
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
            Assert.Contains("format=yuvj420p", args);
        }
    }
}
