using System.IO;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // PotPlayer 只能绑定全路径 ≤259 字符的同名 .pbf（2026-12-25 实测）。
    // 产物名加 _trimmed/_merged 后缀把 pbf 顶过线时必须截短主名，
    // 否则书签静默失效；没超长时产物名不许变。
    public class OutputPathTests
    {
        [Fact]
        public void NormalPath_NameUnchanged()
        {
            string outPath = OutputPath.Build(@"D:\Videos\movie.mp4", "_trimmed", out bool shortened);
            Assert.False(shortened);
            Assert.Equal(@"D:\Videos\movie_trimmed.mp4", outPath);
        }

        [Fact]
        public void PbfExactly259_NotShortened()
        {
            // dir 长度 + 主名 + "_trimmed.pbf" 恰好 259：PotPlayer 能读，不截。
            string dir = @"D:\" + new string('a', 100);
            int stemLength = 259 - (dir.Length + 1) - "_trimmed.pbf".Length;
            string source = Path.Combine(dir, new string('b', stemLength) + ".mp4");
            string outPath = OutputPath.Build(source, "_trimmed", out bool shortened);
            Assert.False(shortened);
            Assert.Equal(stemLength + "_trimmed".Length,
                Path.GetFileNameWithoutExtension(outPath).Length);
        }

        [Fact]
        public void PbfOver259_ShortenedWithHash_AndPbfFits()
        {
            string dir = @"D:\" + new string('a', 100);
            string source = Path.Combine(dir, new string('b', 200) + ".mp4");
            string outPath = OutputPath.Build(source, "_trimmed", out bool shortened);
            Assert.True(shortened);
            string pbf = Path.ChangeExtension(outPath, ".pbf");
            Assert.True(pbf.Length <= 259, $"pbf 路径 {pbf.Length} 字符，仍超上限");
            Assert.EndsWith("_trimmed.mp4", outPath);
        }

        [Fact]
        public void ShortenedName_Deterministic_AndDiffersBySource()
        {
            string dir = @"D:\" + new string('a', 100);
            string a = Path.Combine(dir, new string('b', 200) + ".mp4");
            string b = Path.Combine(dir, new string('b', 199) + "c.mp4");
            string a1 = OutputPath.Build(a, "_merged", out _);
            string a2 = OutputPath.Build(a, "_merged", out _);
            string b1 = OutputPath.Build(b, "_merged", out _);
            Assert.Equal(a1, a2);       // 同源每次同名
            Assert.NotEqual(a1, b1);    // 异源靠哈希区分，不撞名
        }
    }
}
