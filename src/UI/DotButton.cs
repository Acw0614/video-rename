using System;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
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
}