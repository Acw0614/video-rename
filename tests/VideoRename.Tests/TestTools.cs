using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using VideoRename;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace VideoRename.Tests
{
    public class TestTools : IDisposable
    {
        private static readonly UTF8Encoding NoBom = new UTF8Encoding(false);
        private readonly string savedPath;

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
            Environment.SetEnvironmentVariable("VideoRenameTestFfmpegLog", FfmpegLog);

            // .cmd wrappers so Process.Start("ffprobe.cmd", args) works directly
            Ffprobe = Path.Combine(Dir, "ffprobe.cmd");
            Ffmpeg = Path.Combine(Dir, "ffmpeg.cmd");
            string ffprobePs1 = Path.Combine(Dir, "ffprobe.ps1");
            string ffmpegPs1 = Path.Combine(Dir, "ffmpeg.ps1");
            File.WriteAllText(ffprobePs1, FfprobeScript, NoBom);
            File.WriteAllText(ffmpegPs1, FfmpegScript, NoBom);
            string ffprobeWrapper = "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0ffprobe.ps1\" %*\r\n";
            string ffmpegWrapper = "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0ffmpeg.ps1\" %*\r\n";
            File.WriteAllText(Ffprobe, ffprobeWrapper, NoBom);
            File.WriteAllText(Ffmpeg, ffmpegWrapper, NoBom);
            // .exe stubs so Media.FindTool("ffprobe.exe") discovers them in PATH
            File.WriteAllText(Path.Combine(Dir, "ffprobe.exe"), ffprobeWrapper, NoBom);
            File.WriteAllText(Path.Combine(Dir, "ffmpeg.exe"), ffmpegWrapper, NoBom);

            // Prepend test dir to PATH so FindTool can locate the .exe stubs
            savedPath = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", Dir + ";" + savedPath);

            if (failFfmpeg)
                Environment.SetEnvironmentVariable("VideoRenameTestFfmpegFail", "1");
        }

        private const string FfprobeScript = @"
$video = $args[$args.Length - 1]
if ($env:VideoRenameTestFfprobeFail -eq '1') { exit 1 }
$jsonFile = $video + '.json'
$json = Get-Content -Path $jsonFile -Raw
[Console]::Out.Write($json)
exit 0
";

        private const string FfmpegScript = @"
$log = $env:VideoRenameTestFfmpegLog
if ($log) { Add-Content -Path $log -Value ('ffmpeg ' + ($args -join ' ')) }
if ($env:VideoRenameTestFfmpegFail -eq '1') { exit 1 }
$output = $args[$args.Length - 1]
if ($output -match '\.(mp4|mkv|m4v|mov|avi|wmv|flv|webm|ts)$') { [IO.File]::WriteAllText($output, 'fake output') }
elseif ($output -match '\.(jpg|jpeg|png|bmp)$') { [IO.File]::WriteAllText($output, 'fake frame') }
exit 0
";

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

        public string StreamJson(params StreamSpec[] streams)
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
                list.Add(stream);
            }
            var doc = new Dictionary<string, object> { ["streams"] = list };
            return JsonSerializer.Serialize(doc);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("VideoRenameTestFfmpegFail", null);
            Environment.SetEnvironmentVariable("VideoRenameTestFfprobeFail", null);
            Environment.SetEnvironmentVariable("PATH", savedPath);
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

        public StreamSpec(int index, string codecType, string codecName, int width = 0, int height = 0, bool attachedPic = false)
        {
            Index = index;
            CodecType = codecType;
            CodecName = codecName;
            Width = width;
            Height = height;
            AttachedPic = attachedPic;
        }

        public static StreamSpec Video(int index, string codecName, int width, int height, bool attachedPic = false)
            => new StreamSpec(index, "video", codecName, width, height, attachedPic);

        public static StreamSpec Audio(int index, string codecName)
            => new StreamSpec(index, "audio", codecName);
    }
}
