using System;
using System.Collections.Generic;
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
        private GhostButton btnFrame;
        private GhostButton btnTrim;
        private bool selected;
        private MainForm owner;
        private bool dragArmed;
        private bool dragMoved;
        // 右键按下已选卡片时先记下，松开且未拖动才打开合并：
        // 右键拖动是减选，按下瞬间就开合并窗会挡住减选。
        private bool rightMergeArmed;
        private Point rightMergeStartPt;
        private Control rightMergeSender;
        private Point dragStartPt;
        private Control dragSender;
        private Panel thumb;
        private Label lblName;
        private Label lblMeta;
        private Label lblStatus;
        private bool hover;
        private Image thumbImg;
        private ToolTip mergeTip;
        private ToolTip toolTip;
        public VideoItem Item { get; private set; }
        public bool ThumbStarted { get; set; }
        public bool Selected
        {
            get { return selected; }
            set { selected = value; Invalidate(); UpdateMergeTip(); }
        }

        public CardControl(VideoItem item, MainForm owner)
        {
            this.owner = owner;
            CardControl cardControl = this;
            Item = item;
            base.Height = 96;
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            EventHandler value = delegate { hover = true; Invalidate(); };
            base.MouseEnter += value;
            base.MouseLeave += delegate { hover = false; Invalidate(); };
            thumb = new Panel
            {
                Location = new Point(16, 16),
                Size = new Size(120, 68),
                BackColor = Theme.Preview
            };
            thumb.Paint += Thumb_Paint;
            thumb.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                // 从缩略图拖动框选/减选后松开不应误播；普通左键点击照常播放。
                // 抑制标志无论哪个键都要消费，免得残留挡住下一次左键点击。
                if (owner.ConsumeBoxSelectClickSuppression(thumb)) return;
                if (e.Button != MouseButtons.Left) return;
                cardControl.Play(owner);
            };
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
            btnTrim = new GhostButton(true)
            {
                Text = "剪辑",
                ForeColor = Theme.Gold,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnTrim.Click += delegate
            {
                if (!cardControl.Item.isImage) { owner.OpenCut(cardControl.Item); }
            };
            base.Controls.Add(btnTrim);
            base.Controls.Add(btnFrame);
            // 图片既不能选帧也不能剪辑，两个按钮对它是死的，直接不显示
            btnFrame.Visible = !item.isImage;
            btnTrim.Visible = !item.isImage;
            AllowDrop = true;
            DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += (s, e) =>
            {
                // 从资源管理器拖文件进来：添加到列表（卡片间的合并拖拽已改成右击菜单，不再走这里）。
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                owner.AddFiles(files.ToList());
            };
            // 点击卡片=选中/取消；右击已选中的视频卡片=直接打开无损合并。
            // 子控件（文字标签、缩略图）会吃掉鼠标事件，不挂到它们身上，
            // 点名字/点缩略图就选不中卡片，高亮出不来——这就是之前高亮时灵时不灵的原因。
            base.MouseDown += Card_MouseDown;
            base.MouseMove += Card_MouseMove;
            base.MouseUp += Card_MouseUp;
            lblName.MouseDown += Card_MouseDown;
            lblName.MouseMove += Card_MouseMove;
            lblName.MouseUp += Card_MouseUp;
            lblMeta.MouseDown += Card_MouseDown;
            lblMeta.MouseMove += Card_MouseMove;
            lblMeta.MouseUp += Card_MouseUp;
            lblStatus.MouseDown += Card_MouseDown;
            lblStatus.MouseMove += Card_MouseMove;
            lblStatus.MouseUp += Card_MouseUp;
            // 缩略图：左键点 = 播放（不切换选中）；MouseUp 复位并处理右键合并。
            thumb.MouseDown += Card_MouseDown;
            thumb.MouseMove += Card_MouseMove;
            thumb.MouseUp += Card_MouseUp;
            toolTip = Theme.NewToolTip();
            toolTip.SetToolTip(thumb, item.isImage ? "封面图片" : "点击播放视频");
            toolTip.SetToolTip(btnFrame, "点击选取视频帧作为封面");
            toolTip.SetToolTip(btnTrim, "点击无损剪辑，另存为新文件");
            // 高亮的视频卡片上悬浮：提示右击合并（右击直接打开合并窗，不再经过一层菜单）。
            mergeTip = Theme.NewToolTip();
            UpdateMergeTip();
            base.Resize += delegate { LayoutButtons(); };
            LayoutButtons();
        }

        private void Card_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragArmed = true;
                dragMoved = false;
                dragStartPt = e.Location;
                dragSender = sender as Control;
            }
            else if (e.Button == MouseButtons.Right && selected && !Item.isImage)
            {
                // 高亮的视频卡片上右击：松开且未拖动时直接打开无损合并
                // （菜单只有一项，再弹一层菜单是多余步骤）。
                // 延到 MouseUp 是因为右键拖动现在是减选，不能按下就开窗。
                rightMergeArmed = true;
                rightMergeStartPt = e.Location;
                rightMergeSender = sender as Control;
            }
        }

        private void Card_MouseMove(object sender, MouseEventArgs e)
        {
            // 只有按住左键才算拖拽；否则一次缩略图点击后残留的 dragArmed 会在悬停移动时误判。
            // 移动超过 6px 就算拖动，松开时不切换选中（合并已改成右击菜单，不再从拖动触发）。
            if (dragArmed && !dragMoved && e.Button == MouseButtons.Left)
            {
                if (Math.Abs(e.X - dragStartPt.X) + Math.Abs(e.Y - dragStartPt.Y) > 6)
                {
                    dragMoved = true;
                }
            }
        }

        private void Card_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                bool armed = rightMergeArmed;
                rightMergeArmed = false;
                // 右键拖动减选后松开不弹合并；抑制标志由框选逻辑在
                // 跨过阈值时置位，这里消费掉。松开点在控件外也不合并。
                // 快拖时 MouseMove 可能被合并/丢失、框选逻辑没机会置抑制标志，
                // 所以松开点离按下点超过同一阈值（曼哈顿 6px）也按拖动处理，
                // 不开合并——合并只认原地右键单击。
                var control = sender as Control;
                bool inPlace = control != null && control == rightMergeSender &&
                    Math.Abs(e.X - rightMergeStartPt.X) +
                    Math.Abs(e.Y - rightMergeStartPt.Y) <= 6;
                rightMergeSender = null;
                if (armed && inPlace &&
                    !owner.ConsumeBoxSelectClickSuppression(control) &&
                    control.ClientRectangle.Contains(e.Location) &&
                    selected && !Item.isImage)
                {
                    DoMerge();
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            // 缩略图左键点是播放、不切换选中，MouseUp 只复位
            // （点击抑制由缩略图自己的 MouseClick 消费）。
            if (sender == thumb)
            {
                dragArmed = false;
                return;
            }
            if (dragArmed)
            {
                dragArmed = false;
                // 快拖丢了 MouseMove 时 dragMoved 与框选抑制标志都没置位，
                // 靠松开距离兜底（与右键合并同一阈值）：远离按下点是拖动，
                // 不切换选中。坐标与按下点同属一个控件才可比。
                bool inPlace = sender as Control == dragSender &&
                    MainForm.IsInPlaceClick(dragStartPt, e.Location);
                dragSender = null;
                if (!inPlace)
                {
                    if (owner != null)
                        owner.ConsumeBoxSelectClickSuppression(sender as Control);
                    return;
                }
                // 从卡片拖动框选后松开不应再切换这张卡的选中状态。
                if (owner.ConsumeBoxSelectClickSuppression(sender as Control))
                    return;
                if (!dragMoved)
                {
                    // 纯点击：切换选中，交给 MainForm 汇总状态
                    bool next = !selected;
                    Selected = next;
                    owner.ToggleCardSelected(this, next);
                }
            }
        }

        internal void ResetMouseDragState()
        {
            dragArmed = false;
            dragMoved = false;
            dragSender = null;
            rightMergeArmed = false;
            rightMergeSender = null;
        }

        // 右击直接合并。只认视频卡片；不足两个时右击什么都不发生
        // （不弹菜单、不开合并窗、也不提示——选中 1 个时就该是这样）。
        // 选中含图片时图片不进拼接，作合并后视频的封面。
        private void DoMerge()
        {
            List<string> paths = owner.GetSelectedCardPaths();
            if (paths.Count < 2)
            {
                return;
            }
            owner.OpenMergeCut(paths, Item, owner.GetSelectedCoverImagePath());
        }

        // 高亮的视频卡片上悬浮提示右击合并；没选中或是图片卡片时不提示
        // （图片不能合并，右击也不会弹菜单）。
        private void UpdateMergeTip()
        {
            if (mergeTip == null) return;
            string tip = (selected && !Item.isImage) ? "右击进行无损合并" : string.Empty;
            mergeTip.SetToolTip(this, tip);
            if (lblName != null) mergeTip.SetToolTip(lblName, tip);
            if (lblMeta != null) mergeTip.SetToolTip(lblMeta, tip);
            if (lblStatus != null) mergeTip.SetToolTip(lblStatus, tip);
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
            // 状态色是导入时按当时主题存进 VideoItem 的，切换主题后
            // 「待处理/图片封面」两类语义色要按新主题刷新，不然残留旧色。
            if (Item.status == "待处理") Item.statusColor = Theme.Dim;
            else if (Item.isImage) Item.statusColor = Theme.Gold;
            BackColor = Theme.Card;
            thumb.BackColor = Theme.Preview;
            lblName.ForeColor = Theme.Text;
            lblMeta.ForeColor = Theme.Dim;
            lblStatus.ForeColor = Item.statusColor;
            btnFrame.ForeColor = Theme.Gold;
            btnTrim.ForeColor = Theme.Gold;
            Theme.StyleToolTip(toolTip);
            Theme.StyleToolTip(mergeTip);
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
                btnTrim.Size = new Size(buttonWidth, btnH);
                // 竖排：选帧封面在上、剪辑在下（用户用习惯了）；图片卡片两个按钮都不显示
                btnFrame.Location = new Point(w - rightMargin - buttonWidth, 16);
                int trimTop = Item.isImage ? 16 : btnFrame.Bottom + gap;
                btnTrim.Location = new Point(w - rightMargin - buttonWidth, trimTop);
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
            using (Pen pen = new Pen(selected ? Theme.Accent : (hover ? Theme.HoverBorder : Theme.Dimmer), selected ? 2.6f : 1.2f))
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
