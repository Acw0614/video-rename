using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VideoRename
{
    // 无损剪辑窗体，两种模式：
    //   1) 单视频多段：卡片点「剪辑」进入。时间轴拖动设游标，双时间框精确输入起点/终点，
    //      「添加为一段」累积多段（自动排序、相接合并），确定后由 MainForm 执行多段无损剪切+concat。
    //   2) 多视频合并：把任意多张卡片拖到未选中的卡片上释放进入。列出全部视频、可逐项删，
    //      确定后整段拼接（目标卡名_merged.ext）。
    // 窗体只负责收集数据与校验，真正的 ffmpeg 执行在 MainForm（后台任务 + 状态提示）。
    internal sealed class CutForm : Form
    {
        private readonly string videoPath;
        private readonly double totalSeconds;
        private readonly List<string> mergeVideos;

        private TrackBar track;
        private TimeInputControl txtStart;
        private TimeInputControl txtEnd;
        private ListBox segList;
        private ListBox mergeList;
        private Label lblTitle;
        private Label lblCursor;
        private Label lblInfo;
        private Button btnOk;
        private bool syncing;
        private bool dragging;
        private List<Segment> segments = new List<Segment>();
        private readonly List<Button> btns = new List<Button>();

        public CutForm(string videoPath, double totalSeconds)
        {
            this.videoPath = videoPath;
            this.totalSeconds = totalSeconds;
            this.mergeVideos = null;
            BuildSingle();
        }

        public CutForm(List<string> videos)
        {
            this.videoPath = null;
            this.totalSeconds = 0;
            this.mergeVideos = videos;
            BuildMerge();
        }

        public List<Segment> Segments => segments;

        public List<string> Videos => mergeVideos;

        // ---------------- 单视频多段 ----------------

        private void BuildSingle()
        {
            string fileName = Path.GetFileName(videoPath);
            if (string.IsNullOrEmpty(fileName)) { fileName = videoPath; }
            Text = "无损剪辑 - " + fileName;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            BackColor = Theme.BG;
            ForeColor = Theme.Text;
            Font = new Font("Microsoft YaHei UI", 9f);
            Size = new Size(680, 660);
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(20)
            };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            lblTitle = new Label
            {
                Text = "无损剪辑：" + fileName,
                ForeColor = Theme.Title,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblTitle, 0, 0);

            track = new TrackBar
            {
                Dock = DockStyle.Fill,
                Maximum = Math.Max(1, (int)(totalSeconds * 1000.0))
            };
            track.MouseDown += delegate(object s, MouseEventArgs e) { dragging = true; SetCursor(e.X); };
            track.MouseMove += delegate(object s, MouseEventArgs e) { if (dragging) SetCursor(e.X); };
            track.MouseUp += delegate(object s, MouseEventArgs e) { dragging = false; };
            track.ValueChanged += delegate { if (!syncing) UpdateCursorLabel(); };
            table.Controls.Add(track, 0, 1);

            lblCursor = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblCursor, 0, 2);

            TableLayoutPanel timeRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5
            };
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label lblStart = new Label
            {
                Text = "起点",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Theme.Dim
            };
            Label lblEnd = new Label
            {
                Text = "终点",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Theme.Dim
            };
            txtStart = new TimeInputControl { Dock = DockStyle.Fill };
            txtEnd = new TimeInputControl { Dock = DockStyle.Fill };
            timeRow.Controls.Add(lblStart, 0, 0);
            timeRow.Controls.Add(txtStart, 1, 0);
            timeRow.Controls.Add(lblEnd, 2, 0);
            timeRow.Controls.Add(txtEnd, 3, 0);
            table.Controls.Add(timeRow, 0, 3);

            // 段列表 + 右侧按钮列（游标→起点/终点，添加/删除段）
            TableLayoutPanel segArea = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2
            };
            segArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            segArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            // 右侧按钮列必须显式定行高：不给定行样式时 TableLayoutPanel 自动分行，
            // 4 个按钮会被挤到奇怪的位置（有的被裁、有的掉到列表下方）。
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            // 最后一行占满剩余高度当垫片：否则多余高度会被塞进最后一行，
            // “删除选中段”按钮会被拉得很高，段列表也只有一行高。
            segArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            segList = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text
            };
            segArea.Controls.Add(segList, 0, 0);
            // 段列表纵跨全部 5 行（含垫片行），占满整个左侧高度；按钮只占上面 4 行。
            segArea.SetRowSpan(segList, 5);

            Button btnSetStart = NewBtn("设为起点", Theme.Text);
            btnSetStart.Click += delegate { txtStart.SetValue(CursorSeconds()); };
            Button btnSetEnd = NewBtn("设为终点", Theme.Text);
            btnSetEnd.Click += delegate { txtEnd.SetValue(CursorSeconds()); };
            Button btnAddSeg = NewBtn("添加为一段", Theme.Gold);
            btnAddSeg.Click += delegate { AddSegment(); };
            Button btnRemoveSeg = NewBtn("删除选中段", Theme.Text);
            btnRemoveSeg.Click += delegate { RemoveSelectedSegment(); };
            segArea.Controls.Add(btnSetStart, 1, 0);
            segArea.Controls.Add(btnSetEnd, 1, 1);
            segArea.Controls.Add(btnAddSeg, 1, 2);
            segArea.Controls.Add(btnRemoveSeg, 1, 3);
            table.Controls.Add(segArea, 0, 4);

            lblInfo = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblInfo, 0, 5);

            TableLayoutPanel btnRow = NewBtnRow("剪辑并另存", "取消", () =>
            {
                if (segments.Count == 0)
                {
                    lblInfo.Text = "请先添加至少一段剪辑区间";
                    lblInfo.ForeColor = Theme.Err;
                    return false;
                }
                return true;
            });
            btnOk = btnRow.Tag as Button;
            table.Controls.Add(btnRow, 0, 6);

            Controls.Add(table);

            UpdateCursorLabel();
            RefreshSegments();
            lblInfo.Text = "共 0 段。拖动时间轴定位游标，或直接输入起止时间，再点「添加为一段」。";
            lblInfo.ForeColor = Theme.Dim;
        }

        private double CursorSeconds()
        {
            return track.Value / 1000.0;
        }

        private void SetCursor(int x)
        {
            int w = track.Width;
            int pad = 12;
            double ratio = Math.Max(0.0, Math.Min(1.0, (double)(x - pad) / Math.Max(1, w - 2 * pad)));
            double sec = ratio * totalSeconds;
            syncing = true;
            track.Value = Math.Max(0, Math.Min(track.Maximum, (int)(sec * 1000.0)));
            syncing = false;
            UpdateCursorLabel();
        }

        private void UpdateCursorLabel()
        {
            double sec = track.Value / 1000.0;
            lblCursor.Text = "游标：" + FormatTime(sec) + "（总时长 " + FormatTime(totalSeconds) + "）";
        }

        private void AddSegment()
        {
            double s = txtStart.GetValue();
            double e = txtEnd.GetValue();
            if (s < 0 || e <= s || e > totalSeconds)
            {
                lblInfo.Text = "起点/终点无效：起点≥0、终点要大于起点且不超过总时长";
                lblInfo.ForeColor = Theme.Err;
                return;
            }
            segments.Add(new Segment(s, e));
            segments = TrimService.NormalizeSegments(segments);
            RefreshSegments();
            lblInfo.Text = "共 " + segments.Count + " 段，合计 " + FormatTime(segments.Sum(x => x.Duration));
            lblInfo.ForeColor = Theme.Dim;
        }

        private void RemoveSelectedSegment()
        {
            int idx = segList.SelectedIndex;
            if (idx < 0 || idx >= segments.Count)
            {
                lblInfo.Text = "请先在列表中选中要删除的段";
                lblInfo.ForeColor = Theme.Err;
                return;
            }
            segments.RemoveAt(idx);
            RefreshSegments();
            lblInfo.Text = "共 " + segments.Count + " 段，合计 " + FormatTime(segments.Sum(x => x.Duration));
            lblInfo.ForeColor = Theme.Dim;
        }

        private void RefreshSegments()
        {
            segList.Items.Clear();
            for (int i = 0; i < segments.Count; i++)
            {
                Segment g = segments[i];
                segList.Items.Add((i + 1) + ". " + FormatTime(g.Start) + " → " + FormatTime(g.End) + "（" + g.Duration.ToString("0.###", CultureInfo.InvariantCulture) + "s）");
            }
        }

        // ---------------- 多视频合并 ----------------

        private void BuildMerge()
        {
            Text = "无损合并";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            BackColor = Theme.BG;
            ForeColor = Theme.Text;
            Font = new Font("Microsoft YaHei UI", 9f);
            Size = new Size(560, 480);
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(20)
            };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            lblTitle = new Label
            {
                Text = "无损合并：" + mergeVideos.Count + " 个视频，整段拼接",
                ForeColor = Theme.Title,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblTitle, 0, 0);

            TableLayoutPanel listArea = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2
            };
            listArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            listArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            // 垫片行吸掉剩余高度，否则“删除选中”按钮会被拉高；列表纵跨两行占满高度。
            listArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mergeList = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text
            };
            foreach (string v in mergeVideos)
            {
                mergeList.Items.Add(Path.GetFileName(v));
            }
            listArea.Controls.Add(mergeList, 0, 0);
            listArea.SetRowSpan(mergeList, 2);
            Button btnRemoveItem = NewBtn("删除选中", Theme.Text);
            btnRemoveItem.Click += delegate
            {
                int idx = mergeList.SelectedIndex;
                if (idx >= 0 && idx < mergeVideos.Count)
                {
                    mergeVideos.RemoveAt(idx);
                    RefreshMergeList();
                }
            };
            listArea.Controls.Add(btnRemoveItem, 1, 0);
            table.Controls.Add(listArea, 0, 1);

            lblInfo = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblInfo, 0, 2);

            TableLayoutPanel btnRow = NewBtnRow("合并并另存", "取消", () =>
            {
                if (mergeVideos.Count < 2)
                {
                    lblInfo.Text = "至少保留 2 个视频才能合并";
                    lblInfo.ForeColor = Theme.Err;
                    return false;
                }
                return true;
            });
            btnOk = btnRow.Tag as Button;
            table.Controls.Add(btnRow, 0, 3);

            Controls.Add(table);
        }

        private void RefreshMergeList()
        {
            mergeList.Items.Clear();
            foreach (string v in mergeVideos)
            {
                mergeList.Items.Add(Path.GetFileName(v));
            }
            lblInfo.Text = "当前 " + mergeVideos.Count + " 个视频，将按列表顺序整段拼接";
            lblInfo.ForeColor = Theme.Dim;
        }

        // ---------------- 共用 ----------------

        private Button NewBtn(string text, Color fg)
        {
            Button b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = fg,
                Font = new Font("Microsoft YaHei UI", 9f),
                Cursor = Cursors.Hand,
                // 填满所在单元格：不定 Dock 时按钮只有默认 75px 宽，
                // “添加为一段”这类 5 字文本会被裁掉，位置也跟着乱。
                Dock = DockStyle.Fill
            };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Theme.Border;
            btns.Add(b);
            return b;
        }

        // 右取消、左确定的按钮行；validator 返回 false 时不关闭并给出提示
        private TableLayoutPanel NewBtnRow(string okText, string cancelText, Func<bool> validator)
        {
            TableLayoutPanel row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            Button cancel = NewBtn(cancelText, Theme.Text);
            cancel.Dock = DockStyle.Right;
            Button ok = NewBtn(okText, Color.White);
            ok.BackColor = Theme.Accent;
            ok.Dock = DockStyle.Fill;
            ok.Click += delegate
            {
                if (validator())
                {
                    DialogResult = DialogResult.OK;
                }
            };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            row.Controls.Add(cancel, 0, 0);
            row.Controls.Add(ok, 1, 0);
            row.Tag = ok;
            return row;
        }

        private void ApplyTheme()
        {
            BackColor = Theme.BG;
            ForeColor = Theme.Text;
            if (lblTitle != null) lblTitle.ForeColor = Theme.Title;
            if (lblCursor != null) lblCursor.ForeColor = Theme.Dim;
            if (lblInfo != null) lblInfo.ForeColor = Theme.Dim;
            if (segList != null)
            {
                segList.BackColor = Theme.Panel;
                segList.ForeColor = Theme.Text;
            }
            if (mergeList != null)
            {
                mergeList.BackColor = Theme.Panel;
                mergeList.ForeColor = Theme.Text;
            }
            if (track != null) track.Invalidate();
            foreach (Button b in btns)
            {
                if (b != btnOk)
                {
                    b.BackColor = Theme.Panel;
                    b.ForeColor = Theme.Text;
                    b.FlatAppearance.BorderColor = Theme.Border;
                }
            }
            if (btnOk != null) btnOk.BackColor = Theme.Accent;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyTheme();
        }

        private static string FormatTime(double sec)
        {
            TimeSpan t = TimeSpan.FromSeconds(sec);
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}.{3:D3}",
                (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds);
        }
    }
}
