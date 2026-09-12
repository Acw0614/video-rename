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
                        Run("reg.exe", $"add \"{key}\" /ve /d \"淮·视频重命名\" /f");
                        if (File.Exists(icon))
                        {
                            Run("reg.exe", $"add \"{key}\" /v Icon /d \"{icon}\" /f");
                        }
                        string arg = key.Contains("Background") ? "%V" : "%1";
                        Run("reg.exe", $"add \"{key}\\command\" /ve /d \"\\\"{executablePath}\\\" {arg}\" /f");
                    }
                }
                else
                {
                    foreach (string key in Keys)
                    {
                        Run("reg.exe", $"delete \"{key}\" /f", true);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"操作失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
        }

        private static void Run(string exe, string args, bool ignoreErrors = false)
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
                process.WaitForExit();
                if (!ignoreErrors && process.ExitCode != 0)
                {
                    throw new InvalidOperationException($"{exe} exit code {process.ExitCode}");
                }
            }
        }
    }
}
