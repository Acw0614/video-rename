using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VideoRename;
using Xunit;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace VideoRename.Tests
{
    // 逻辑测试（改名、封面、模板、元数据）本来就不需要真的启动 ffmpeg/ffprobe。
    // 旧做法是生成 .cmd + PowerShell 假脚本、改 PATH、写假的 .exe 桩 —— 每次调用都要
    // 一次进程冷启动（约 1 秒），49 个测试因此要跑 50 多秒，还依赖外部脚本能被执行。
    // 现在用一个内存实现顶掉 MediaProcessRunner.Current，行为对齐旧假脚本：
    //   - ffprobe：把 <视频文件>.json 原样吐到 stdout
    //   - ffmpeg ：把命令行追加到日志文件，并"生成"输出文件
    internal sealed class FakeMediaProcessRunner : IMediaProcessRunner
    {
        private static readonly string[] VideoExtensions = { ".mp4", ".mkv", ".m4v", ".mov", ".avi", ".wmv", ".flv", ".webm", ".ts" };
        private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

        private readonly string _log;
        private readonly bool _failFfmpeg;
        public int ProbeCount { get; private set; }
        // ffprobe 参数原文逐条记录：entries 写法错了（disposition.attached_pic）
        // 假 JSON 照样吐得出来，只有断言参数本身才能锁住这类回归。
        public List<string> ProbeArguments { get; } = new List<string>();

        public FakeMediaProcessRunner(string log, bool failFfmpeg)
        {
            _log = log;
            _failFfmpeg = failFfmpeg;
        }

        public MediaProcessResult Run(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            return RunAsync(fileName, arguments, timeout, captureStandardOutput, captureStandardError, cancellationToken, processStarted)
                .GetAwaiter().GetResult();
        }

        public Task<MediaProcessResult> RunAsync(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromResult(MediaProcessResult.CanceledBeforeStart());

            bool isProbe = Path.GetFileName(fileName ?? string.Empty)
                .StartsWith("ffprobe", StringComparison.OrdinalIgnoreCase);
            if (isProbe)
            {
                ProbeCount++;
                lock (ProbeArguments) ProbeArguments.Add(arguments);
            }
            return Task.FromResult(isProbe ? Probe(arguments) : Encode(arguments));
        }

        private static MediaProcessResult Probe(string arguments)
        {
            if (Environment.GetEnvironmentVariable("VideoRenameTestFfprobeFail") == "1")
                return new MediaProcessResult(1, false, false, Array.Empty<byte>(), string.Empty);

            string video = LastArgument(arguments);
            // 关键帧探测（read_intervals）回 <视频>.keyframes 的 csv 原文，
            // 没备这个文件就回空（= 探不到关键帧，段起点不吸附）。
            if (arguments != null && arguments.Contains("read_intervals"))
            {
                string keyframes = File.Exists(video + ".keyframes")
                    ? File.ReadAllText(video + ".keyframes")
                    : string.Empty;
                return new MediaProcessResult(0, false, false, Encoding.UTF8.GetBytes(keyframes), string.Empty);
            }
            string json = File.ReadAllText(video + ".json");
            return new MediaProcessResult(0, false, false, Encoding.UTF8.GetBytes(json), string.Empty);
        }

        private MediaProcessResult Encode(string arguments)
        {
            File.AppendAllText(_log, "ffmpeg " + arguments + Environment.NewLine, new UTF8Encoding(false));

            if (_failFfmpeg)
                return new MediaProcessResult(1, false, false, Array.Empty<byte>(), "fake ffmpeg failure");

            string output = LastArgument(arguments);
            string extension = Path.GetExtension(output ?? string.Empty).ToLowerInvariant();
            if (Array.IndexOf(VideoExtensions, extension) >= 0)
                File.WriteAllText(output, "fake output", new UTF8Encoding(false));
            else if (Array.IndexOf(ImageExtensions, extension) >= 0)
                File.WriteAllText(output, "fake frame", new UTF8Encoding(false));

            return new MediaProcessResult(0, false, false, Array.Empty<byte>(), string.Empty);
        }

        // 取命令行里最后一个参数，并按 Windows 规则去掉包裹的引号。
        private static string LastArgument(string arguments)
        {
            string last = null;
            var current = new StringBuilder();
            bool inQuotes = false;
            foreach (char c in arguments ?? string.Empty)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (!inQuotes && char.IsWhiteSpace(c))
                {
                    if (current.Length > 0)
                    {
                        last = current.ToString();
                        current.Clear();
                    }
                    continue;
                }
                current.Append(c);
            }
            if (current.Length > 0) last = current.ToString();
            return last;
        }
    }

    public class TestTools : IDisposable
    {
        private static readonly UTF8Encoding NoBom = new UTF8Encoding(false);
        private readonly IMediaProcessRunner savedRunner;
        private readonly FakeMediaProcessRunner fakeRunner;
        public int ProbeCount => fakeRunner.ProbeCount;
        public List<string> ProbeArguments => fakeRunner.ProbeArguments;
        private readonly int? savedRetryDelay;
        private readonly int? savedSidecarRetryDelay;

        public string Dir { get; }
        public string Ffprobe { get; }
        public string Ffmpeg { get; }
        public string FfmpegLog { get; }

        public TestTools(bool failFfmpeg = false)
        {
            Dir = Path.Combine(Path.GetTempPath(), "VideoRename.Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            FfmpegLog = Path.Combine(Dir, "ffmpeg.log");
            File.WriteAllText(FfmpegLog, string.Empty, NoBom);

            // 这两个路径只当作"工具在哪"，永远不会被真正执行（见 FakeMediaProcessRunner）。
            // MediaNaming 会 File.Exists 检查 ffprobe，所以必须是真实存在的文件。
            Ffprobe = Path.Combine(Dir, "ffprobe.stub");
            Ffmpeg = Path.Combine(Dir, "ffmpeg.stub");
            File.WriteAllText(Ffprobe, string.Empty, NoBom);
            File.WriteAllText(Ffmpeg, string.Empty, NoBom);

            savedRunner = MediaProcessRunner.Current;
            fakeRunner = new FakeMediaProcessRunner(FfmpegLog, failFfmpeg);
            MediaProcessRunner.Current = fakeRunner;

            // 文件被锁的用例会走 ReplaceWithRetry，生产节奏是 19 × 750ms ≈ 14 秒。
            savedRetryDelay = FileOperations.RetryDelayMsOverride;
            FileOperations.RetryDelayMsOverride = 1;

            // 附属文件跟随失败也走重试（生产 3 × 200ms）；测试同样压到 1ms。
            savedSidecarRetryDelay = SidecarFiles.RetryDelayMsOverride;
            SidecarFiles.RetryDelayMsOverride = 1;
        }

        public string WriteVideo(string name, string streamJson)
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllText(path, "fake video", NoBom);
            File.WriteAllText(path + ".json", streamJson, NoBom);
            return path;
        }

        public string WriteImage(string name)
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllText(path, "fake image", NoBom);
            return path;
        }

        // 附属文件测试只关心扩展名与主文件名，内容随便写点。
        public string WriteFile(string name, string content = "sidecar")
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllText(path, content, NoBom);
            return path;
        }

        public string WriteImageBytes(string name, byte[] content)
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        public string StreamJson(params StreamSpec[] streams)
        {
            return StreamJson(null, streams);
        }

        // formatDuration：ffprobe json 里 format 节的 duration，
        // 供「帧数」的 duration × 帧率 回退路径测试（MKV 常缺 nb_frames）
        public string StreamJson(double? formatDuration, params StreamSpec[] streams)
        {
            var list = new List<object>();
            foreach (var s in streams)
            {
                var stream = new Dictionary<string, object>
                {
                    ["index"] = s.Index,
                    ["codec_type"] = s.CodecType,
                    ["codec_name"] = s.CodecName,
                    ["width"] = s.Width,
                    ["height"] = s.Height
                };
                if (s.AttachedPic)
                    stream["disposition"] = new Dictionary<string, object> { ["attached_pic"] = 1 };
                if (s.NbFrames >= 0)
                    stream["nb_frames"] = s.NbFrames.ToString();
                if (!string.IsNullOrEmpty(s.AvgFrameRate))
                    stream["avg_frame_rate"] = s.AvgFrameRate;
                list.Add(stream);
            }
            var doc = new Dictionary<string, object> { ["streams"] = list };
            if (formatDuration.HasValue)
            {
                doc["format"] = new Dictionary<string, object>
                {
                    ["duration"] = formatDuration.Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                };
            }
            return JsonSerializer.Serialize(doc);
        }

        public void Dispose()
        {
            MediaProcessRunner.Current = savedRunner;
            FileOperations.RetryDelayMsOverride = savedRetryDelay;
            SidecarFiles.RetryDelayMsOverride = savedSidecarRetryDelay;
            try { Directory.Delete(Dir, true); } catch { }
        }
    }

    public sealed class StreamSpec
    {
        public int Index { get; }
        public string CodecType { get; }
        public string CodecName { get; }
        public int Width { get; }
        public int Height { get; }
        public bool AttachedPic { get; }
        // 帧数测试用：ffprobe json 里 nb_frames/avg_frame_rate 都是字符串
        public long NbFrames { get; }
        public string AvgFrameRate { get; }

        public StreamSpec(int index, string codecType, string codecName, int width = 0, int height = 0, bool attachedPic = false, long nbFrames = -1, string avgFrameRate = null)
        {
            Index = index;
            CodecType = codecType;
            CodecName = codecName;
            Width = width;
            Height = height;
            AttachedPic = attachedPic;
            NbFrames = nbFrames;
            AvgFrameRate = avgFrameRate;
        }

        public static StreamSpec Video(int index, string codecName, int width, int height, bool attachedPic = false, long nbFrames = -1, string avgFrameRate = null)
            => new StreamSpec(index, "video", codecName, width, height, attachedPic, nbFrames, avgFrameRate);

        public static StreamSpec Audio(int index, string codecName)
            => new StreamSpec(index, "audio", codecName);
    }

    // 需要碰 Form / Control 的测试统一走这里：WinForms 要求 STA 线程。
    // 断言失败会带着原始堆栈抛回调用方，不会被超时吞掉。
    internal static class UiScenario
    {
        internal static void Run(Action scenario, int timeoutSeconds = 20)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    scenario();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(timeoutSeconds)), "界面测试超时");
            if (failure != null)
                throw new Xunit.Sdk.XunitException(failure.ToString());
        }
    }
}
