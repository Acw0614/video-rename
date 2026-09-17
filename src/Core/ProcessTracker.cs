using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace VideoRename
{
    internal static class ProcessTracker
    {
        private static readonly object lockObj = new object();
        private static readonly HashSet<int> ids = new HashSet<int>();

        public static void Track(Process process)
        {
            if (process == null)
                return;

            try
            {
                lock (lockObj)
                {
                    ids.Add(process.Id);
                }
            }
            catch (InvalidOperationException)
            {
                // The process exited before it could be added.
            }
        }

        public static void KillAllTracked()
        {
            List<int> snapshot;
            lock (lockObj)
            {
                snapshot = new List<int>(ids);
                ids.Clear();
            }

            foreach (int id in snapshot)
            {
                try
                {
                    using Process process = Process.GetProcessById(id);
                    if (!process.HasExited)
                    {
                        try
                        {
                            process.Kill(true);
                        }
                        catch
                        {
                            try
                            {
                                process.Kill();
                            }
                            catch
                            {
                            }
                        }

                        try
                        {
                            process.WaitForExit(1500);
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                    // Ignore processes that already exited.
                }
            }
        }
    }
}
