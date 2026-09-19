using System;
using System.IO;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    public class ServiceLayerTests
    {
        [Theory]
        [InlineData("Permission denied", "文件被占用，请关闭播放器或预览窗格后重试")]
        [InlineData("No space left on device", "磁盘空间不足")]
        [InlineData("Invalid data found when processing input", "视频格式或编码无法识别")]
        [InlineData("timeout exceeded", "处理超时，请重试")]
        [InlineData("original message", "original message")]
        public void ErrorMessages_MapCommonFailuresToChineseFriendlyText(string raw, string expected)
        {
            Assert.Equal(expected, ErrorMessages.Friendly(raw));
        }

        [Fact]
        public void CleanStaleTempFiles_RemovesVFrameResidue()
        {
            string dir = Path.Combine(Path.GetTempPath(), "video-rename-clean-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "vc_tmp_aaa.mp4"), "x");
                File.WriteAllText(Path.Combine(dir, "vframe_bbb.jpg"), "x");
                File.WriteAllText(Path.Combine(dir, "keep.txt"), "x");

                Media.CleanStaleTempFiles(dir);

                Assert.False(File.Exists(Path.Combine(dir, "vc_tmp_aaa.mp4")));
                Assert.False(File.Exists(Path.Combine(dir, "vframe_bbb.jpg")));
                Assert.True(File.Exists(Path.Combine(dir, "keep.txt")));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void Logger_WritesToLogWithoutThrowing()
        {
            string logPath = Logger.GetLogPath();
            File.WriteAllText(logPath, "");
            Logger.Info("service-layer-test");

            string content = File.ReadAllText(logPath);
            Assert.Contains("service-layer-test", content);
        }
    }
}
