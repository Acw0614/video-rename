using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VideoRename
{
    internal sealed class MediaProcessResult
    {
        public int ExitCode { get; }
        public bool TimedOut { get; }
        public bool Canceled { get; }
        public byte[] StandardOutputBytes { get; }
        public string StandardError { get; }

        public string StandardOutput => Encoding.UTF8.GetString(StandardOutputBytes);

        public MediaProcessResult(
            int exitCode,
            bool timedOut,
            bool canceled,
            byte[] standardOutputBytes,
            string standardError)
        {
            ExitCode = exitCode;
            TimedOut = timedOut;
            Canceled = canceled;
            StandardOutputBytes = standardOutputBytes ?? Array.Empty<byte>();
            StandardError = standardError ?? string.Empty;
        }

        public static MediaProcessResult CanceledBeforeStart()
        {
            return new MediaProcessResult(-1, false, true, Array.Empty<byte>(), string.Empty);
        }
    }

    // 只为一件事存在：让测试能替换掉"真有子进程"这件事。
    // 逻辑测试（改名、封面、模板、元数据）不该为了跑通而启动 ffmpeg —— 那既慢
    // （每次一次 PowerShell/进程冷启动）又依赖外部脚本。
    internal interface IMediaProcessRunner
    {
        MediaProcessResult Run(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null);

        Task<MediaProcessResult> RunAsync(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null);
    }

    // 生产入口：调用方一律写 MediaProcessRunner.Run(...)，行为不变。
    // 只有测试会替换 Current。
    internal static class MediaProcessRunner
    {
        internal static IMediaProcessRunner Current { get; set; } = new RealMediaProcessRunner();

        public static MediaProcessResult Run(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            return Current.Run(
                fileName,
                arguments,
                timeout,
                captureStandardOutput,
                captureStandardError,
                cancellationToken,
                processStarted);
        }

        public static Task<MediaProcessResult> RunAsync(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            return Current.RunAsync(
                fileName,
                arguments,
                timeout,
                captureStandardOutput,
                captureStandardError,
                cancellationToken,
                processStarted);
        }
    }

    // 真正的实现：起子进程、读输出、管超时与取消。
    internal sealed class RealMediaProcessRunner : IMediaProcessRunner
    {
        public MediaProcessResult Run(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            return RunAsync(
                fileName,
                arguments,
                timeout,
                captureStandardOutput,
                captureStandardError,
                cancellationToken,
                processStarted).GetAwaiter().GetResult();
        }

        public async Task<MediaProcessResult> RunAsync(
            string fileName,
            string arguments,
            TimeSpan timeout,
            bool captureStandardOutput = true,
            bool captureStandardError = false,
            CancellationToken cancellationToken = default,
            Action<Process> processStarted = null)
        {
            if (cancellationToken.IsCancellationRequested)
                return MediaProcessResult.CanceledBeforeStart();

            var startInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = captureStandardOutput,
                RedirectStandardError = captureStandardError
            };
            if (captureStandardOutput)
                startInfo.StandardOutputEncoding = Encoding.UTF8;
            if (captureStandardError)
                startInfo.StandardErrorEncoding = Encoding.UTF8;

            using (Process process = new Process { StartInfo = startInfo })
            {
                if (!process.Start())
                    throw new InvalidOperationException("无法启动媒体处理进程");

                ProcessTracker.Track(process);
                processStarted?.Invoke(process);

                Task<byte[]> standardOutputTask = captureStandardOutput
                    ? ReadAllBytesAsync(process.StandardOutput.BaseStream)
                    : Task.FromResult(Array.Empty<byte>());
                Task<string> standardErrorTask = captureStandardError
                    ? process.StandardError.ReadToEndAsync()
                    : Task.FromResult(string.Empty);

                bool timedOut = false;
                bool canceled = false;
                using (var timeoutSource = new CancellationTokenSource())
                using (var waitSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token))
                {
                    if (timeout > TimeSpan.Zero)
                        timeoutSource.CancelAfter(timeout);

                    try
                    {
                        await process.WaitForExitAsync(waitSource.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        canceled = cancellationToken.IsCancellationRequested;
                        timedOut = !canceled;
                        if (timedOut)
                            Logger.Warn($"媒体处理进程超时：{Path.GetFileName(fileName)}");
                        else
                            Logger.Info($"媒体处理进程已取消：{Path.GetFileName(fileName)}");
                        KillProcessTree(process);
                        await WaitForExitAfterKillAsync(process).ConfigureAwait(false);
                    }
                }

                byte[] standardOutput = await standardOutputTask.ConfigureAwait(false);
                string standardError = await standardErrorTask.ConfigureAwait(false);
                if (!timedOut && !canceled && process.ExitCode != 0)
                    Logger.Warn($"媒体处理进程退出码异常：{Path.GetFileName(fileName)} code={process.ExitCode} stderr={standardError}");
                return new MediaProcessResult(
                    process.ExitCode,
                    timedOut,
                    canceled,
                    standardOutput,
                    standardError);
            }
        }

        private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            using (var memory = new MemoryStream())
            {
                await stream.CopyToAsync(memory).ConfigureAwait(false);
                return memory.ToArray();
            }
        }

        private static void KillProcessTree(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill();
                }
                catch
                {
                }
            }
        }

        private static async Task WaitForExitAfterKillAsync(Process process)
        {
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }
}
