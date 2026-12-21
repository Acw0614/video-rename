using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
    /// <summary>
    /// 书签导出 GIF 的参数弹窗：按标记名称筛选（包含匹配，留空 = 全部）、
    /// 标记点前后秒数。筛选词变化时实时数出将生成的 GIF 个数，
    /// 数个数与真正导出共用 GifExportService.PlanJobs，不会数一套做一套。
    /// </summary>
    internal class GifExportForm : Form
    {
        private readonly List<string> _videos;
        private readonly TextBox _filterBox;
        private readonly NumericUpDown _beforeBox;
        private readonly NumericUpDown _afterBox;
        private readonly Label _countLabel;
        private readonly Button _okButton;

        public string Filter => _filterBox.Text.Trim();
        public double BeforeSeconds => (double)_beforeBox.Value;
        public double AfterSeconds => (double)_afterBox.Value;

        public GifExportForm(List<string> videosWithBookmarks, string filter, double beforeSeconds, double afterSeconds)
        {
            _videos = videosWithBookmarks ?? new List<string>();

            Text = "按书签标记导出 GIF";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(440, 272);

            var filterLabel = new Label
            {
                Text = "筛选标记名称（包含匹配，留空 = 全部标记）",
                Location = new Point(24, 20),
                Size = new Size(392, 22),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Theme.Text
            };
            _filterBox = new TextBox
            {
                Text = filter ?? string.Empty,
                Location = new Point(24, 46),
                Size = new Size(392, 28),
                Font = new Font("Microsoft YaHei UI", 10f)
            };
            _filterBox.TextChanged += delegate { RefreshCount(); };

            var beforeLabel = new Label
            {
                Text = "标记点前（秒）",
                Location = new Point(24, 92),
                Size = new Size(140, 22),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Theme.Text
            };
            _beforeBox = MakeSecondsBox(beforeSeconds, new Point(24, 118));
            _beforeBox.ValueChanged += delegate { RefreshCount(); };

            var afterLabel = new Label
            {
                Text = "标记点后（秒）",
                Location = new Point(196, 92),
                Size = new Size(140, 22),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Theme.Text
            };
            _afterBox = MakeSecondsBox(afterSeconds, new Point(196, 118));
            _afterBox.ValueChanged += delegate { RefreshCount(); };

            _countLabel = new Label
            {
                Location = new Point(24, 164),
                Size = new Size(392, 44),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Theme.Dim
            };

            _okButton = MakeButton("开始导出", new Point(212, 220));
            _okButton.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            var cancelButton = MakeButton("取消", new Point(316, 220));
            cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            Controls.Add(filterLabel);
            Controls.Add(_filterBox);
            Controls.Add(beforeLabel);
            Controls.Add(_beforeBox);
            Controls.Add(afterLabel);
            Controls.Add(_afterBox);
            Controls.Add(_countLabel);
            Controls.Add(_okButton);
            Controls.Add(cancelButton);

            AcceptButton = _okButton;
            CancelButton = cancelButton;
            RefreshCount();
        }

        private static NumericUpDown MakeSecondsBox(double value, Point location)
        {
            var box = new NumericUpDown
            {
                Location = location,
                Size = new Size(140, 28),
                Font = new Font("Microsoft YaHei UI", 10f),
                Minimum = 0,
                Maximum = 30,
                DecimalPlaces = 1,
                Increment = 0.5m
            };
            decimal v = (decimal)Math.Max(0, Math.Min(30, value));
            box.Value = v;
            return box;
        }

        private static Button MakeButton(string text, Point location)
        {
            var button = new Button
            {
                Text = text,
                Location = location,
                Size = new Size(100, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Theme.Border;
            return button;
        }

        private void RefreshCount()
        {
            int count = GifExportService.PlanJobs(_videos, Filter).Count;
            bool durationOk = BeforeSeconds + AfterSeconds >= 0.5;
            if (!durationOk)
            {
                _countLabel.Text = "标记点前后秒数之和至少 0.5 秒。";
                _okButton.Enabled = false;
            }
            else if (count == 0)
            {
                _countLabel.Text = "筛选后没有标记，换个筛选词或留空导出全部。";
                _okButton.Enabled = false;
            }
            else
            {
                _countLabel.Text = $"将生成 {count} 个 GIF（每个不超过 2MB，2MB 内尽量大），\n落在视频同目录的 gif 文件夹。";
                _okButton.Enabled = true;
            }
        }
    }
}
