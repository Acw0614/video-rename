using System.Collections.Generic;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    /// <summary>
    /// 合并前参数探测的专项测试：哪些差异会让「无损流复制」失败。
    ///
    /// 背景（实测）：concat 解复用器 + -c copy 只是把码流首尾相接，不重算时间戳。
    /// 各段帧长不同（1/30s vs 1/60s）时时间戳刻度对不上，写 mp4 trailer 时索引失败，
    /// ffmpeg 报「Error writing trailer: Invalid data found when processing input」——
    /// 看着像文件损坏，实际是参数不一致。音频侧同理：aac LC（1024 样本/包）与
    /// HE-AACv2（2048 样本/包）混拼会产出坏音轨。
    ///
    /// 所以合并前要先探测：一致 → 无损流复制；不一致 → 退回重编码拼接。
    /// </summary>
    public class MergeProbeTests
    {
        private static MergeProbe.InputSpec Spec(
            string path = "a.mp4",
            string videoCodec = "h264",
            int width = 720,
            int height = 1280,
            string frameRate = "30/1",
            string audioCodec = "aac",
            string audioProfile = "LC",
            int sampleRate = 44100,
            int channels = 2)
        {
            return new MergeProbe.InputSpec
            {
                Path = path,
                VideoCodec = videoCodec,
                VideoStreamIndex = 0,
                Width = width,
                Height = height,
                FrameRate = frameRate,
                AudioCodec = audioCodec,
                AudioProfile = audioProfile,
                AudioStreamIndex = 1,
                SampleRate = sampleRate,
                Channels = channels,
            };
        }

        [Fact]
        public void SameParameters_AreConsideredConsistent()
        {
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4"),
                Spec("b.mp4"),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.True(same);
            Assert.Equal(string.Empty, detail);
            Assert.Equal(string.Empty, summary);
        }

        [Fact]
        public void DifferentResolution_IsDetected()
        {
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4", width: 720, height: 1280),
                Spec("b.mp4", width: 1080, height: 1920),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("分辨率", summary);
            Assert.Contains("b.mp4", detail);
            Assert.Contains("1080x1920", detail);
        }

        [Fact]
        public void DifferentFrameRate_IsDetected()
        {
            // 实测踩过的坑：1/30s 与 1/60s 两种帧长混拼 → trailer 写入失败。
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4", frameRate: "30/1"),
                Spec("b.mp4", frameRate: "60/1"),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("帧率", summary);
            Assert.Contains("60fps", detail);
        }

        [Fact]
        public void DifferentVideoCodec_IsDetected()
        {
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4", videoCodec: "h264"),
                Spec("b.mp4", videoCodec: "hevc"),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("视频编码", summary);
            Assert.Contains("hevc", detail);
        }

        [Fact]
        public void DifferentAudioProfile_IsDetected()
        {
            // aac LC（1024 样本/包）与 HE-AACv2（2048 样本/包）混拼 → 坏音轨。
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4", audioProfile: "LC"),
                Spec("b.mp4", audioProfile: "HE-AACv2"),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("音频格式", summary);
            Assert.Contains("HE-AACv2", detail);
        }

        [Fact]
        public void DifferentSampleRate_IsDetected()
        {
            var specs = new List<MergeProbe.InputSpec>
            {
                Spec("a.mp4", sampleRate: 44100),
                Spec("b.mp4", sampleRate: 48000),
            };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("音频格式", summary);
        }

        [Fact]
        public void OneHasAudioOtherDoesNot_IsDetected()
        {
            var withAudio = Spec("a.mp4");
            var withoutAudio = Spec("b.mp4");
            withoutAudio.AudioStreamIndex = -1;
            withoutAudio.AudioCodec = string.Empty;
            withoutAudio.AudioProfile = string.Empty;

            var specs = new List<MergeProbe.InputSpec> { withAudio, withoutAudio };

            bool same = MergeProbe.DescribeDifference(specs, out string detail, out string summary);

            Assert.False(same);
            Assert.Contains("有无音轨", summary);
        }

        [Fact]
        public void SingleInput_IsAlwaysConsistent()
        {
            bool same = MergeProbe.DescribeDifference(
                new List<MergeProbe.InputSpec> { Spec() }, out string detail, out string summary);

            Assert.True(same);
            Assert.Equal(string.Empty, detail);
        }

        [Fact]
        public void EmptyList_IsAlwaysConsistent()
        {
            bool same = MergeProbe.DescribeDifference(
                new List<MergeProbe.InputSpec>(), out string detail, out string summary);

            Assert.True(same);
        }

        [Fact]
        public void ProbeWithoutFfprobe_ReportsNotProbed()
        {
            MergeProbe.Report report = MergeProbe.Probe(
                new List<string> { "a.mp4", "b.mp4" }, @"C:\不存在的\ffprobe.exe");

            // 探测不了就不能据此改走别的路径（调用方据此判断是否重编码）。
            Assert.False(report.Probed);
            Assert.Empty(report.Inputs);
        }

        [Theory]
        [InlineData("30/1", 30.0)]
        [InlineData("60/1", 60.0)]
        [InlineData("30000/1001", 29.97002997)]
        [InlineData("0/0", 0.0)]
        [InlineData("", 0.0)]
        public void ParseRational_ReadsFrameRates(string input, double expected)
        {
            Assert.Equal(expected, MergeProbe.ParseRational(input), 4);
        }

        [Fact]
        public void FormatFps_ShowsPlainNumber()
        {
            Assert.Equal("30fps", MergeProbe.FormatFps("30/1"));
            Assert.Equal("29.97fps", MergeProbe.FormatFps("30000/1001"));
            Assert.Equal(string.Empty, MergeProbe.FormatFps("0/0"));
        }
    }
}
