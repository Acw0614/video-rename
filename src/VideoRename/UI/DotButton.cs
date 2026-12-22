using System;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
    internal class DotButton : Control
    {
        private string kind;
        // 同 GhostButton：普通 Control 的 Click 左右键都会触发，
        // 标题栏圆点（最小化/最大化/关闭/夜间）只认左键。
        private MouseButtons lastMouseDownButton = MouseButtons.None;
        private Color dotColor = Color.FromArgb(255, 200, 195, 184);

        public DotButton(string kind)
        {
            this.kind = kind;
            base.Size = new Size(20, 20);
            Cursor = Cursors.Hand;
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
}