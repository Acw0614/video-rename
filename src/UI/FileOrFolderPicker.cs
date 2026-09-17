using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{

    public class FileOrFolderPicker : IDisposable
    {
        public List<string> Paths = new List<string>();

        public void Dispose() { }

        // File multi-select mode - using WinForms OpenFileDialog with modern dialog
        // Modern Windows 11 dialog supports multi-select when user presses Ctrl/Shift
        public bool ShowDialog(IntPtr owner)
        {
            Paths.Clear();
            try
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Multiselect = true;
                    ofd.Title = "选择视频文件（按住 Ctrl 或 Shift 可多选）";
                    ofd.Filter = "视频和图片|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.wmv;*.webm;*.ts;*.m4v;*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif|视频文件|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.wmv;*.webm;*.ts;*.m4v|图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif|所有文件|*.*";
                    ofd.FilterIndex = 1;
                    ofd.CheckFileExists = true;
                    ofd.CheckPathExists = true;
                    ofd.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

                    var result = owner == IntPtr.Zero ? ofd.ShowDialog() : ofd.ShowDialog(new WindowWrapper(owner));
                    if (result == DialogResult.OK)
                    {
                        Paths.AddRange(ofd.FileNames);
                        return Paths.Count > 0;
                    }
                }
            }
            catch { }
            return false;
        }

        // Folder select mode
        public bool ShowFolderDialog(IntPtr owner)
        {
            Paths.Clear();
            try {
                using (var fbd = new FolderBrowserDialog()) {
                    fbd.Description = "选择文件夹：将导入其中所有视频";
                    fbd.ShowNewFolderButton = false;
                    var result = owner == IntPtr.Zero ? fbd.ShowDialog() : fbd.ShowDialog(new WindowWrapper(owner));
                    if (result == DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath)) {
                        Paths.Add(fbd.SelectedPath);
                        return true;
                    }
                }
            } catch { }
            return false;
        }

    }
}
