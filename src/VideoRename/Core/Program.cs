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
                Logger.Info($"进入静默处理：{string.Join(" ", load)}");
                return SilentRunner.Process(load);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // UI 线程异常默认弹系统的 ThreadExceptionDialog（继续/退出）。
            // 这里接管：记日志后继续运行，避免预览这类非致命 GDI+ 小问题打断整个程序。
            // 非致命异常会被记录到 VideoRename.log，便于后续排查。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                try
                {
                    Logger.Warn($"UI线程异常（已忽略，继续运行）：{e.Exception.GetType().Name}：{e.Exception.Message}\n{e.Exception.StackTrace}");
                }
                catch { }
            };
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
            try
            {
                Media.CleanStaleTempFiles(AppDomain.CurrentDomain.BaseDirectory);
                Media.CleanStaleTempFiles(Path.GetTempPath());
            }
            catch
            {
                Logger.Warn("启动清理临时文件失败");
            }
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
}
