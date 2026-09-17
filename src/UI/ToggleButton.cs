using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{

    public class ToggleButton : Button
    {
        bool on;
        public bool On { get { return on; } set { on = value; Invalidate(); } }

        public ToggleButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = ClientRectangle;
            int h = r.Height - 4;
            int w = r.Width - 4;
            using (SolidBrush bg = new SolidBrush(on ? Theme.Accent : Theme.Border))
            using (SolidBrush knob = new SolidBrush(Color.White))
            {
                FillRoundedRectangle(g, bg, r.X + 2, r.Y + 2, w, h, h / 2);
                int kx = on ? r.Right - h - 4 : r.X + 4;
                g.FillEllipse(knob, kx, r.Y + 2, h, h);
            }
        }

        private static void FillRoundedRectangle(Graphics g, Brush brush, int x, int y, int width, int height, int radius)
        {
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(x, y, radius * 2, radius * 2, 180, 90);
                path.AddArc(x + width - radius * 2, y, radius * 2, radius * 2, 270, 90);
                path.AddArc(x + width - radius * 2, y + height - radius * 2, radius * 2, radius * 2, 0, 90);
                path.AddArc(x, y + height - radius * 2, radius * 2, radius * 2, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            on = !on;
            Invalidate();
            base.OnClick(e);
        }
    }
}
