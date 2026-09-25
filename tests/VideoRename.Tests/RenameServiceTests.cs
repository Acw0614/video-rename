using System.IO;
using Xunit;
using VideoRename;

namespace VideoRename.Tests
{
    // 「改名 + 套封面」是这个软件的核心业务，之前一条测试都没有。
    // 这里覆盖 ProcessFile 的每条分支：成功、封面失败、目标已存在、名字未变化、路径为空。
    public class RenameServiceTests
    {
        [Fact]
        public void ProcessFile_Success_RenamesFileAndAppliesCover()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string cover = tools.WriteImage("cover.jpg");

                RenameResult result = RenameService.ProcessFile(video, "{name}【封面】", cover, tools.Ffprobe, tools.Ffmpeg);

                string expected = Path.Combine(tools.Dir, "clip【封面】.mkv");
                Assert.True(result.ok);
                Assert.Equal(expected, result.newPath);
                Assert.True(File.Exists(expected));
                Assert.False(File.Exists(video));
                // 封面这一步确实跑过：假 ffmpeg 会把产物写成 "fake output"
                Assert.Equal("fake output", File.ReadAllText(expected));
                // MKV 走 -attach 加附件
                Assert.Contains("-attach", File.ReadAllText(tools.FfmpegLog));
            }
        }

        [Fact]
        public void ProcessFile_CoverWriteFails_ReturnsFalseAndLeavesEverythingUntouched()
        {
            using (var tools = new TestTools(failFfmpeg: true))
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080)));
                string cover = tools.WriteImage("cover.jpg");

                RenameResult result = RenameService.ProcessFile(video, "{name}【封面】", cover, tools.Ffprobe, tools.Ffmpeg);

                Assert.False(result.ok);
                Assert.Contains("封面替换失败", result.msg);
                Assert.True(File.Exists(video));
                Assert.False(File.Exists(Path.Combine(tools.Dir, "clip【封面】.mkv")));
            }
        }

        [Fact]
        public void ProcessFile_TargetNameTaken_ReturnsFalseAndKeepsOriginal()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                File.WriteAllText(Path.Combine(tools.Dir, "clip【占用】.mkv"), "occupied");

                RenameResult result = RenameService.ProcessFile(video, "{name}【占用】", null, tools.Ffprobe, tools.Ffmpeg);

                Assert.False(result.ok);
                Assert.Equal("目标文件已存在", result.msg);
                Assert.True(File.Exists(video));
            }
        }

        [Fact]
        public void ProcessFile_TemplateKeepsOriginalName_ReturnsFalse()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));

                RenameResult result = RenameService.ProcessFile(video, "{name}", null, tools.Ffprobe, tools.Ffmpeg);

                Assert.False(result.ok);
                Assert.Equal("文件名未变化", result.msg);
                Assert.True(File.Exists(video));
            }
        }

        [Fact]
        public void ProcessFile_EmptyPath_ReturnsFalse()
        {
            RenameResult result = RenameService.ProcessFile("", "{name}");

            Assert.False(result.ok);
            Assert.Equal("视频路径为空", result.msg);
        }
    }
}
