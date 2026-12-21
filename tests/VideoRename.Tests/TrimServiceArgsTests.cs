using System;
using Xunit;

namespace VideoRename.Tests
{
/// <summary>
/// TrimService 参数构造的专项测试：concat 合并命令、faststart 适用扩展名、
/// concat 清单路径转义。此前只有 NormalizeSegments 有覆盖，这三处纯函数零测试。
/// </summary>
public class TrimServiceArgsTests
{
[Theory]
[InlineData(".mp4", true)]
[InlineData(".mov", true)]
[InlineData(".m4v", true)]
[InlineData(".mkv", false)] // mkv 拒绝 +faststart 旗标
[InlineData(".avi", false)]
[InlineData(".webm", false)]
[InlineData("", false)]
public void NeedsFaststart_OnlyMp4Family(string ext, bool expected)
{
Assert.Equal(expected, TrimService.NeedsFaststart(ext));
}

[Fact]
public void BuildConcatArgs_Mp4_HasFaststartAndStreamCopy()
{
string args = TrimService.BuildConcatArgs(@"C:\tmp\list.txt", ".mp4", @"D:\out\merged.mp4");
Assert.Contains("-f concat -safe 0", args);
Assert.Contains("-c copy", args);
Assert.Contains("-movflags +faststart", args);
Assert.EndsWith("\"D:\\out\\merged.mp4\"", args);
}

[Fact]
public void BuildConcatArgs_Mkv_NoFaststart()
{
string args = TrimService.BuildConcatArgs(@"C:\tmp\list.txt", ".mkv", @"D:\out\merged.mkv");
Assert.Contains("-f concat -safe 0", args);
Assert.Contains("-c copy", args);
Assert.DoesNotContain("faststart", args);
}

[Theory]
[InlineData(@"D:\videos\clip.mp4", @"D:\videos\clip.mp4")]
[InlineData(@"D:\it's a clip.mp4", @"D:\it'\''s a clip.mp4")]
[InlineData("''", @"'\'''\''")]
[InlineData("", "")]
public void EscapeConcatPath_SingleQuotesEscaped(string path, string expected)
{
Assert.Equal(expected, TrimService.EscapeConcatPath(path));
}

[Fact]
public void EscapeConcatPath_Property_RoundTrips()
{
// 不变量：转义后把 '\'' 还原回单引号，必须与原路径逐字一致；
// 且转义结果里不存在未转义的裸单引号（concat 清单靠单引号包裹路径）。
var rng = new Random(20261221);
const string alphabet = "abcXYZ012 '._-\\/:";
for (int i = 0; i < 5000; i++)
{
int len = rng.Next(0, 40);
char[] chars = new char[len];
for (int j = 0; j < len; j++)
chars[j] = alphabet[rng.Next(alphabet.Length)];
string path = new string(chars);
string escaped = TrimService.EscapeConcatPath(path);
Assert.Equal(path, escaped.Replace("'\\''", "'"));
Assert.DoesNotContain("'", escaped.Replace("'\\''", string.Empty));
}
}
}
}
