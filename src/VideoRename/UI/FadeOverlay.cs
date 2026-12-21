using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoRename
{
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

        protected override void WndProc(ref Message m)
        {
            // 纯视觉渐变层：鼠标命中穿透到下面的卡片/列表，
            // 否则列表上下各 36px 会成为点不中、也起不了框选的死区。
            if (m.Msg == 0x0084) // WM_NCHITTEST
            {
                m.Result = (System.IntPtr)(-1); // HTTRANSPARENT
                return;
            }
            base.WndProc(ref m);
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
}