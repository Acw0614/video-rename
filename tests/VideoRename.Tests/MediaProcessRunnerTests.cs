using System;
using System.Diagnostics;
using System.Threading;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    public class MediaProcessRunnerTests
    {
        [Fact]
        public void Run_CapturesStandardOutputAndError()
        {
            MediaProcessResult result = MediaProcessRunner.Run(
                "cmd.exe",
                "/c \"echo stdout-marker & echo stderr-marker 1>&2 & exit /b 7\"",
                TimeSpan.FromSeconds(5),
                captureStandardError: true);

            Assert.Equal(7, result.ExitCode);
            Assert.False(result.TimedOut);
            Assert.False(result.Canceled);
            Assert.Contains("stdout-marker", result.StandardOutput);
            Assert.Contains("stderr-marker", result.StandardError);
        }

        [Fact]
        public void Run_WhenTimeoutExpires_KillsOwnedProcess()
        {
            Process startedProcess = null;
            var stopwatch = Stopwatch.StartNew();

            MediaProcessResult result = MediaProcessRunner.Run(
                "powershell.exe",
                "-NoProfile -Command \"Start-Sleep -Seconds 10\"",
                TimeSpan.FromMilliseconds(150),
                processStarted: process => startedProcess = Process.GetProcessById(process.Id));

            stopwatch.Stop();
            Assert.True(result.TimedOut);
            Assert.False(result.Canceled);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), "超时进程未被及时结束");
            Assert.NotNull(startedProcess);
            Assert.True(startedProcess.WaitForExit(2000), "超时后进程仍在运行");
        }

        [Fact]
        public void Run_WhenCanceled_KillsOwnedProcess()
        {
            Process startedProcess = null;
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

            MediaProcessResult result = MediaProcessRunner.Run(
                "powershell.exe",
                "-NoProfile -Command \"Start-Sleep -Seconds 10\"",
                TimeSpan.FromSeconds(10),
                cancellationToken: cancellation.Token,
                processStarted: process => startedProcess = Process.GetProcessById(process.Id));

            Assert.True(result.Canceled);
            Assert.False(result.TimedOut);
            Assert.NotNull(startedProcess);
            Assert.True(startedProcess.WaitForExit(2000), "取消后进程仍在运行");
        }
    }
}
