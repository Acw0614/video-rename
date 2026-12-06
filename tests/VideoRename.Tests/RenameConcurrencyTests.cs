using System.IO;
using System.Threading.Tasks;
using Xunit;
using VideoRename;

namespace VideoRename.Tests
{
    // 批量改名已改成多线程并行（见 MainForm.Run.cs 的 Parallel.ForEach）。
    // 这里锁住并行下最危险的一条：两个源文件改名后算出**同一个**目标名时，
    // 绝不能出现「两个都报成功、后一个把前一个静默覆盖」= 丢用户数据。
    //
    // 旧实现用 ReplaceWithRetry（File.Move overwrite: true），配合"先 File.Exists 判断 →
    // 再 File.Move"这两步之间不是原子的：两个线程都读到"目标不存在"，于是双双通过检查。
    // 修复用不带 overwrite 的 File.Move，由操作系统保证不覆盖。
    public class RenameConcurrencyTests
    {
        private const string Template = "{size}-{resolutionP}-{duration}";

        // a.mp4 与 a【OLD】.mp4 剥掉末尾【OLD】后基名都是 a，改名后撞成同一个目标名。
        // 两者字节数必须相同，否则 {size} 不同、目标名就不同，撞不上。
        private static (string v1, string v2) SetupSameTarget(TestTools tools)
        {
            string json = tools.StreamJson(60.0,
                StreamSpec.Video(0, "h264", 1920, 1080, nbFrames: 1800, avgFrameRate: "30/1"));
            string v1 = Path.Combine(tools.Dir, "a.mp4");
            string v2 = Path.Combine(tools.Dir, "a【OLD】.mp4");
            File.WriteAllText(v1, "CONTENT_aaaa");
            File.WriteAllText(v1 + ".json", json);
            File.WriteAllText(v2, "CONTENT_bbbb");
            File.WriteAllText(v2 + ".json", json);
            return (v1, v2);
        }

        // ── 确定性部分：直接锁住"移动"这个原语的行为 ────────────────

        [Fact]
        public void MoveWithoutOverwrite_TargetExists_DoesNotOverwriteAndKeepsSource()
        {
            using (var tools = new TestTools())
            {
                string source = Path.Combine(tools.Dir, "src.mp4");
                string dest = Path.Combine(tools.Dir, "dest.mp4");
                File.WriteAllText(source, "SOURCE");
                File.WriteAllText(dest, "TARGET");

                bool ok = FileOperations.MoveWithoutOverwrite(source, dest, out string error);

                Assert.False(ok);
                Assert.Equal("目标文件已存在", error);
                // 关键：目标内容没被覆盖，源文件也没丢。
                Assert.Equal("TARGET", File.ReadAllText(dest));
                Assert.True(File.Exists(source));
                Assert.Equal("SOURCE", File.ReadAllText(source));
            }
        }

        [Fact]
        public void MoveWithoutOverwrite_TargetFree_MovesTheFile()
        {
            using (var tools = new TestTools())
            {
                string source = Path.Combine(tools.Dir, "src.mp4");
                string dest = Path.Combine(tools.Dir, "dest.mp4");
                File.WriteAllText(source, "SOURCE");

                bool ok = FileOperations.MoveWithoutOverwrite(source, dest, out string error);

                Assert.True(ok, error);
                Assert.Null(error);
                Assert.False(File.Exists(source));
                Assert.Equal("SOURCE", File.ReadAllText(dest));
            }
        }

        // ── 竞态部分：并行下必须永远只有一个成功 ────────────────────

        [Fact]
        public async Task ProcessFile_Parallel_SameTargetName_NeverBothSucceed()
        {
            using (var tools = new TestTools())
            {
                // 竞态窗口只有"检查存在 → 移动"之间那一瞬，单次未必撞上，
                // 所以跑多轮：旧实现在多轮里几乎必然出现"两个都成功"（丢数据），
                // 修复后由操作系统保证不覆盖，永远不可能两个都成功。
                for (int round = 0; round < 30; round++)
                {
                    var (v1, v2) = SetupSameTarget(tools);
                    string expected = Path.Combine(tools.Dir,
                        MediaNaming.BuildNewName(v1, Template, out _));

                    var r1 = Task.Run(() => RenameService.ProcessFile(v1, Template));
                    var r2 = Task.Run(() => RenameService.ProcessFile(v2, Template));
                    var res1 = await r1;
                    var res2 = await r2;

                    // 两个都成功 = 后一个把前一个覆盖了 = 丢用户数据。
                    Assert.False(res1.ok && res2.ok,
                        $"第 {round} 轮：两个改名都报成功（数据被静默覆盖）。" +
                        $"r1={res1.msg} r2={res2.msg}");

                    // 失败的那个必须保留自己的源文件（不能被吞掉）。
                    var failed = res1.ok ? res2 : res1;
                    var failedSource = res1.ok ? v2 : v1;
                    if (!failed.ok)
                    {
                        Assert.True(File.Exists(failedSource),
                            $"第 {round} 轮：改名失败后源文件必须保留（实际被删了）");
                    }

                    // 成功的那个：目标文件在，内容是它自己的（没被别人的内容覆盖）。
                    var okResult = res1.ok ? res1 : res2;
                    if (okResult.ok)
                    {
                        Assert.True(File.Exists(okResult.newPath));
                        Assert.Equal(expected, okResult.newPath);
                        string content = File.ReadAllText(okResult.newPath);
                        Assert.True(content == "CONTENT_aaaa" || content == "CONTENT_bbbb",
                            $"第 {round} 轮：目标文件内容既不是 A 也不是 B（说明被覆盖了）：{content}");
                    }

                    // 清理本轮文件，下一轮重新造
                    foreach (string f in Directory.GetFiles(tools.Dir)) File.Delete(f);
                }
            }
        }

        [Fact]
        public async Task ProcessFile_Parallel_DifferentTargetNames_BothSucceed()
        {
            // 对照组：目标名不同时并行不能受影响，两个都得成功。
            using (var tools = new TestTools())
            {
                string json = tools.StreamJson(60.0,
                    StreamSpec.Video(0, "h264", 1920, 1080, nbFrames: 1800, avgFrameRate: "30/1"));
                string v1 = tools.WriteVideo("a.mp4", json);
                string v2 = tools.WriteVideo("b.mp4", json);

                var r1 = Task.Run(() => RenameService.ProcessFile(v1, Template));
                var r2 = Task.Run(() => RenameService.ProcessFile(v2, Template));
                var res1 = await r1;
                var res2 = await r2;

                Assert.True(res1.ok, res1.msg);
                Assert.True(res2.ok, res2.msg);
                Assert.True(File.Exists(res1.newPath));
                Assert.True(File.Exists(res2.newPath));
            }
        }
    }
}
