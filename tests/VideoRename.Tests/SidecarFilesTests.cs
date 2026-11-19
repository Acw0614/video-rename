using System.Collections.Generic;
using System.IO;
using System.Linq;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 为什么需要这组测试：PotPlayer 的书签（.pbf）纯靠「同目录 + 同主文件名」绑定视频 ——
    // 实测 .pbf 内部不含视频路径、文件名或哈希。所以视频改名时书签不跟着走，书签就等于丢了。
    public class SidecarFilesTests
    {
        [Fact]
        public void Find_ReturnsSameStemSidecars_AndSkipsEverythingElse()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("clip.mp4");
                string bookmark = tools.WriteFile("clip.pbf");
                string subtitle = tools.WriteFile("clip.srt");
                string image = tools.WriteFile("clip.jpg");

                // 三条都不该被当成 clip.mp4 的附属文件
                tools.WriteFile("clip.mkv");   // 另一个容器：绝不能在改 clip.mp4 时被带走
                tools.WriteFile("other.pbf");  // 别的视频的书签
                tools.WriteFile("clip.txt");   // 不在白名单

                List<string> found = SidecarFiles.Find(video).Select(Path.GetFileName).ToList();

                Assert.Equal(3, found.Count);
                Assert.Contains("clip.pbf", found);
                Assert.Contains("clip.srt", found);
                Assert.Contains("clip.jpg", found);
            }
        }

        [Fact]
        public void Find_MatchesStem_CaseInsensitively()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("Clip.mp4");
                tools.WriteFile("CLIP.PBF");

                List<string> found = SidecarFiles.Find(video);

                Assert.Single(found);
                Assert.Equal("CLIP.PBF", Path.GetFileName(found[0]));
            }
        }

        [Fact]
        public void MoveAlong_RenamesEverySidecarToTheNewStem()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("clip.mp4");
                string bookmark = tools.WriteFile("clip.pbf");
                string image = tools.WriteFile("clip.png");

                string newPath = Path.Combine(tools.Dir, "clip【1080p】.mp4");
                SidecarMoveResult result = SidecarFiles.MoveAlong(video, newPath);

                Assert.False(File.Exists(bookmark));
                Assert.False(File.Exists(image));
                Assert.True(File.Exists(Path.Combine(tools.Dir, "clip【1080p】.pbf")));
                Assert.True(File.Exists(Path.Combine(tools.Dir, "clip【1080p】.png")));
                Assert.Empty(result.Issues);
                Assert.Equal(2, result.Moved.Count);
                Assert.Equal(bookmark, result.Moved[0].Key);
                Assert.Equal(Path.Combine(tools.Dir, "clip【1080p】.pbf"), result.Moved[0].Value);
            }
        }

        [Fact]
        public void MoveAlong_TargetNameTaken_SkipsWithoutOverwriting()
        {
            using (var tools = new TestTools())
            {
                tools.WriteFile("clip.mp4");
                tools.WriteFile("clip.pbf", "新书签");
                // 目标名已被别的书签占用，内容必须保持原样
                tools.WriteFile("clip【1080p】.pbf", "别人的书签");

                SidecarMoveResult result = SidecarFiles.MoveAlong(
                    Path.Combine(tools.Dir, "clip.mp4"),
                    Path.Combine(tools.Dir, "clip【1080p】.mp4"));

                Assert.Empty(result.Moved);
                Assert.Contains("clip.pbf", result.Issues);
                Assert.Equal("别人的书签", File.ReadAllText(Path.Combine(tools.Dir, "clip【1080p】.pbf")));
                Assert.True(File.Exists(Path.Combine(tools.Dir, "clip.pbf")));
            }
        }

        [Fact]
        public void MoveAlong_NoSidecars_DoesNothing()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("clip.mp4");

                SidecarMoveResult result = SidecarFiles.MoveAlong(video, Path.Combine(tools.Dir, "clipX.mp4"));

                Assert.Empty(result.Moved);
                Assert.Empty(result.Issues);
            }
        }

        [Fact]
        public void MoveAlong_MoveFails_ReportsIssueAndKeepsOtherSidecars()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteFile("clip.mp4");
                string blocked = tools.WriteFile("clip.pbf");
                string ok = tools.WriteFile("clip.srt");

                // 目标位置放一个同名目录：File.Exists 认它为"不存在"，File.Move 则必然抛异常。
                // 用它稳定地制造一次"搬不动"（真实场景是 PotPlayer 正开着、文件被占用）。
                Directory.CreateDirectory(Path.Combine(tools.Dir, "clip【1080p】.pbf"));

                SidecarMoveResult result = SidecarFiles.MoveAlong(video, Path.Combine(tools.Dir, "clip【1080p】.mp4"));

                Assert.Contains("clip.pbf", result.Issues);
                Assert.True(File.Exists(blocked));               // 失败不能把原文件弄丢
                Assert.True(File.Exists(Path.Combine(tools.Dir, "clip【1080p】.srt"))); // 其余照搬
                Assert.Empty(result.Issues.Where(n => n == "clip.srt"));
            }
        }

        [Fact]
        public void ResolvePath_ReturnsNewPathOnlyForKnownOldPath()
        {
            var moved = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(@"E:\v\a.jpg", @"E:\v\a【1080p】.jpg")
            };

            Assert.Equal(@"E:\v\a【1080p】.jpg", SidecarFiles.ResolvePath(moved, @"E:\v\a.jpg"));
            Assert.Equal(@"E:\v\cover.jpg", SidecarFiles.ResolvePath(moved, @"E:\v\cover.jpg"));
            Assert.Null(SidecarFiles.ResolvePath(moved, null));
            Assert.Equal("x", SidecarFiles.ResolvePath(null, "x"));
        }
    }
}
