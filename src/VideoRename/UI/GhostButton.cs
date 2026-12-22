using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoRename
{
    internal class GhostButton : Control
    {
        private bool hovered;
        private bool borderless;
        // 自绘按钮基于普通 Control，Click 事件左右键都会触发；
        // 记下按下的是哪个键，只让左键（和键盘）触发 Click。
        private MouseButtons lastMouseDownButton = MouseButtons.None;

        public GhostButton(bool borderless)
        {
            this.borderless = borderless;
            base.Size = new Size(80, 28);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            lastMouseDownButton = e.Button;
            base.OnMouseDown(e);
        }

        protected override void OnClick(EventArgs e)
        {
            MouseButtons button = lastMouseDownButton;
            lastMouseDownButton = MouseButtons.None;
            if (button == MouseButtons.Right || button == MouseButtons.Middle)
                return;
            base.OnClick(e);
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
}