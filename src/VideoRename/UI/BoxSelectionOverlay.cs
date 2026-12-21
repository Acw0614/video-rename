using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
    /// <summary>
    /// 框选橡皮筋的顶层透明覆盖层。矩形必须画在卡片等子控件之上；
    /// 若画在 cardsPanel 的 Paint 里，卡片作为子控件永远会盖住它，
    /// 只剩间隙里能看到选框。覆盖层只在拖动框选期间可见，
    /// 且鼠标命中完全穿透，不抢发起控件的捕获和事件。
    /// </summary>
    internal sealed class BoxSelectionOverlay : Control
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;
        private const int WS_EX_TRANSPARENT = 0x00000020;

        private Rectangle selectionRectangle;

        public Rectangle SelectionRectangle
        {
            get { return selectionRectangle; }
            set
            {
                if (selectionRectangle == value) return;
                selectionRectangle = value;
                Invalidate();
            }
        }

        public BoxSelectionOverlay()
        {
            SetStyle(
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint,
                true);
            BackColor = Color.Transparent;
            Enabled = false;
            TabStop = false;
            Visible = false;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = (System.IntPtr)HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle rect = selectionRectangle;
            rect.Intersect(ClientRectangle);
            if (rect.Width <= 0 || rect.Height <= 0) return;

            using (var fill = new SolidBrush(Color.FromArgb(48, Theme.Accent)))
                e.Graphics.FillRectangle(fill, rect);
            using (var pen = new Pen(Theme.Accent, 1.5f))
                e.Graphics.DrawRectangle(pen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        }
    }
}
