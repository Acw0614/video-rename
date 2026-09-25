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

        public static bool IsLocked(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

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
    }
}
