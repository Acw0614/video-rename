using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VideoRename
{

    public class SelectCoverForm : Form
    {
        ListView listView; Button btnOk, btnCancel;
        public string SelectedPath { get; private set; }

        public SelectCoverForm(List<string> imagePaths)
        {
            Text = "选择封面";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(560, 500);
            MinimumSize = new Size(560, 500);

            listView = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false,
                BackColor = Theme.Input, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            listView.LargeImageList = new ImageList { ImageSize = new Size(120, 90), ColorDepth = ColorDepth.Depth32Bit };
            foreach (string p in imagePaths) {
                try {
                    using (var img = Image.FromFile(p)) {
                        var thumb = new Bitmap(img, new Size(120, 90));
                        listView.LargeImageList.Images.Add(thumb);
                        var item = new ListViewItem(Path.GetFileName(p), listView.LargeImageList.Images.Count - 1) { Tag = p };
                        listView.Items.Add(item);
                    }
                } catch { }
            }
            listView.ItemActivate += (s, e) => { btnOk.PerformClick(); };
            ScrollBarHider.Attach(listView); // 滚动条整体隐藏，靠滚轮/键盘

            btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 80, Height = 32,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Theme.OnAccent,
                Font = new Font("Microsoft YaHei UI", 9f) };
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 80, Height = 32,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f) };
            btnCancel.FlatAppearance.BorderColor = Theme.Border;
            var btnPanel = new Panel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(0, 10, 20, 10), BackColor = Theme.Panel };
            btnPanel.Controls.Add(btnOk); btnPanel.Controls.Add(btnCancel);
            btnOk.Location = new Point(360, 14); btnCancel.Location = new Point(450, 14);
            btnOk.Click += (s, e) => { if (listView.SelectedItems.Count > 0) SelectedPath = (string)listView.SelectedItems[0].Tag; };

            Controls.Add(listView); Controls.Add(btnPanel);
AcceptButton = btnOk;
            CancelButton = btnOk; // Escape key closes dialog
            Theme.ApplyNativeChrome(this);
            Theme.ApplyNativeParts(this);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // ListView 滚动条隐藏后，悬停滚轮冒泡到窗体时用 LVM_SCROLL 手动滚。
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && listView != null && listView.IsHandleCreated) // WM_MOUSEWHEEL
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                if (listView.RectangleToScreen(listView.ClientRectangle).Contains(x, y))
                {
                    int pixels = delta / 120 * 90;
                    if (pixels == 0) pixels = delta > 0 ? 30 : -30;
                    SendMessage(listView.Handle, 0x1014, IntPtr.Zero, (IntPtr)(-pixels)); // LVM_SCROLL
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }
}
