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