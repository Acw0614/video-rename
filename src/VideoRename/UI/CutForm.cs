using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{
    // 无损剪辑窗体，两种模式：
    //   1) 单视频多段：卡片点「剪辑」进入。双游标滑尺（蓝=起点，金=终点）直接定起止，
    //      时间框精确输入（和滑尺双向同步），下方帧预览跟最后动过的滑块走，
    //      「添加」累积多段（自动排序、相接合并），确定后由 MainForm 执行多段无损剪切+concat。
    //   2) 多视频合并：把任意多张卡片拖到未选中的卡片上释放进入。列出全部视频、可逐项删，
    //      确定后整段拼接（目标卡名_merged.ext）。
    // 窗体只负责收集数据与校验，真正的 ffmpeg 执行在 MainForm（后台任务 + 状态提示）。
    internal sealed class CutForm : Form
    {
        private readonly string videoPath;
        private readonly double totalSeconds;
        private readonly string ffmpegPath;
        private readonly List<string> mergeVideos;
        // 游标帧预览（单视频模式）：ffmpeg 管道抽帧 + 毫秒缓存 + 150ms 防抖。
        // 没有预览只能凭时间数字盲剪——剪辑功能必须能看到游标所在的那一帧。
        private PictureBox picPreview;
        private readonly Dictionary<int, Image> previewCache = new Dictionary<int, Image>();
        private readonly object previewCacheLock = new object();
        private System.Windows.Forms.Timer previewTimer;
        // 拖动时的实时预览：50ms 一 tick，拖动中每 150ms 生成一帧低清预览（240 宽），
        // 松手后再生成精确帧。光靠 150ms 防抖的话，拖动不松手预览永远不更新。
        private System.Windows.Forms.Timer livePreviewTimer;
        private long lastDragPreviewTicks;
        private bool pendingDragQuality;
        private long previewRequestId;
        private int previewBusy;
        private int previewDirty;
        private long previewGenerationSerial;
        private long previewShownRequestId;
        private long lastNearestShowTicks;
        private CancellationTokenSource previewCts;
        private Task previewTask;
        private Process previewProcess;
        private bool previewClosing;

        // 双游标滑尺：起点滑块（蓝）+ 终点滑块（金），滑尺本身就是起止控制器。
        private RangeTrackBar rangeTrack;
        private TimeInputControl txtStart;
        private TimeInputControl txtEnd;
        private ListBox segList;
        private ListBox mergeList;
        private Label lblTitle;
        private Label lblInfo;
        private Button btnOk;
        private Button btnInvert;
        private bool inverted;
        private bool syncing;
        private List<Segment> segments = new List<Segment>();
        private readonly List<Button> btns = new List<Button>();

        public CutForm(string videoPath, double totalSeconds, string ffmpegPath)
        {
            this.videoPath = videoPath;
            this.totalSeconds = totalSeconds;
            this.ffmpegPath = ffmpegPath;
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
            // 注意：这里必须用 ClientSize 而不能用 Size。Size 含标题栏和边框，
            // 客户区实际会比 720 矮一截，段列表那一行的 Percent 行被挤小，
            // 最下面的"另存"（蓝色按钮）就会被裁掉只剩一条边。
            // 高度 696：再把底部那块空白垫片（约 44px）也去掉，窗口上下收紧。
            ClientSize = new Size(680, 696);
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(20)
            };
            // 必须显式给唯一的列 Percent 100：不写的话列宽走默认（内容自适应），
            // 表格实际宽度可能小于 640，时间行第 4 列（Percent）会被挤窄，
            // 总时长标签放不下就被静默裁成只剩「总时长」。
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // 0 标题
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // 1 双游标滑尺
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));   // 2 起止输入
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 360));  // 3 帧预览（16:9 画面正好铺满宽度，左右不再留空）
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // 4 段列表
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));   // 5 汇总
            // 底部按钮行删掉：取消不要了（右上角 × 就是取消），
            // "另存"挪到段列表右侧按钮列最下面，腾出的高度都给预览图。

            // 标题行：左侧标题 + 右侧“反选”按钮（位于滑尺轨道右端上方）。
            TableLayoutPanel titleRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2
            };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            lblTitle = new Label
            {
                Text = "无损剪辑：" + fileName,
                ForeColor = Theme.Title,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            titleRow.Controls.Add(lblTitle, 0, 0);
            // 反选开关：正常下滑尺区间是要保留的段；反选时该区间是要排除的部分，
            // 点“添加”加的是补集。激活时蓝底白字 + “✓”，一眼能看出开着。
            btnInvert = new Button
            {
                Text = "反选",
                Size = new Size(76, 30),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Cursor = Cursors.Hand
            };
            btnInvert.FlatAppearance.BorderSize = 1;
            btnInvert.FlatAppearance.BorderColor = Theme.Border;
            btnInvert.Click += delegate { ToggleInvert(); };
            titleRow.Controls.Add(btnInvert, 1, 0);
            table.Controls.Add(titleRow, 0, 0);

            // 双游标滑尺：蓝滑块=起点，金滑块=终点。滑尺本身就是起止控制器，
            // 所以"设为起点/设为终点"两个按钮和"游标：..."那行都可以删掉。
            rangeTrack = new RangeTrackBar
            {
                Dock = DockStyle.Fill,
                Maximum = Math.Max(1, (int)(totalSeconds * 1000.0))
            };
            rangeTrack.StartValueChanged += delegate
            {
                if (!syncing)
                {
                    syncing = true;
                    try { txtStart.SetValue(rangeTrack.StartSeconds); }
                    finally { syncing = false; }
                }
                if (rangeTrack.IsDragging) livePreviewTimer?.Start();
                SchedulePreview();
            };
            rangeTrack.EndValueChanged += delegate
            {
                if (!syncing)
                {
                    syncing = true;
                    try { txtEnd.SetValue(rangeTrack.EndSeconds); }
                    finally { syncing = false; }
                }
                if (rangeTrack.IsDragging) livePreviewTimer?.Start();
                SchedulePreview();
            };
            // 松开鼠标时滑块已定住：停掉实时预览和防抖，立刻为当前滑块生成精确帧。
            rangeTrack.DragEnded += delegate
            {
                livePreviewTimer?.Stop();
                previewTimer?.Stop();
                if (!previewClosing) RequestPreviewGeneration(dragQuality: false);
            };
            table.Controls.Add(rangeTrack, 0, 1);

            TableLayoutPanel timeRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5
            };
            // 输入框要 185 宽：TimeInputControl 默认宽 180（Consolas 12pt 写 12 个字符），
            // 原来 170 会把最后一个字符裁掉（终点框的末尾 0 只剩一半）。
            // 第 4 列用 AutoSize 而不用 Percent：列宽跟着标签内容走，标签永远不会被挤裁。
            // 之前用 Percent 时，第 4 列宽度全看表格实际宽度，一旦被挤窄，
            // 没开 AutoEllipsis 的标签就把超宽部分静默裁掉，只剩裸「总时长」。
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
            timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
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
            // 终点框右边显示总时长（单视频模式才有；合并模式没有单一总时长）。
            // 读不到时长时显示"未知"而不是留空，不然看着像显示坏了。
            // AutoSize：标签宽度跟着文字走，配第 4 列的 AutoSize，文字再长也不会被裁。
            Label lblTotal = new Label
            {
                Text = totalSeconds > 0 ? "总时长 " + TimeInputControl.FormatTime(totalSeconds, withMilliseconds: false) : "总时长 未知",
                AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Theme.Dim
            };
            // 时间框和滑尺双向同步：框里改时间→滑块跟着走；滑块拖动→框里跟着变。
            txtStart.ValueChanged += delegate
            {
                if (syncing) return;
                syncing = true;
                try { rangeTrack.StartValue = (int)Math.Round(txtStart.GetValue() * 1000.0); }
                finally { syncing = false; }
            };
            txtEnd.ValueChanged += delegate
            {
                if (syncing) return;
                syncing = true;
                try { rangeTrack.EndValue = (int)Math.Round(txtEnd.GetValue() * 1000.0); }
                finally { syncing = false; }
            };
            // 输完时间按回车 = 点「添加」：不用再挪鼠标去点按钮。
            txtStart.ValueConfirmed += delegate { AddSegment(); };
            txtEnd.ValueConfirmed += delegate { AddSegment(); };
            // 起点框最右段按 → 进终点框最左段，终点框最左段按 ← 回起点框最右段。
            txtStart.BoundaryNavigation += delegate (int dir)
            {
                if (dir > 0) txtEnd.FocusAtSegment(0);
            };
            txtEnd.BoundaryNavigation += delegate (int dir)
            {
                if (dir < 0) txtStart.FocusAtSegment(3);
            };
            // 焦点在滑尺/段列表时回车同样添加（按钮焦点时回车走按钮自身点击，不重复）。
            rangeTrack.KeyDown += EnterToAdd;
            timeRow.Controls.Add(lblStart, 0, 0);
            timeRow.Controls.Add(txtStart, 1, 0);
            timeRow.Controls.Add(lblEnd, 2, 0);
            timeRow.Controls.Add(txtEnd, 3, 0);
            timeRow.Controls.Add(lblTotal, 4, 0);
            table.Controls.Add(timeRow, 0, 2);

            // 段列表 + 右侧按钮列（"添加/删除/另存"，从上到下排）。
            TableLayoutPanel segArea = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2
            };
            segArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // 按钮列 110：三个按钮都是 2 字文案，不用 150 那么宽，省下的宽度给段列表。
            segArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            // 右侧按钮列必须显式定行高：不给定行样式时 TableLayoutPanel 自动分行，
            // 按钮会被挤到奇怪的位置（有的被裁、有的掉到列表下方）。
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            segArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            // 最后一行占满剩余高度当垫片：否则多余高度会被塞进最后一行，
            // “另存”按钮会被拉得很高，段列表也只有一行高。
            segArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            segList = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BackColor = Theme.Input,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle
            };
            ScrollBarHider.Attach(segList); // 滚动条整体隐藏，靠滚轮/键盘
            segList.KeyDown += EnterToAdd;
            segArea.Controls.Add(segList, 0, 0);
            // 段列表纵跨全部 4 行（含垫片行），占满整个左侧高度；按钮只占上面 3 行。
            segArea.SetRowSpan(segList, 4);

            Button btnAddSeg = NewBtn("添加", Theme.Gold);
            btnAddSeg.Click += delegate { AddSegment(); };
            Button btnRemoveSeg = NewBtn("删除", Theme.Text);
            btnRemoveSeg.Click += delegate { RemoveSelectedSegment(); };
            // 另存：从底部按钮行挪到这里（取消不要了，右上角 × 就是取消）。
            // btnOk 交给它，ApplyTheme 会一直让它保持 Accent 蓝。
            Button btnSave = NewBtn("另存", Theme.OnAccent);
            btnSave.BackColor = Theme.Accent;
            btnSave.Click += delegate
            {
                if (segments.Count == 0)
                {
                    lblInfo.Text = "请先添加至少一段剪辑区间";
                    lblInfo.ForeColor = Theme.Err;
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            btnOk = btnSave;
            segArea.Controls.Add(btnAddSeg, 1, 0);
            segArea.Controls.Add(btnRemoveSeg, 1, 1);
            segArea.Controls.Add(btnSave, 1, 2);

            // 帧预览：显示当前滑块所在时刻的画面。光有游标看不到内容，没法对准剪辑点。
            picPreview = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.Preview
            };
            picPreview.Paint += (s, e) =>
            {
                if (picPreview.Image == null)
                {
                    string msg = string.IsNullOrEmpty(ffmpegPath) ? "需要 ffmpeg.exe 才能预览" : "拖动滑尺，预览当前帧…";
                    using (var brush = new SolidBrush(Theme.Dimmer))
                    {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        e.Graphics.DrawString(msg, new Font("Microsoft YaHei UI", 10f), brush, picPreview.ClientRectangle, sf);
                    }
                }
            };
            table.Controls.Add(picPreview, 0, 3);
            table.Controls.Add(segArea, 0, 4);

            lblInfo = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft
            };
            table.Controls.Add(lblInfo, 0, 5);

            Controls.Add(table);

            // 初始区间 = 全片：终点滑块必须先放到总时长。
            // RangeTrackBar 的 endValue 默认 0，SetStart 又钳制起点 ≤ 终点——
            // 不初始化的话，先输起点会被钳回 0（文本框留着输入值、滑块不动，
            // 点添加读滑尺还是 0），必须先动终点起点才有效。
            syncing = true;
            try
            {
                rangeTrack.EndValue = rangeTrack.Maximum;
                txtStart.SetValue(0);
                txtEnd.SetValue(totalSeconds);
            }
            finally { syncing = false; }
            rangeTrack.SetActiveHandle(RangeTrackBar.Thumb.Start);

            // 滑块停下 150ms 后生成该时刻的预览帧（防抖，避免拖动时连发 ffmpeg）。
            previewTimer = new System.Windows.Forms.Timer { Interval = 150 };
            previewTimer.Tick += (s, e) => { previewTimer.Stop(); if (!previewClosing) RequestPreviewGeneration(dragQuality: false); };
            // 拖动中的实时预览：50ms 一 tick，拖动时每 150ms 生成一帧低清预览（240 宽），
            // 画面跟着滑块走；松手后 DragEnded 再生成精确帧。
            livePreviewTimer = new System.Windows.Forms.Timer { Interval = 50 };
            livePreviewTimer.Tick += (s, e) =>
            {
                if (previewClosing || rangeTrack == null || !rangeTrack.IsDragging) { livePreviewTimer.Stop(); return; }
                ShowNearestCachedFrame();
                long nowTicks = DateTime.Now.Ticks;
                if ((nowTicks - lastDragPreviewTicks) / 10000 >= 150)
                {
                    lastDragPreviewTicks = nowTicks;
                    RequestPreviewGeneration(dragQuality: true);
                }
            };
            previewCts = new CancellationTokenSource();

            RefreshSegments();
            lblInfo.Text = "共 0 段。拖滑块定起点/终点，或直接输时间，再点「添加」。";
            lblInfo.ForeColor = Theme.Dim;
        }

        /// <summary>当前预览目标（毫秒），供预览管线取缓存/生成。</summary>
        private int PreviewTargetMs()
        {
            if (rangeTrack == null) return 0;
            int ms = rangeTrack.ActiveHandle == RangeTrackBar.Thumb.End ? rangeTrack.EndValue : rangeTrack.StartValue;
            return Math.Max(0, Math.Min(ms, rangeTrack.Maximum));
        }

        // 回车 = 添加当前区间（时间框走 ValueConfirmed，滑尺/段列表走这里）。
        private void EnterToAdd(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            AddSegment();
        }

        private void AddSegment()
        {
            // 起止以滑尺为准（时间框和滑尺双向同步，读滑尺就是读时间框的值）。
            double s = rangeTrack.StartSeconds;
            double e = rangeTrack.EndSeconds;
            if (s < 0 || e <= s || e > totalSeconds)
            {
                lblInfo.Text = "起点/终点无效：起点≥0、终点要大于起点且不超过总时长";
                lblInfo.ForeColor = Theme.Err;
                return;
            }
            List<Segment> toAdd = new List<Segment>();
            if (inverted)
            {
                // 反选：区间 [s, e] 是要排除的部分，添加的是它的补集（最多两段）。
                // 补集为空（区间已盖满全片）时不加段，给提示。
                if (s > 0) toAdd.Add(new Segment(0, s));
                if (e < totalSeconds) toAdd.Add(new Segment(e, totalSeconds));
                if (toAdd.Count == 0)
                {
                    lblInfo.Text = "反选后没有可添加的片段";
                    lblInfo.ForeColor = Theme.Err;
                    return;
                }
            }
            else
            {
                toAdd.Add(new Segment(s, e));
            }
            // 新段如果和已有的段真正重叠，直接拒绝——之前是悄悄合并成一段，
            // 列表里还是一段，看着就像"第二段覆盖了第一段"。补集段同样走这条校验。
            foreach (Segment cand in toAdd)
            {
                for (int i = 0; i < segments.Count; i++)
                {
                    Segment g = segments[i];
                    if (cand.Start < g.End && cand.End > g.Start)
                    {
                        lblInfo.Text = "这段与已添加的第 " + CircledNumber(i + 1) + " 段重叠，请调整起点/终点";
                        lblInfo.ForeColor = Theme.Err;
                        return;
                    }
                }
            }
            segments.AddRange(toAdd);
            segments = TrimService.NormalizeSegments(segments);
            RefreshSegments();
            UpdateSegmentSummary();
            // 正常模式：加完一段，滑尺自动移到这段之后（起点=刚加的段的终点），
            // 下一段接着往后加，不然滑尺还停在原地，第二段一加就和第一段重叠。
            // 刚加的段已经到视频末尾了，就回到全片范围，方便再挑前面的段。
            // 反选模式不跳：补集已经加完，滑尺仍停在排除区间上，方便看/调。
            // 不管哪种，活动滑块都指回起点：接下来键盘微调/预览都跟起点走，
            // 不会落在终点滑块上。
            if (!inverted)
            {
                if (e >= totalSeconds)
                {
                    rangeTrack.StartValue = 0;
                    rangeTrack.EndValue = (int)Math.Round(totalSeconds * 1000.0);
                }
                else
                {
                    rangeTrack.EndValue = (int)Math.Round(totalSeconds * 1000.0);
                    rangeTrack.StartValue = (int)Math.Round(e * 1000.0);
                }
            }
            rangeTrack.SetActiveHandle(RangeTrackBar.Thumb.Start);
        }

        /// <summary>反选开关：切换反选状态，游标方向镜像，按钮换底色明示开着。</summary>
        private void ToggleInvert()
        {
            inverted = !inverted;
            if (rangeTrack != null)
            {
                rangeTrack.Inverted = inverted;
            }
            UpdateInvertButton();
        }

        private void UpdateInvertButton()
        {
            if (btnInvert == null) return;
            if (inverted)
            {
                btnInvert.Text = "反选";
                btnInvert.BackColor = Theme.Accent;
                btnInvert.ForeColor = Theme.OnAccent;
                btnInvert.FlatAppearance.BorderColor = Theme.Accent;
            }
            else
            {
                btnInvert.Text = "反选";
                btnInvert.BackColor = Theme.Panel;
                btnInvert.ForeColor = Theme.Text;
                btnInvert.FlatAppearance.BorderColor = Theme.Border;
            }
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
            UpdateSegmentSummary();
        }

        private void UpdateSegmentSummary()
        {
            lblInfo.Text = "共 " + segments.Count + " 段，合计 " + TimeInputControl.FormatTime(segments.Sum(x => x.Duration));
            lblInfo.ForeColor = Theme.Dim;
        }

        private void RefreshSegments()
        {
            segList.Items.Clear();
            for (int i = 0; i < segments.Count; i++)
            {
                Segment g = segments[i];
                segList.Items.Add(CircledNumber(i + 1) + " " + TimeInputControl.FormatTime(g.Start) + " → " + TimeInputControl.FormatTime(g.End) + "（" + g.Duration.ToString("0.###", CultureInfo.InvariantCulture) + "s）");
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
            // 和 BuildSingle 一样：唯一的列必须显式 Percent 100，不然列宽走默认自适应。
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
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
                BackColor = Theme.Input,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                AllowDrop = true
            };
            // 合并列表拖动调顺序：拖起一项，放到目标项的上半部分插到它前面、
            // 下半部分插到它后面，拖到空白处放最后。动的是 mergeVideos 本身，
            // 再走 RefreshMergeList 重填列表，合并就按排好的顺序拼。
            mergeList.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                int idx = mergeList.IndexFromPoint(e.Location);
                if (idx >= 0) mergeList.DoDragDrop(idx, DragDropEffects.Move);
            };
            mergeList.DragOver += (s, e) => { e.Effect = DragDropEffects.Move; };
            mergeList.DragDrop += (s, e) =>
            {
                if (!e.Data.GetDataPresent(typeof(int))) return;
                int from = (int)e.Data.GetData(typeof(int));
                Point p = mergeList.PointToClient(new Point(e.X, e.Y));
                int to = mergeList.IndexFromPoint(p);
                if (to < 0) to = mergeVideos.Count;
                else
                {
                    Rectangle r = mergeList.GetItemRectangle(to);
                    if (p.Y > r.Top + r.Height / 2) to++;
                }
                if (from < to) to--;
                if (from == to || from < 0 || to < 0 || to > mergeVideos.Count) return;
                string item = mergeVideos[from];
                mergeVideos.RemoveAt(from);
                mergeVideos.Insert(to, item);
                RefreshMergeList();
                mergeList.SelectedIndex = to;
            };
            ScrollBarHider.Attach(mergeList);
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

            // 列表初次填充走 RefreshMergeList（和"删除选中"同一条路），顺带把汇总提示也写上。
            RefreshMergeList();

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
            lblInfo.Text = "当前 " + mergeVideos.Count + " 个视频，将按列表顺序整段拼接（拖动可调顺序）";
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
                // 文本会被裁掉，位置也跟着乱。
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
            Button ok = NewBtn(okText, Theme.OnAccent);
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
            if (lblInfo != null) lblInfo.ForeColor = Theme.Dim;
            if (segList != null)
            {
                segList.BackColor = Theme.Input;
                segList.ForeColor = Theme.Text;
            }
            if (mergeList != null)
            {
                mergeList.BackColor = Theme.Input;
                mergeList.ForeColor = Theme.Text;
            }
            if (rangeTrack != null) rangeTrack.Invalidate();
            if (picPreview != null) picPreview.BackColor = Theme.Preview;
            foreach (Button b in btns)
            {
                if (b != btnOk)
                {
                    b.BackColor = Theme.Panel;
                    // 「添加」金字是语义色，别被统一刷成正文色
                    b.ForeColor = b.Text == "添加" ? Theme.Gold : Theme.Text;
                    b.FlatAppearance.BorderColor = Theme.Border;
                }
            }
            if (btnOk != null) btnOk.BackColor = Theme.Accent;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyTheme();
            Theme.ApplyNativeChrome(this);
            Theme.ApplyNativeParts(this);
            // 打开即为 0 秒游标生成首帧预览。
            SchedulePreview();
        }

        // 列表滚动条隐藏后，悬停滚轮若没被列表原生处理而冒泡到窗体，手动滚 TopIndex。
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A) // WM_MOUSEWHEEL
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                foreach (ListBox list in new[] { segList, mergeList })
                {
                    if (list != null && list.Visible &&
                        list.RectangleToScreen(list.ClientRectangle).Contains(x, y))
                    {
                        int lines = delta / 120 * 3;
                        if (lines == 0) lines = delta > 0 ? 1 : -1;
                        int maxTop = Math.Max(0, list.Items.Count - 1);
                        list.TopIndex = Math.Max(0, Math.Min(maxTop, list.TopIndex - lines));
                        return;
                    }
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopPreview();
            base.OnFormClosing(e);
        }

        // ---------------- 游标帧预览（单视频模式） ----------------
        // 抽帧方式复用 FramePickForm：ffmpeg 管道出 PNG + 毫秒缓存 + 150ms 防抖。
        // 生成串行化（busy/dirty）：一次只跑一个 ffmpeg，期间来的新目标记下来跑完再补——
        // 否则连续微调会互相取消、预览永远出不来（FramePickForm 的教训）。

        private void SchedulePreview()
        {
            if (previewClosing || picPreview == null) return;
            if (string.IsNullOrEmpty(ffmpegPath) || string.IsNullOrEmpty(videoPath)) return;
            long requestId = Interlocked.Increment(ref previewRequestId);
            int ms = PreviewTargetMs();
            lock (previewCacheLock)
            {
                if (previewCache.TryGetValue(ms, out Image cached))
                {
                    ShowPreviewImage(cached, requestId);
                    return;
                }
            }
            ShowNearestCachedFrame();
            if (previewTimer != null)
            {
                previewTimer.Stop();
                previewTimer.Start();
            }
        }

        private void RequestPreviewGeneration(bool dragQuality)
        {
            if (previewClosing) return;
            if (string.IsNullOrEmpty(ffmpegPath) || string.IsNullOrEmpty(videoPath)) return;
            if (Interlocked.CompareExchange(ref previewBusy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref previewDirty, 1);
                // 排队等补跑时用最新这次要求的画质（松手后的精确帧不要被拖动中的低清请求盖掉）。
                pendingDragQuality = dragQuality;
                return;
            }
            StartPreviewGeneration(dragQuality);
        }

        private void StartPreviewGeneration(bool dragQuality)
        {
            long requestId = Interlocked.Read(ref previewRequestId);
            long serial = Interlocked.Increment(ref previewGenerationSerial);
            Interlocked.Exchange(ref previewBusy, 1);
            int targetMs = PreviewTargetMs();
            CancellationToken token = previewCts != null ? previewCts.Token : CancellationToken.None;
            Task task = Task.Run(() => PreviewFrameAsync(requestId, targetMs, dragQuality, token), CancellationToken.None);
            previewTask = task;
            task.ContinueWith(t =>
            {
                // 只有"最新一次生成"结束时才释放占用，并把期间攒下的最新目标补跑一次。
                if (Interlocked.Read(ref previewGenerationSerial) == serial)
                {
                    Interlocked.Exchange(ref previewBusy, 0);
                    if (!previewClosing && Interlocked.Exchange(ref previewDirty, 0) == 1)
                    {
                        RequestPreviewGeneration(pendingDragQuality);
                    }
                }
            }, TaskScheduler.Default);
        }

        private async Task PreviewFrameAsync(long requestId, int targetMs, bool dragQuality, CancellationToken token)
        {
            if (previewClosing) return;
            // 排队期间可能已被别的生成填上缓存，先查一次。
            lock (previewCacheLock)
            {
                if (previewCache.TryGetValue(targetMs, out Image cached))
                {
                    ShowPreviewImage(cached, requestId);
                    return;
                }
            }
            double sec = FramePickForm.ClampSeekSeconds(totalSeconds, targetMs / 1000.0);
            string secStr = sec.ToString("0.###", CultureInfo.InvariantCulture);
            // 拖动中用 240 宽低清帧（快，画面能跟上滑块）；停稳后用 640 宽精确帧
            // （画布现在 640 宽，640 宽的帧正好 1:1 显示，不发虚）。
            string args = dragQuality
                ? FramePickForm.BuildFrameExtractArgs(videoPath, secStr, 240, 5, singleThread: true)
                : FramePickForm.BuildFrameExtractArgs(videoPath, secStr, 640, 3);
            Process proc = null;
            try
            {
                MediaProcessResult result = await MediaProcessRunner.RunAsync(
                    ffmpegPath,
                    args,
                    TimeSpan.FromSeconds(10),
                    captureStandardOutput: true,
                    captureStandardError: true,
                    cancellationToken: token,
                    processStarted: p => { proc = p; previewProcess = p; });
                if (result.TimedOut || result.Canceled || result.ExitCode != 0) return;
                byte[] bytes = result.StandardOutputBytes;
                if (bytes == null || bytes.Length == 0) return;
                Image newImage;
                using (var ms = new MemoryStream(bytes))
                using (var img = Image.FromStream(ms, false, false))
                {
                    // 立刻拷一份位图，和输出流脱钩，避免流释放后画图抛错。
                    newImage = new Bitmap(img);
                }
                lock (previewCacheLock)
                {
                    if (previewCache.Count >= 20)
                    {
                        int oldest = previewCache.Keys.Min();
                        previewCache[oldest]?.Dispose();
                        previewCache.Remove(oldest);
                    }
                    previewCache[targetMs] = newImage;
                }
                ShowPreviewImage(newImage, requestId);
            }
            catch (Exception ex)
            {
                Logger.Warn($"预览帧生成失败：{ex.Message}");
            }
            finally
            {
                if (proc != null && ReferenceEquals(previewProcess, proc))
                {
                    previewProcess = null;
                }
            }
        }

        // 拖动时先拿缓存里最近的一帧顶上，让画面跟着动；精确帧随后补上。
        // 节流 120ms，避免每动一格就往 UI 队列塞一次刷新。
        private void ShowNearestCachedFrame()
        {
            if (picPreview == null || !picPreview.IsHandleCreated) return;
            long nowTicks = DateTime.Now.Ticks;
            if ((nowTicks - lastNearestShowTicks) / 10000 < 120) return;
            int targetMs = PreviewTargetMs();
            Bitmap snapshot = null;
            lock (previewCacheLock)
            {
                if (previewCache.Count > 0)
                {
                    int nearestKey = previewCache.Keys.OrderBy(k => Math.Abs(k - targetMs)).First();
                    if (previewCache.TryGetValue(nearestKey, out Image nearest))
                    {
                        try { snapshot = new Bitmap(nearest); }
                        catch (Exception ex) { Logger.Warn($"预览图复制失败：{ex.Message}"); }
                    }
                }
            }
            if (snapshot == null) return;
            lastNearestShowTicks = nowTicks;
            SwapPreviewImage(snapshot);
        }

        // 两处换图共用：ShowNearestCachedFrame（拖动顶帧）与 ShowPreviewImage（精确帧）
        // 原来是两份逐行相同的 UiThread 回调，抽出来只改一处。
        private void SwapPreviewImage(Bitmap snapshot)
        {
            UiThread.InvokeAsync(picPreview, () =>
            {
                if (previewClosing) { try { snapshot.Dispose(); } catch { } return; }
                try
                {
                    var old = picPreview.Image;
                    picPreview.Image = snapshot;
                    old?.Dispose();
                }
                catch (Exception ex)
                {
                    try { snapshot.Dispose(); } catch { }
                    Logger.Warn($"预览图刷新失败：{ex.Message}");
                }
            });
        }

        // 渐进式刷新：只要比"已经画到界面上的那一次"新就画。
        // 不要求等于最新请求号——否则连续微调时每个结果都被判过期丢弃，预览一直不动。
        private void ShowPreviewImage(Image image, long requestId)
        {
            if (picPreview == null || !picPreview.IsHandleCreated) return;
            long shownBefore = Interlocked.Read(ref previewShownRequestId);
            if (requestId <= shownBefore) return;
            Interlocked.Exchange(ref previewShownRequestId, requestId);
            // image 可能来自 previewCache，随时会被淘汰或关窗清理时 Dispose：
            // 必须在缓存锁内完成复制，否则画到一半源图被释放会在 UI 线程抛错。
            Bitmap snapshot = null;
            lock (previewCacheLock)
            {
                try { if (image != null) snapshot = new Bitmap(image); }
                catch (Exception ex) { Logger.Warn($"预览图复制失败：{ex.Message}"); }
            }
            if (snapshot == null) return;
            SwapPreviewImage(snapshot);
        }

        private void StopPreview()
        {
            if (previewClosing) return;
            previewClosing = true;
            try { previewTimer?.Stop(); } catch { }
            try { previewTimer?.Dispose(); } catch { }
            previewTimer = null;
            try { livePreviewTimer?.Stop(); } catch { }
            try { livePreviewTimer?.Dispose(); } catch { }
            livePreviewTimer = null;
            try { previewCts?.Cancel(); } catch { }
            try
            {
                if (previewProcess != null && !previewProcess.HasExited)
                {
                    previewProcess.Kill(entireProcessTree: true);
                }
            }
            catch { }
            // 等正在跑的生成结束（最多 1.5 秒），避免关窗后还往已释放的 PictureBox 上画图。
            try { previewTask?.Wait(1500); } catch { }
            lock (previewCacheLock)
            {
                foreach (var kv in previewCache)
                {
                    try { kv.Value?.Dispose(); } catch { }
                }
                previewCache.Clear();
            }
            try { picPreview?.Image?.Dispose(); } catch { }
            if (picPreview != null) picPreview.Image = null;
            try { previewCts?.Dispose(); } catch { }
        }

        /// <summary>序号转带圈数字：1→① … 20→⑳；超过 20 用 "(21)" 兜底。</summary>
        private static string CircledNumber(int n)
        {
            if (n >= 1 && n <= 20)
            {
                return ((char)('\u2460' + n - 1)).ToString();
            }
            return "(" + n + ")";
        }
    }
}
