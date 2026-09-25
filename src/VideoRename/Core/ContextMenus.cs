using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VideoRename
{
    public static class ContextMenus
    {
        private static readonly string[] Keys =
        {
            "HKCU\\Software\\Classes\\Directory\\shell\\VideoRename",
            "HKCU\\Software\\Classes\\Directory\\Background\\shell\\VideoRename",
            "HKCU\\Software\\Classes\\SystemFileAssociations\\video\\shell\\VideoRename"
        };
        private const string DirectoryBackgroundKey = "HKCU\\Software\\Classes\\Directory\\Background\\shell\\VideoRename";

        public static bool Installed()
        {
            try
            {
                return Registry.CurrentUser.OpenSubKey("Software\\Classes\\Directory\\shell\\VideoRename") != null;
            }
            catch
            {
                return false;
            }
        }

        public static void Toggle()
        {
            bool install = !Installed();
            Setup(install);
            MessageBox.Show(install ? "右键菜单安装完成：文件夹 / 文件夹空白处 / 视频文件" : "右键菜单已卸载", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
        }

        public static void Setup(bool install)
        {
            string executablePath = Application.ExecutablePath;
            string icon = Path.Combine(Path.GetDirectoryName(executablePath), "icon.ico");

            try
            {
                if (install)
                {
                    foreach (string key in Keys)
                    {
                        try
                        {
                            Run("reg.exe", $"add \"{key}\" /ve /d \"淮·视频重命名\" /f", timeoutMs: 5000);
                            Run("reg.exe", $"add \"{key}\" /v IsLegacyMenu /t REG_DWORD /d 1 /f", timeoutMs: 5000);
                            if (File.Exists(icon))
                            {
                                Run("reg.exe", $"add \"{key}\" /v Icon /d \"{icon}\" /f", timeoutMs: 5000);
                            }
                            string cmd = BuildContextMenuCommand(key, executablePath).Replace("\"", "\\\"");
                            Run("reg.exe", $"add \"{key}\\command\" /ve /d \"{cmd}\" /f", timeoutMs: 5000);
                        }
                        catch (Exception) { }
                    }
                }
                else
                {
                    foreach (string key in Keys)
                    {
                    Run("reg.exe", $"delete \"{key}\" /v IsLegacyMenu /f", true, timeoutMs: 5000);
                    Run("reg.exe", $"delete \"{key}\" /f", true, timeoutMs: 5000);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"右键菜单设置失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
            if (install) Logger.Info($"右键菜单命令刷新到：{executablePath}");
        }

        public static string BuildContextMenuCommand(string key, string executablePath)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty.", nameof(key));

            string arg = key == DirectoryBackgroundKey ? "/f \"%V\"" : "\"%1\"";
            return $"\"{executablePath}\" {arg}";
        }

        private static void Run(string exe, string args, bool ignoreErrors = false, int timeoutMs = 10000)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (Process process = Process.Start(psi))
            {
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch { }
                    throw new InvalidOperationException($"{exe} timed out after {timeoutMs} ms");
                }
                if (!ignoreErrors && process.ExitCode != 0)
                {
                    throw new InvalidOperationException($"{exe} exit code {process.ExitCode}");
                }
            }
        }
    }
}
