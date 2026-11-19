using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VideoRename
{
    internal class CardControl : Panel
    {
        private Panel thumb;
        private Label lblName;
        private Label lblMeta;
        private Label lblStatus;
        private GhostButton btnFrame;
        private GhostButton btnRemove;
        private bool hover;
        private Image thumbImg;
        private Timer animTimer;
        private int animStartY;
        private int animTargetY;
        private int animDelay;
        private int animFrames;
        public VideoItem Item { get; private set; }
        public bool AnimPlayed { get; private set; }
        public bool ThumbStarted { get; set; }

        public CardControl(VideoItem item, MainForm owner)
        {
            CardControl cardControl = this;
            Item = item;
            base.Height = 96;
            BackColor = Theme.BG;
            Cursor = Cursors.Hand;
            animStartY = base.Location.Y;
            animTargetY = base.Location.Y;
            EventHandler value = delegate { hover = true; Invalidate(); };
            base.MouseEnter += value;
            base.MouseLeave += delegate { hover = false; Invalidate(); };
            animTimer = new Timer();
            animTimer.Interval = 16;
            animTimer.Tick += delegate
            {
                if (animDelay > 0) { animDelay--; }
                else
                {
                    animFrames--;
                    float num = 1f - (float)animFrames / 10f;
                    if (num >= 1f)
                    {
                        num = 1f;
                        animTimer.Enabled = false;
                        AnimPlayed = true;
                    }
                    float num2 = 1f - (1f - num) * (1f - num);
                    base.Location = new Point(base.Location.X, animStartY + (int)((float)(animTargetY - animStartY) * num2));
                    Invalidate();
                }
            };
            thumb = new Panel
            {
                Location = new Point(16, 16),
                Size = new Size(120, 68),
                BackColor = Color.FromArgb(32, 32, 32)
            };
            thumb.Paint += Thumb_Paint;
            thumb.Click += delegate { cardControl.Play(owner); };
            // 图片点缩略图没有动作，别用手型/播放提示骗人
            thumb.Cursor = item.isImage ? Cursors.Default : Cursors.Hand;
            base.Controls.Add(thumb);
            lblName = new Label
            {
                Text = item.name,
                AutoEllipsis = true,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Location = new Point(152, 14),
                Size = new Size(240, 26)
            };
            lblMeta = new Label
            {
                Text = MetaText(item),
                AutoEllipsis = true,
                ForeColor = Theme.Dim,
                Font = new Font("Microsoft YaHei UI", 9f),
                Location = new Point(152, 42),
                Size = new Size(240, 24)
            };
            lblStatus = new Label
            {
                Text = item.status,
                AutoEllipsis = true,
                ForeColor = item.statusColor,
                Font = new Font("Microsoft YaHei UI", 9f),
                Location = new Point(152, 66),
                Size = new Size(240, 24)
            };
            base.Controls.Add(lblName);
            lblName.DoubleClick += (s, e) => StartEditName(owner);
            base.Controls.Add(lblMeta);
            base.Controls.Add(lblStatus);
            btnFrame = new GhostButton(true)
            {
                Text = "选帧封面",
                ForeColor = Theme.Gold,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnFrame.Click += delegate
            {
                if (!cardControl.Item.isImage) { owner.OpenFramePicker(cardControl.Item); }
            };
            btnRemove = new GhostButton(true)
            {
                Text = "移除",
                ForeColor = Theme.Dim,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnRemove.Click += delegate { owner.RemoveCard(cardControl); };
            base.Controls.Add(btnRemove);
            base.Controls.Add(btnFrame);
            // 图片不能选帧，这个按钮对它是死的，直接不显示
            btnFrame.Visible = !item.isImage;
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { string[] files = (string[])e.Data.GetData(DataFormats.FileDrop); owner.AddFiles(files.ToList()); };
            ToolTip toolTip = new ToolTip();
            toolTip.SetToolTip(thumb, item.isImage ? "封面图片" : "点击播放视频");
            toolTip.SetToolTip(btnFrame, "点击选取视频帧作为封面");
            toolTip.SetToolTip(btnRemove, "点击移除此项");
            base.Resize += delegate { LayoutButtons(); };
            LayoutButtons();
        }

        private TextBox editNameBox;
        private void StartEditName(MainForm owner)
        {
            if (Item.isImage) return;
            if (editNameBox != null && editNameBox.Visible) return;
            editNameBox = new TextBox
            {
                // 只编辑主名：扩展名不进框、不可改——与资源管理器 F2 行为一致。
                // 之前预填完整文件名，用户保留 .mp4 提交会拼出 t1.mp4.mp4（双扩展名），
                // 再处理一次就累积出双【】——用户报的误会正是从这里来的
                Text = Path.GetFileNameWithoutExtension(Item.name),
                Font = lblName.Font,
                ForeColor = lblName.ForeColor,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = lblName.Location,
                Size = lblName.Size
            };
            editNameBox.SelectAll();
            editNameBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                { e.SuppressKeyPress = true; CommitRename(owner); }
                else if (e.KeyCode == Keys.Escape)
                { editNameBox.Visible = false; base.Controls.Remove(editNameBox); editNameBox.Dispose(); editNameBox = null; }
            };
            editNameBox.LostFocus += (s, e) => CommitRename(owner);
            base.Controls.Add(editNameBox);
            editNameBox.Focus();
            editNameBox.SelectAll();
            lblName.Visible = false;
        }

        private void CommitRename(MainForm owner)
        {
            if (editNameBox == null || !editNameBox.Visible) return;
            string newBase = editNameBox.Text.Trim();   // 框里只有主名，扩展名不参与编辑
            editNameBox.Visible = false;
            base.Controls.Remove(editNameBox);
            editNameBox.Dispose();
            editNameBox = null;
            lblName.Visible = true;
            string oldBase = Path.GetFileNameWithoutExtension(Item.name);
            if (string.IsNullOrEmpty(newBase) || newBase == oldBase) return;
            try
            {
                string dir = Path.GetDirectoryName(Item.path);
                string ext = Path.GetExtension(Item.path);
                // 兜底：用户仍可能把完整文件名（含扩展名）粘贴进框里，不重复拼扩展名
                string newFileName;
                if (newBase.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    newFileName = newBase;
                else
                    newFileName = newBase + ext;
                string newPath = Path.Combine(dir, newFileName);
                if (File.Exists(newPath)) return;
                string oldPath = Item.path;
                File.Move(oldPath, newPath);
                Item.path = newPath;
                Item.name = newFileName;
                lblName.Text = newFileName;

                // 附属文件单独一层 try：此时改名已经成功，
                // 混进外层 catch 会记成"卡片改名失败"，把日志指错方向。
                // 只有视频卡片带走同名附属文件（书签/字幕/图片）；
                // 图片卡片不能再拖别的同名文件改名，否则两个同名实体会互相拉扯。
                if (!Item.isImage)
                {
                    try
                    {
                        // attempts: 1 —— 这里跑在 UI 线程，重试的等待会冻住界面，
                        // 而被占用的文件也不会在这几百毫秒里放开。
                        SidecarMoveResult side = SidecarFiles.MoveAlong(oldPath, newPath, attempts: 1);
                        if (side.Issues.Count > 0)
                        {
                            owner.UpdateStatus(Item, $"附属文件未跟随：{string.Join("、", side.Issues)}", Theme.Gold);
                        }
                        if (side.Moved.Count > 0)
                        {
                            owner.SyncSidecarReferences(side.Moved);
                        }
                    }
                    catch (Exception sideEx)
                    {
                        Logger.Warn($"卡片改名后附属文件处理异常：{sideEx.Message}");
                    }
                }
            }
            catch (Exception renameEx)
            {
                // 原来是空 catch：改名没成功时用户只会看到"点了没反应"
                Logger.Warn($"卡片改名失败：{Path.GetFileName(Item.path)} -> {renameEx.Message}");
            }
        }

        private void Play(MainForm owner)
        {
            if (Item.isImage) { return; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Item.path);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }

        public void PlayEntrance(int startY, int targetY, int delayMs)
        {
            animStartY = startY;
            animTargetY = targetY;
            animDelay = delayMs / 16;
            animFrames = 10;
            base.Location = new Point(base.Location.X, startY);
            animTimer.Enabled = true;
        }

        public void StopEntranceAnimation()
        {
            if (animTimer != null && animTimer.Enabled)
            {
                animTimer.Enabled = false;
                AnimPlayed = true;
                base.Location = new Point(base.Location.X, animTargetY);
                animStartY = animTargetY;
            }
        }

        public void UpdateAnimTargetY()
        {
            animTargetY = base.Location.Y;
            animStartY = animTargetY;
        }

        public void ResetAnimationState()
        {
            AnimPlayed = false;
        }

        public void SkipAnimation()
        {
            if (animTimer != null) animTimer.Enabled = false;
            AnimPlayed = true;
        }

        public void SetThumb(Image img)
        {
            thumbImg = img;
            if (thumb != null) { thumb.Invalidate(); }
        }

        public void RefreshMeta()
        {
            lblName.Text = Item.name;
            lblMeta.Text = MetaText(Item);
            lblStatus.Text = Item.status;
            lblStatus.ForeColor = Item.statusColor;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.BG;
            thumb.BackColor = Theme.Drop;
            lblName.ForeColor = Theme.Text;
            lblMeta.ForeColor = Theme.Dim;
            lblStatus.ForeColor = Item.statusColor;
            btnFrame.ForeColor = Theme.Gold;
            btnRemove.ForeColor = Theme.Dim;
            Invalidate();
        }

        private string MetaText(VideoItem item)
        {
            if (item.isImage) { return "图片封面"; }
            try
            {
                if (!File.Exists(item.path)) return "";
                return FormatSizeA(new FileInfo(item.path).Length);
            }
            catch { return ""; }
        }

        private static string FormatSizeA(long bytes)
        {
            if (bytes <= 0) { return "0 B"; }
            string[] array = { "B", "KB", "MB", "GB" };
            int num = (int)Math.Floor(Math.Log(bytes, 1024.0));
            return ((double)bytes / Math.Pow(1024.0, num)).ToString("0.##") + " " + array[num];
        }

        private void LayoutButtons()
        {
            if (btnFrame != null)
            {
                int w = base.Width;
                int rightMargin = 12;
                int btnH = 28;
                int gap = 6;
                int buttonWidth = 120;
                btnFrame.Size = new Size(buttonWidth, btnH);
                btnRemove.Size = new Size(buttonWidth, btnH);
                btnFrame.Location = new Point(w - rightMargin - buttonWidth, 16);
                // 图片卡片只有「移除」，让它顶到缩略图上沿对齐，不留空档
                int removeTop = Item.isImage ? 16 : btnFrame.Bottom + gap;
                btnRemove.Location = new Point(w - rightMargin - buttonWidth, removeTop);
                int btnW = buttonWidth;
                int labelW = Math.Max(80, w - 152 - btnW - 24);
                if (lblName != null) lblName.Width = labelW;
                if (lblMeta != null) lblMeta.Width = labelW;
                if (lblStatus != null) lblStatus.Width = labelW;
            }
        }

        private void Thumb_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = thumb.ClientRectangle;
            using (Pen pen = new Pen(Theme.Gold, 1f))
            {
                g.DrawRectangle(pen, rect.X + 1, rect.Y + 1, rect.Width - 3, rect.Height - 3);
            }
            if (thumbImg != null)
            {
                int n = 2;
                Rectangle r = new Rectangle(rect.X + n, rect.Y + n, rect.Width - n * 2, rect.Height - n * 2);
                float n2 = Math.Min((float)rect.Width / (float)thumbImg.Width, (float)rect.Height / (float)thumbImg.Height);
                int n3 = (int)((float)thumbImg.Width * n2);
                int n4 = (int)((float)thumbImg.Height * n2);
                g.DrawImage(thumbImg, r.X + (r.Width - n3) / 2, r.Y + (r.Height - n4) / 2, n3, n4);
            }
            int n5 = rect.X + rect.Width / 2;
            int n6 = rect.Y + rect.Height / 2;
            // 图片不是视频：不画播放三角标（点缩略图也没有播放动作，画了就是个假按钮）
            if (Item.isImage)
            {
                return;
            }
            int n7 = Math.Min(rect.Width, rect.Height) / 4;
            using (SolidBrush brush2 = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            {
                g.FillEllipse(brush2, n5 - n7, n6 - n7, n7 * 2, n7 * 2);
            }
            using (SolidBrush brush3 = new SolidBrush(Color.FromArgb(230, Color.White)))
            {
                int n8 = n7 * 3 / 5;
                PointF[] pts2 = { new PointF(n5 - n8 / 2, n6 - n8), new PointF(n5 - n8 / 2, n6 + n8), new PointF(n5 + n8 / 2, n6) };
                g.FillPolygon(brush3, pts2);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(hover ? Color.FromArgb(255, 201, 168, 118) : Theme.Border, 1.2f))
            {
                Rectangle rect = new Rectangle(1, 1, base.Width - 2, base.Height - 2);
                e.Graphics.DrawRectangle(pen, rect);
            }
            if (Item.status == "待处理" || Item.status.StartsWith("正在导入") || Item.status.StartsWith("图片封面"))
            {
                lblStatus.Text = Item.status;
                lblStatus.ForeColor = Item.statusColor;
            }
        }
    }
}
