using System;
using System.IO;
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

// ---- 参数不一致时的重编码拼接命令 ----

private static MergeProbe.Report ReencodeReport(params MergeProbe.InputSpec[] specs)
{
var report = new MergeProbe.Report();
foreach (MergeProbe.InputSpec spec in specs)
report.Inputs.Add(spec);
report.Probed = true;
report.SameParameters = false;
return report;
}

private static MergeProbe.InputSpec ReencodeSpec(string path, int videoIndex, int audioIndex, double duration = 10.0)
{
var spec = new MergeProbe.InputSpec
{
Path = path,
VideoCodec = "h264",
VideoStreamIndex = videoIndex,
Width = 720,
Height = 1280,
FrameRate = "30/1",
Duration = duration,
};
if (audioIndex >= 0)
{
spec.AudioCodec = "aac";
spec.AudioProfile = "LC";
spec.AudioStreamIndex = audioIndex;
spec.SampleRate = 44100;
spec.Channels = 2;
}
return spec;
}

[Fact]
public void BuildReencodeMergeArgs_UsesConcatFilterAndUniformOutput()
{
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\a.mp4", 0, 1),
ReencodeSpec(@"D:\v\b.mp4", 0, 1));

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

Assert.Contains("concat=n=2:v=1:a=1", args);
Assert.Contains("-c:v libx264", args);
Assert.Contains("-c:a aac", args);
Assert.Contains("-ar 44100", args);
Assert.Contains("scale=720:1280", args);
Assert.EndsWith("\"D:\\out\\merged.mp4\"", args);
// 重编码路径不能带流复制旗标。
Assert.DoesNotContain("-c copy", args);
}

[Fact]
public void BuildReencodeMergeArgs_SelectsMainStreamByAbsoluteIndex()
{
// 带封面流的文件：[0:v:0] 会选到封面流，必须用绝对索引 [0:1]。
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\a.mp4", 1, 2),
ReencodeSpec(@"D:\v\b.mp4", 1, 2));

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

Assert.Contains("[0:1]", args);
Assert.Contains("[1:1]", args);
Assert.DoesNotContain("[0:v:0]", args);
}

[Fact]
public void BuildReencodeMergeArgs_FillsSilentAudioForVideoWithoutAudio()
{
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\silent.mp4", 0, -1, duration: 3.5),
ReencodeSpec(@"D:\v\a.mp4", 0, 1));

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

// 没有音轨的输入要补 anullsrc 静音，否则 concat filter 音视频条数对不上。
Assert.Contains("anullsrc=r=44100:cl=stereo", args);
Assert.Contains("-t 3.500", args);
Assert.Contains("concat=n=2:v=1:a=1", args);
}

[Fact]
public void BuildReencodeMergeArgs_UsesFirstInputAsReference()
{
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\a.mp4", 0, 1),
ReencodeSpec(@"D:\v\b.mp4", 0, 1));
report.Inputs[0].Width = 1080;
report.Inputs[0].Height = 1920;
report.Inputs[0].FrameRate = "60/1";

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

Assert.Contains("scale=1080:1920", args);
Assert.Contains("fps=60", args);
}
[Fact]
public void BuildReencodeMergeArgs_OddReferenceDims_RoundedDownToEven()
{
// 奇数宽高不靠 ffmpeg 静默裁边：yuv420p+x264 要偶数，719 -> 718。
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\a.mp4", 0, 1),
ReencodeSpec(@"D:\v\b.mp4", 0, 1));
report.Inputs[0].Width = 719;
report.Inputs[0].Height = 1279;

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

Assert.Contains("scale=718:1278", args);
}

[Fact]
public void BuildReencodeMergeArgs_ZeroDurationSilence_NeverEmitsTZero()
{
// anullsrc -t 0 会让 concat filter 挂死到超时（实测），时长必须钳底。
MergeProbe.Report report = ReencodeReport(
ReencodeSpec(@"D:\v\silent.mp4", 0, -1, duration: 0),
ReencodeSpec(@"D:\v\a.mp4", 0, 1));

string args = TrimService.BuildReencodeMergeArgs(report, @"D:\out\merged.mp4");

Assert.DoesNotContain("-t 0.000", args);
Assert.Contains("-t 0.100", args);
}


// 段起点吸附：从 packet csv 里挑起点之前最近的关键帧。
// GOP 5 秒、请求 1810 时实际切点是 1805.023，书签慢 5 秒就是这么来的。
[Fact]
public void ParsePreviousKeyframe_PicksLastKeyframeAtOrBeforeStart()
{
string csv = "1800.023000,K__\n1801.023000,___\n1805.023000,K__\n1806.023000,___\n1810.023000,K__\n";
Assert.Equal(1805.023, TrimService.ParsePreviousKeyframe(csv, 1810).Value, 6);
// 起点正好压在关键帧上（含微秒舍入容差）就吸附到它本身。
Assert.Equal(1810.023, TrimService.ParsePreviousKeyframe(csv, 1810.023).Value, 6);
// 起点在第一个关键帧之前：探不到，不吸附。
Assert.Null(TrimService.ParsePreviousKeyframe(csv, 1799));
// 空输出 / 坏行不抛，按探不到处理。
Assert.Null(TrimService.ParsePreviousKeyframe("", 1810));
Assert.Null(TrimService.ParsePreviousKeyframe("N/A,K__\ngarbage\n", 1810));
}

// concat list 必须写在系统临时目录、条目绝对路径：ffmpeg 把 list 路径
// 当 URL 解析，用户目录含 # 时路径被截断（2026-12-25 多段剪辑 exit=-2）。
[Fact]
public void WriteConcatList_GoesToTempDir_WithAbsoluteEntries()
{
string listPath = TrimService.WriteConcatList(new[]
{
@"D:\垃圾箱\Foxy#angel\vc_trim_0.mp4",
@"D:\垃圾箱\Foxy#angel\vc_trim_1.mp4",
});
try
{
Assert.StartsWith(Path.GetTempPath(), listPath);
string text = File.ReadAllText(listPath);
Assert.Contains(@"file 'D:\垃圾箱\Foxy#angel\vc_trim_0.mp4'", text);
Assert.Contains(@"file 'D:\垃圾箱\Foxy#angel\vc_trim_1.mp4'", text);
}
finally { File.Delete(listPath); }
}

}
}
