using System.Collections.Generic;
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
    }
}
