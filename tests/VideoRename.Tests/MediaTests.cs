using System;
using System.IO;
using Xunit;
using VideoRename;

namespace VideoRename.Tests
{
    public class MediaTests
    {
        // 2026-12-25 回归：entries 写成 disposition.attached_pic 时 ffprobe
        // 不输出 disposition，封面流永远探不到、剪辑保封面从未执行。
        // 假 JSON 抓不住这个，必须断言探测参数本身的写法。
        [Fact]
        public void ProbeArgs_AttachedPic_UsesStreamDispositionSyntax()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("with_cover.mp4", tools.StreamJson(
                    StreamSpec.Video(0, "h264", 640, 480),
                    StreamSpec.Audio(1, "aac"),
                    StreamSpec.Video(2, "mjpeg", 320, 240, attachedPic: true)));

                Assert.Equal(2, MediaMetadata.FindCoverStreamIndex(tools.Ffprobe, video));
                MediaMetadata.ReadNameMetadata(tools.Ffprobe, video);
                MergeProbe.Probe(new System.Collections.Generic.List<string> { video }, tools.Ffprobe);

                Assert.Equal(3, tools.ProbeArguments.Count);
                foreach (string args in tools.ProbeArguments)
                {
                    Assert.Contains("stream_disposition=attached_pic", args);
                    Assert.DoesNotContain("disposition.attached_pic", args);
                }
            }
        }

        [Fact]
        public void GetStreamMappingArgs_NoCover_AddsCoverAsStreamZero()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("no_cover.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));

               string args = MediaMetadata.GetStreamMappingArgs(tools.Ffprobe, video, out int newCoverIndex);

               Assert.Equal("-map 0:0 -map 1:v:0", args);
                Assert.Equal(1, newCoverIndex);
           }
       }

       [Fact]
        public void GetStreamMappingArgs_ExistingCover_ExcludesOldCover()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("with_cover.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480), StreamSpec.Video(1, "mjpeg", 320, 240, attachedPic: true)));

               string args = MediaMetadata.GetStreamMappingArgs(tools.Ffprobe, video, out int newCoverIndex);

               Assert.Equal("-map 0:0 -map 1:v:0", args);
                Assert.Equal(1, newCoverIndex);
           }
       }

       [Fact]
        public void GetStreamMappingArgs_AudioAndVideo_KeepsAudioAndAddsCover()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("av.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480), StreamSpec.Audio(1, "aac")));

                string args = MediaMetadata.GetStreamMappingArgs(tools.Ffprobe, video, out int newCoverIndex);

                Assert.Equal("-map 0:0 -map 0:1 -map 1:v:0", args);
                Assert.Equal(1, newCoverIndex);
            }
        }

        [Fact]
        public void GetStreamMappingArgs_MultiVideoStreams_KeepsMainVideoOnly()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("multi.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 1280, 720), StreamSpec.Video(1, "mjpeg", 320, 240, attachedPic: true), StreamSpec.Video(2, "png", 32, 32)));

               string args = MediaMetadata.GetStreamMappingArgs(tools.Ffprobe, video, out int newCoverIndex);

               Assert.Equal("-map 0:0 -map 1:v:0", args);
                Assert.Equal(1, newCoverIndex);
           }
       }

       [Fact]
        public void GetStreamMappingArgs_FfprobeFailure_ReturnsNull()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("ffprobe_fail.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                Environment.SetEnvironmentVariable("VideoRenameTestFfprobeFail", "1");
                try
                {
                    string args = MediaMetadata.GetStreamMappingArgs(tools.Ffprobe, video, out int newCoverIndex);

                    Assert.Null(args);
                    Assert.Equal(-1, newCoverIndex);
                }
                finally
                {
                    Environment.SetEnvironmentVariable("VideoRenameTestFfprobeFail", null);
                }
            }
        }

        [Fact]
        public void SetCover_MkvFile_UsesAttachInsteadOfDisposition()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("cover.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string image = tools.WriteImage("cover.jpg");

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("-attach", log);
                Assert.DoesNotContain("-disposition", log);
            }
        }

        [Fact]
        public void SetCover_Mp4File_UsesDispositionNotAttach()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("cover.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string image = tools.WriteImage("cover.jpg");

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("-disposition", log);
                Assert.DoesNotContain("-attach", log);
            }
        }

        [Fact]
        public void SetCover_MkvWithExistingPngCover_UsesAttachAndSucceeds()
        {
            using (var tools = new TestTools())
            {
                // MKV with av1 main video + aac audio + png cover stream (attached_pic=0)
                string video = tools.WriteVideo("existing_cover.mkv", tools.StreamJson(
                    StreamSpec.Video(0, "av1", 1920, 1080),
                    StreamSpec.Audio(1, "aac"),
                    StreamSpec.Video(2, "png", 1920, 1080)));
                string image = tools.WriteImage("cover.jpg");

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("-attach", log);
                Assert.DoesNotContain("-disposition", log);
                Assert.DoesNotContain("-map 1:v:0", log);
                // MKV mode: only one -i for the video input, no -i for the image
                string beforeAttach = log.Split("-attach")[0];
                Assert.Equal(1, beforeAttach.Split("-i").Length - 1);
            }
        }

        // PNG magic: 89 50 4E 47 0D 0A 1A 0A + IHDR length/type
        private static readonly byte[] PngHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52 };
        // JPEG magic: FF D8 FF E0 + JFIF length/marker
        private static readonly byte[] JpegHeader = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };

        [Fact]
        public void SetCover_MkvWithPngPayload_DeclaresPngMime()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("png_cover.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string image = tools.WriteImageBytes("frame.png", PngHeader);

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("mimetype=image/png", log);
                Assert.Contains("filename=cover.png", log);
            }
        }

        [Fact]
        public void SetCover_MkvWithJpegPayload_DeclaresJpegMime()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("jpeg_cover.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string image = tools.WriteImageBytes("frame.jpg", JpegHeader);

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("mimetype=image/jpeg", log);
                Assert.Contains("filename=cover.jpg", log);
            }
        }

        [Fact]
        public void SetCover_MkvPngBytesNamedJpg_DeclaresPngMime()
        {
            // 回归：选帧封面产出的是 PNG 字节，但临时文件名是 vc_cover_*.jpg。
            // MIME 必须按内容判定；否则 MKV 里出现「PNG 数据号称 image/jpeg」，
            // ffmpeg 读取该封面流时报 "bits ... is invalid"、宽高为 0，封面等于废掉。
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("mismatch.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                string image = tools.WriteImageBytes("vc_cover_0123456789abcdef.jpg", PngHeader);

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("mimetype=image/png", log);
                Assert.Contains("filename=cover.png", log);
                Assert.DoesNotContain("mimetype=image/jpeg", log);
            }
        }

        [Fact]
        public void SetCover_MkvWithUnknownHeader_FallsBackToExtension()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("unknown.mkv", tools.StreamJson(StreamSpec.Video(0, "av1", 1920, 1080), StreamSpec.Audio(1, "aac")));
                // "fake image" has no recognizable header -> extension decides
                string image = tools.WriteImage("cover.jpg");

                Assert.True(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));

                string log = File.ReadAllText(tools.FfmpegLog);
                Assert.Contains("mimetype=image/jpeg", log);
                Assert.Contains("filename=cover.jpg", log);
            }
        }

        [Fact]
        public void SetCover_FfmpegFailure_ReturnsFalse()
        {
            using (var tools = new TestTools(failFfmpeg: true))
            {
                string video = tools.WriteVideo("ffmpeg_fail.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string image = tools.WriteImage("cover.jpg");

                Assert.False(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));
            }
        }

        [Fact]
        public void SetCover_FileLocked_ReturnsFalse()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("locked.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string image = tools.WriteImage("cover.jpg");
                using (FileStream lockStream = new FileStream(video, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Assert.False(Media.SetCover(video, image, tools.Ffprobe, tools.Ffmpeg));
                }
            }
        }

        [Fact]
        public void BuildNewName_NameOnlyTemplate_DoesNotProbe()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 640, 480)));
                string result = MediaNaming.BuildNewName(video, "{name}-x", out string skipMsg, tools.Ffprobe);
                Assert.Equal("clip-x.mp4", result);
                Assert.Null(skipMsg);
                Assert.Equal(0, tools.ProbeCount);
            }
        }

        [Fact]
        public void BuildNewName_DefaultTemplate_KeepsOriginalNamePrefixAndResolvedMetadata()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("clip.mp4", tools.StreamJson(StreamSpec.Video(0, "h264", 1280, 720)));
                File.WriteAllText(video, new string('x', 1024));

                string result = MediaNaming.BuildNewName(video, "{size}-{resolutionP}-{duration}", out string skipMsg);

                Assert.StartsWith("clip", result);
                Assert.EndsWith(".mp4", result);
                Assert.Contains("1KB", result);
                Assert.Null(skipMsg);
            }
        }
        [Fact]
        public void BuildNewName_StaleBracketsInTheMiddle_AreCleanedInsteadOfAccumulating()
        {
            // 用户报的 bug：处理一次后在改名框里粘贴完整文件名（含扩展名），
            // 文件变成 t1.mp4【A】.mp4.mp4；再处理时旧【A】被 .mp4 隔在中间剥不掉，
            // 每处理一次累积一组【】。修复后：残留【】全部清掉，输出至多一组。
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo(
                    "t1.mp4【360p-1KB-2s】.mp4【360p-1KB-2s】.mp4",
                    tools.StreamJson(StreamSpec.Video(0, "h264", 640, 360)));
                File.WriteAllText(video, new string('x', 1024));

                string result = MediaNaming.BuildNewName(video, "{resolutionP}-{size}-{duration}",
                    out string skipMsg, tools.Ffprobe);

                int groups = System.Text.RegularExpressions.Regex.Matches(result, @"【[^】]*】").Count;
                Assert.True(groups <= 1, $"应至多一组【】，实际 {groups} 组：{result}");
                Assert.EndsWith(".mp4", result);
                Assert.Null(skipMsg);
            }
        }
        [Fact]
        public void BuildNewName_FramesToken_UsesNbFramesWhenPresent()
        {
            using (var tools = new TestTools())
            {
                string video = tools.WriteVideo("frames.mp4",
                    tools.StreamJson(StreamSpec.Video(0, "h264", 640, 360, nbFrames: 2340, avgFrameRate: "50/1")));
                File.WriteAllText(video, new string('x', 1024));

                string result = MediaNaming.BuildNewName(video, "{frames}", out string skipMsg, tools.Ffprobe);

                Assert.Contains("2340帧", result);
                Assert.Null(skipMsg);
            }
        }
        [Fact]
        public void BuildNewName_FramesToken_MissingNbFrames_FallsBackToDurationTimesFrameRate()
        {
            using (var tools = new TestTools())
            {
                // MKV/Matroska 常没有 nb_frames（ffprobe 报 N/A）→ 用 duration × avg_frame_rate 估算
                string video = tools.WriteVideo("frames.mkv",
                    tools.StreamJson(2.0, StreamSpec.Video(0, "h264", 640, 360, avgFrameRate: "50/1")));
                File.WriteAllText(video, new string('x', 1024));

                string result = MediaNaming.BuildNewName(video, "{frames}", out _, tools.Ffprobe);

                // 2.000s × 50 fps = 100 帧
                Assert.Contains("100帧", result);
            }
        }
        [Fact]
        public void BuildNewName_FpsToken_UsesAvgFrameRateRoundedToInt()
        {
            using (var tools = new TestTools())
            {
                // 30000/1001 ≈ 29.97 → 显示取整 30（口径是「30帧、60帧」这类整数）
                string video = tools.WriteVideo("fps.mp4",
                    tools.StreamJson(StreamSpec.Video(0, "h264", 640, 360, nbFrames: 2340, avgFrameRate: "30000/1001")));
                File.WriteAllText(video, new string('x', 1024));

                string result = MediaNaming.BuildNewName(video, "{fps}", out _, tools.Ffprobe);

                Assert.Contains("30fps", result);
            }
        }
    }
}
