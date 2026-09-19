using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VideoRename
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            List<string> load = args.Where(a => File.Exists(a) || Directory.Exists(a)).ToList();
            bool autorun = Environment.GetEnvironmentVariable("VR_AUTORUN") == "1";
            if (load.Count > 0 && !autorun)
            {
                return SilentRunner.Process(load);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                if (ex != null)
                {
                    try
                    {
                        MessageBox.Show(
                            $"应用未处理的异常:\n\n{ex.Message}\n\n{ex.StackTrace}",
                            "VideoRename 错误",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                    catch { }
                }
            };
            using Mutex instanceMutex = new Mutex(false, "VideoRename.SingleInstance.8F4A7C2E-6B9C-4E1B-9E3B-4F5A1B7C9D10", out bool createdNew);
            if (!createdNew)
            {
                BringExistingInstanceToFront();
                return 0;
            }
            // Clean up stale vc_tmp_*.mp4 files left by previous failed runs in the app directory
            try { Media.CleanStaleTempFiles(AppDomain.CurrentDomain.BaseDirectory); } catch { }
            try
            {
                Application.Run(new MainForm(load));
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"应用启动失败:\n\n{ex.Message}\n\n{ex.StackTrace}",
                    "VideoRename 错误",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }
            try { instanceMutex.ReleaseMutex(); } catch { }
            return 0;
        }

        private static void BringExistingInstanceToFront()
        {
            string processName = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
            if (string.IsNullOrWhiteSpace(processName))
                return;

            foreach (Process existing in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (existing.Id == Environment.ProcessId || existing.MainWindowHandle == IntPtr.Zero)
                        continue;

                    ShowWindowAsync(existing.MainWindowHandle, 9);
                    SetForegroundWindow(existing.MainWindowHandle);
                    return;
                }
                catch
                {
                }
                finally
                {
                    existing.Dispose();
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
    }

    static class SilentRunner
    {
        public static int Process(List<string> paths)
        {
            var config = AppConfig.Load();
            var videos = new List<string>();
            var images = new List<string>();

            foreach (string p in paths)
            {
                if (Directory.Exists(p))
                {
                    foreach (string f in Directory.EnumerateFiles(p, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        string ext = Path.GetExtension(f).ToLower();
                        if (Media.VIDEO_EXT.Contains(ext)) videos.Add(f);
                        else if (Media.IMAGE_EXT.Contains(ext)) images.Add(f);
                    }
                }
                else
                {
                    string ext = Path.GetExtension(p).ToLower();
                    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
                    else if (Media.IMAGE_EXT.Contains(ext)) images.Add(p);
                }
            }

            if (videos.Count == 0) return 2;

            string cover = null;
            if (images.Count > 0)
                cover = images[0];
            else if (config.CoverImage.Length > 0 && File.Exists(config.CoverImage))
                cover = config.CoverImage;

            int ok = 0, fail = 0;
            for (int i = 0; i < videos.Count; i++)
            {
                string v = videos[i];
                if (cover != null)
                {
                    if (!Media.SetCover(v, cover)) { fail++; continue; }
                }
                string skip;
                string newName = Media.BuildNewName(v, config.NameTemplate, out skip);
                if (newName == null) { fail++; continue; }

                string newPath = Path.Combine(Path.GetDirectoryName(v), newName);
                if (newPath == v || File.Exists(newPath)) { fail++; continue; }

                try { File.Move(v, newPath); ok++; } catch { fail++; }
            }
            return ok > 0 ? 0 : 1;
        }
    }
}
