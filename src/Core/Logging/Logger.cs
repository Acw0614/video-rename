using System;
using System.IO;
using System.Threading;

namespace VideoRename
{
    internal enum LogLevel
    {
        Info,
        Warn,
        Error
    }

    internal static class Logger
    {
        private static readonly object SyncRoot = new object();
        private static string LogPath;

        internal static string GetLogPath()
        {
            if (LogPath == null)
                LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VideoRename.log");
            return LogPath;
        }

        internal static void Info(string message) => Write(LogLevel.Info, message);
        internal static void Warn(string message) => Write(LogLevel.Warn, message);
        internal static void Error(string message) => Write(LogLevel.Error, message);

        private static void Write(LogLevel level, string message)
        {
            try
            {
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}";
                lock (SyncRoot)
                {
                    string path = GetLogPath();
                    string directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                        Directory.CreateDirectory(directory);

                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 2_000_000)
                    {
                        string old = path + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }

                    File.AppendAllText(path, line);
                }
            }
            catch
            {
                // Logging must never break the application flow.
            }
        }
    }
}
