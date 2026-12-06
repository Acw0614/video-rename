using System;
using System.IO;
using System.Threading;

namespace VideoRename
{
    public static class FileOperations
    {
        public static string LastError { get; private set; }

        // 重试间隔。生产代码不动它（用调用方传的 delayMs）；
        // 测试把它设成 1 毫秒，免得为一个"注定失败"（文件被锁）的用例白等十几秒。
        internal static int? RetryDelayMsOverride { get; set; }

        public static bool ReplaceWithRetry(string source, string destination, int attempts = 15, int delayMs = 500)
        {
            int delay = RetryDelayMsOverride ?? delayMs;
            Exception lastEx = null;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0) Thread.Sleep(delay);

             try
             {
                 if (File.Exists(destination))
                    File.SetAttributes(destination, FileAttributes.Normal);
                File.Move(source, destination, overwrite: true);
                 LastError = null;
                 return true;
             }
                catch (Exception ex)
                {
                    lastEx = ex;
                }
            }

            LastError = $"{lastEx?.GetType().Name}: {lastEx?.Message}";
            return false;
        }

        /// <summary>
        /// 移动文件且**绝不覆盖**已存在的目标（改名专用）。
        ///
        /// 为什么不能沿用 ReplaceWithRetry（它是 overwrite: true）：
        /// 改名批量已改成多线程并行，"先 File.Exists 判断 → 再 File.Move"这两步之间不是原子的 ——
        /// 两个源文件算出同一个目标名时，两个线程都读到"目标不存在"，于是两个都报"成功"，
        /// 后一个把前一个的视频静默覆盖掉 = 丢用户数据。
        /// 用不带 overwrite 的 File.Move：目标已存在时由操作系统保证抛 IOException、绝不覆盖，
        /// 于是后一个线程干净地失败，源文件保留。
        ///
        /// 错误信息走 out 参数而不是静态 LastError：批量并行时多个线程共用一个静态字段，
        /// 读到的可能是别的线程写的错误（串台），排查时会被带偏。
        /// </summary>
        public static bool MoveWithoutOverwrite(string source, string destination, out string error, int attempts = 3, int delayMs = 200)
        {
            int delay = RetryDelayMsOverride ?? delayMs;
            Exception lastEx = null;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0) Thread.Sleep(delay);

                try
                {
                    if (!File.Exists(source))
                    {
                        // 源文件不在（别的线程刚搬走，或上一轮尝试其实已生效）：不算成功。
                        error = "源文件不存在";
                        return false;
                    }
                    // 不带 overwrite：目标已存在时抛 IOException，绝不覆盖。
                    File.Move(source, destination);
                    error = null;
                    return true;
                }
                catch (IOException)
                {
                    // 目标已存在 = 并发撞名，重试也不会消失，直接失败（源文件保留）。
                    if (File.Exists(destination))
                    {
                        error = "目标文件已存在";
                        return false;
                    }
                    // 源文件被别的程序占用（PotPlayer 正开着）：重试有意义，继续下一轮。
                    lastEx = null;
                }
                catch (UnauthorizedAccessException)
                {
                    // 同样是"被占用"，继续重试。
                    lastEx = null;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                }
            }

            error = lastEx != null
                ? $"{lastEx.GetType().Name}: {lastEx.Message}"
                : "目标文件被占用，请关闭播放器后重试";
            return false;
        }
    }
}
