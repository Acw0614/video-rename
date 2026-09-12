using System;
using System.IO;
using System.Threading;

namespace VideoRename
{
    public static class FileOperations
    {
        public static string LastError { get; private set; }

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
            Exception lastEx = null;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0) Thread.Sleep(delayMs);

                try
                {
                    File.SetAttributes(destination, FileAttributes.Normal);
                    File.Move(source, destination, overwrite: true);
                    LastError = null;
                    return true;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                }

                try
                {
                    File.Delete(destination);
                    File.Move(source, destination);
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
