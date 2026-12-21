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
        public void ProcessFile_Mp4CoverAndMetadataTemplate_ProbesOnce()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mp4", tools.StreamJson(
                    StreamSpec.Video(0, "h264", 1280, 720), StreamSpec.Audio(1, "aac")));
                string cover = tools.WriteImage("cover.jpg");

                RenameResult result = RenameService.ProcessFile(
                    video, "{name}-{resolutionP}", cover, tools.Ffprobe, tools.Ffmpeg);

                Assert.True(result.ok);
                Assert.Equal(1, tools.ProbeCount);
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

        [Fact]
        public void ProcessFile_WithSidecar_MovesSidecarAlongWithTheVideo()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string bookmark = tools.WriteFile("clip.pbf", "书签内容");

                RenameResult result = RenameService.ProcessFile(video, "{name}【新名】", null, tools.Ffprobe, tools.Ffmpeg);

                Assert.True(result.ok);
                Assert.False(File.Exists(bookmark));
                string moved = Path.Combine(tools.Dir, "clip【新名】.pbf");
                Assert.True(File.Exists(moved));
                Assert.Equal("书签内容", File.ReadAllText(moved));
                Assert.NotNull(result.movedSidecars);
                Assert.Single(result.movedSidecars);
                Assert.Equal(bookmark, result.movedSidecars[0].Key);
                Assert.Equal(moved, result.movedSidecars[0].Value);
                Assert.Empty(result.sidecarIssues);
            }
        }

        [Fact]
        public void ProcessFile_SidecarCannotMove_RenameStillSucceedsAndReportsIssue()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string bookmark = tools.WriteFile("clip.pbf");
                // 目标位置放一个同名目录：File.Exists 判它"不存在"（不会走"不覆盖"分支），
                // File.Move 则必然失败 —— 用它稳定地模拟"PotPlayer 正开着、书签被占用"。
                Directory.CreateDirectory(Path.Combine(tools.Dir, "clip【新名】.pbf"));

                RenameResult result = RenameService.ProcessFile(video, "{name}【新名】", null, tools.Ffprobe, tools.Ffmpeg);

                // 书签没跟上不回滚主改名（视频已按模板命名，退回去更让人困惑），
                // 但必须报出来：否则就是"看起来一切正常、书签静默失效"。
                Assert.True(result.ok);
                Assert.True(File.Exists(Path.Combine(tools.Dir, "clip【新名】.mkv")));
                Assert.Contains("clip.pbf", result.sidecarIssues);
                Assert.True(File.Exists(bookmark)); // 失败不丢原文件
            }
        }

        [Fact]
        public void ProcessFile_NameAlreadyFinal_ReturnsBeforeMovingSidecars()
        {
            // 帮助页 FAQ 依赖这个事实：视频名已经不变时，程序在这里就返回了，
            // 走不到搬附属文件那步 —— 所以"书签没跟上"之后反复点开始处理是补不上的，
            // 必须去文件夹里手动改成同名。若哪天把跟随逻辑挪到这个 return 之前，
            // 这条测试会红，FAQ 也要同步改。
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip【360p-1KB-2s】.mp4",
                    tools.StreamJson(StreamSpec.Video(0, "h264", 640, 360)));
                string orphan = tools.WriteFile("clip.pbf", "书签");

                RenameResult result = RenameService.ProcessFile(video, "{name}", null, tools.Ffprobe, tools.Ffmpeg);

                Assert.False(result.ok);
                Assert.Equal("文件名未变化", result.msg);
                Assert.True(File.Exists(orphan));
                Assert.Null(result.movedSidecars);
            }
        }

        [Fact]
        public void ProcessFile_RenameFails_LeavesSidecarUntouched()        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mkv", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string bookmark = tools.WriteFile("clip.pbf", "书签");
                File.WriteAllText(Path.Combine(tools.Dir, "clip【占用】.mkv"), "occupied");

                RenameResult result = RenameService.ProcessFile(video, "{name}【占用】", null, tools.Ffprobe, tools.Ffmpeg);

                // 主文件没改成，书签绝不能提前跟走（否则就是"书签跟了名、视频没跟"的半截状态）
                Assert.False(result.ok);
                Assert.True(File.Exists(bookmark));
                Assert.Null(result.movedSidecars);
            }
        }
    }
}
