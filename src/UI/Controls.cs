using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VideoRename
{
    // ------------------ DotButton -----------------
    internal class DotButton : Control
    {
        private string kind;
        private Color dotColor = Color.FromArgb(255, 200, 195, 184);

        public DotButton(string kind)
        {
            this.kind = kind;
            base.Size = new Size(20, 20);
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Color color = dotColor;
            if (kind == "close") color = Color.FromArgb(255, 224, 102, 92);
            else if (kind == "max") color = Color.FromArgb(255, 158, 196, 125);
            else if (kind == "dark") color = (Theme.Dark ? Color.White : Color.FromArgb(255, 30, 30, 30));
            using SolidBrush brush = new SolidBrush(color);
            e.Graphics.FillEllipse(brush, 4, 4, 12, 12);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            dotColor = (Theme.Dark ? Color.FromArgb(255, 190, 190, 190) : Color.FromArgb(255, 120, 112, 96));
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            dotColor = ((kind == "close") ? Color.FromArgb(255, 224, 102, 92) : ((kind == "max") ? Color.FromArgb(255, 158, 196, 125) : ((!((kind == "dark"))) ? Color.FromArgb(255, 200, 195, 184) : (Theme.Dark ? Color.White : Color.FromArgb(255, 30, 30, 30)))));
            Invalidate();
        }
    }

    // ------------------ FadeOverlay -----------------
    internal class FadeOverlay : Control
    {
        private bool top;
        private float level;

        public float Level
        {
            get { return level; }
            set { level = value; Invalidate(); }
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 32; return cp; }
        }

        public FadeOverlay(bool top)
        {
            this.top = top;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            base.Enabled = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (level <= 0.01f) return;
            Graphics g = e.Graphics;
            int alpha = (int)(200f * Math.Min(1f, level));
            Color c1 = (top ? Color.FromArgb(alpha, Theme.BG) : Color.Transparent);
            Color c2 = (top ? Color.Transparent : Color.FromArgb(alpha, Theme.BG));
            using LinearGradientBrush brush = new LinearGradientBrush(base.ClientRectangle, c1, c2, LinearGradientMode.Vertical);
            g.FillRectangle(brush, base.ClientRectangle);
        }
    }

    // ------------------ GhostButton -----------------
    internal class GhostButton : Control
    {
        private bool hovered;
        private bool borderless;

        public GhostButton(bool borderless)
        {
            this.borderless = borderless;
            base.Size = new Size(80, 28);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }

       protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (borderless) BackColor = Color.Transparent;

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            if (Enabled)
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, ForeColor, flags);
            }
            else
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, Color.Gray, flags);
            }

            if (borderless) return;

            Rectangle rect = new Rectangle(1, 1, base.Width - 3, base.Height - 3);
            Color back = hovered ? Theme.Drop : Theme.Panel;
            using (SolidBrush brush = new SolidBrush(back))
                g.FillRectangle(brush, rect);
            using (Pen pen = new Pen(Theme.Border, 1f))
                g.DrawRectangle(pen, rect);
        }
    }

    // ------------------ CardControl -----------------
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
            BackColor = Theme.Back;
            Cursor = Cursors.Hand;
            // Initialize animation targets to current position to prevent issues if StopEntranceAnimation called before PlayEntrance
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
            thumb.Cursor = Cursors.Hand;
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
            lblName.DoubleClick += (s, e) => StartEditName();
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
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { string[] files = (string[])e.Data.GetData(DataFormats.FileDrop); owner.AddFiles(files.ToList()); };

ToolTip toolTip = new ToolTip();
			toolTip.SetToolTip(thumb, "点击播放视频");
			toolTip.SetToolTip(btnFrame, "点击选取视频帧作为封面");
			toolTip.SetToolTip(btnRemove, "点击移除此项");
            base.Resize += delegate { LayoutButtons(); };
            LayoutButtons();
        }

        private TextBox editNameBox;
        private void StartEditName()
        {
            if (Item.isImage) return;
            if (editNameBox != null && editNameBox.Visible) return;
            
            editNameBox = new TextBox
            {
                Text = Item.name,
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
                { e.SuppressKeyPress = true; CommitRename(); }
                else if (e.KeyCode == Keys.Escape)
                { editNameBox.Visible = false; base.Controls.Remove(editNameBox); editNameBox.Dispose(); editNameBox = null; }
            };
            editNameBox.LostFocus += (s, e) => CommitRename();
            base.Controls.Add(editNameBox);
            editNameBox.Focus();
            editNameBox.SelectAll();
            lblName.Visible = false;
        }
        
        private void CommitRename()
        {
            if (editNameBox == null || !editNameBox.Visible) return;
            string newName = editNameBox.Text.Trim();
            editNameBox.Visible = false;
            base.Controls.Remove(editNameBox);
            editNameBox.Dispose();
            editNameBox = null;
            lblName.Visible = true;
            
            if (string.IsNullOrEmpty(newName) || newName == Item.name) return;
            try
            {
                string dir = System.IO.Path.GetDirectoryName(Item.path);
                string ext = System.IO.Path.GetExtension(Item.path);
                string newPath = System.IO.Path.Combine(dir, newName + ext);
                if (System.IO.File.Exists(newPath)) return;
                System.IO.File.Move(Item.path, newPath);
                Item.path = newPath;
                Item.name = newName;
                lblName.Text = newName;
            }
            catch { }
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

        // New method to stop entrance animation without changing position
        // (LayoutCards will set the correct position after calling this)
        public void StopEntranceAnimation()
        {
            if (animTimer != null && animTimer.Enabled)
            {
                animTimer.Enabled = false;
                AnimPlayed = true;
                // Immediately snap to target position to prevent any pending timer ticks from moving it
                // Also update animStartY to match animTargetY so any queued tick won't move card back
                base.Location = new Point(base.Location.X, animTargetY);
                animStartY = animTargetY;
            }
        }

        // Called after LayoutCards.SetBounds to update animTargetY so any pending timer tick won't move card
        public void UpdateAnimTargetY()
        {
            animTargetY = base.Location.Y;
            animStartY = animTargetY; // Critical: prevent residual ticks from moving card back
        }

        // Reset animation state for new cards so they animate on first appearance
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
			BackColor = Theme.Back;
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
            try { return FormatSizeA(new FileInfo(item.path).Length); }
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

                // Right-aligned buttons: [选帧封面] on top, [删除] on bottom (vertical stack)
                // Fixed sizes avoid truncation while keeping both buttons aligned.
                int buttonWidth = 120;
                btnFrame.Size = new Size(buttonWidth, btnH);
                btnRemove.Size = new Size(buttonWidth, btnH);
                btnFrame.Location = new Point(w - rightMargin - buttonWidth, 16);
                btnRemove.Location = new Point(w - rightMargin - buttonWidth, btnFrame.Bottom + gap);

                // Ensure buttons don't go off left edge (minimum card width ~200)
                // Dynamic label width: fit between thumb (152) and buttons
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
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Rectangle rect = thumb.ClientRectangle;
            // Inset by 1px to ensure border is fully visible and not clipped at edges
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
                // Draw play triangle on top of thumbnail
            }
            int n5 = rect.X + rect.Width / 2;
            int n6 = rect.Y + rect.Height / 2;
            if (Item.isImage)
            {
                using (SolidBrush brush = new SolidBrush(Theme.Gold))
                {
                    PointF[] pts = { new PointF(n5 - 6, n6 - 10), new PointF(n5 - 6, n6 + 10), new PointF(n5 + 10, n6) };
                    g.FillPolygon(brush, pts);
                    return;
                }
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
