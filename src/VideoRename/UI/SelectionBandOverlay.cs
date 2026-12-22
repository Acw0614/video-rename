using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VideoRename
{
    // 框选/减选的半透明填充层：一个独立的顶层分层窗口（WS_EX_LAYERED），
    // 用 UpdateLayeredWindow 把带 alpha 的位图（填充 + 边框）贴到屏幕上，
    // 盖在主窗体所有控件之上；WS_EX_TRANSPARENT 让鼠标穿透、
    // WS_EX_NOACTIVATE 保证它不抢焦点、不打断正在进行的拖动。
    //
    // 为什么不用子控件透明覆盖层：实机已证明卡片切换选中整卡重画会擦掉
    // 覆盖层像素，重画顺序无法保证覆盖层最后画，拖动中选框消失。
    // 为什么不用 XOR 可逆填充（FillReversibleRectangle）：XOR 填充颜色
    // 随底色翻转，深色缩略图上色相不可控，做不出稳定的蓝/红区分；
    // 分层窗口是真 alpha 混合，两种颜色在任何底色上都稳定可辨。
    internal class SelectionBandOverlay : Form
    {
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int Cx;
            public int Cy;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey,
            ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        // 复用的贴图缓冲：拖动中 MouseMove 高频调用，尺寸不变时不重新分配
        // 整幅位图（900x600 约 2MB/次），只重画内容。
        private Bitmap bandBitmap;

        public SelectionBandOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            // 初始尺寸任意，第一次 ShowBand 会按选区矩形贴图定尺寸。
            Size = new Size(1, 1);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT |
                    WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        // 把填充带贴到屏幕矩形处；重复调用即原地更新位置/尺寸/颜色，
        // 不隐藏再显示，拖动中不闪烁。owner 保证它始终压在主窗体之上。
        public void ShowBand(Form owner, Rectangle screenRect, Color fill, Color border)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0)
            {
                HideBand();
                return;
            }
            if (!Visible)
                Show(owner);

            // Format32bppPArgb：UpdateLayeredWindow 要求预乘 alpha。
            if (bandBitmap == null ||
                bandBitmap.Width != screenRect.Width ||
                bandBitmap.Height != screenRect.Height)
            {
                bandBitmap?.Dispose();
                bandBitmap = new Bitmap(
                    screenRect.Width, screenRect.Height, PixelFormat.Format32bppPArgb);
            }
            Bitmap bitmap = bandBitmap;
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    using (var brush = new SolidBrush(fill))
                        g.FillRectangle(brush, 0, 0, bitmap.Width, bitmap.Height);
                    // 选区太薄时只画填充，负宽高画边框会抛异常。
                    if (bitmap.Width >= 4 && bitmap.Height >= 4)
                    {
                        using (var pen = new Pen(border, 2f))
                            g.DrawRectangle(pen, 1, 1, bitmap.Width - 3, bitmap.Height - 3);
                    }
                }

                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                IntPtr hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                IntPtr oldBitmap = SelectObject(memDc, hBitmap);
                try
                {
                    var dst = new POINT { X = screenRect.X, Y = screenRect.Y };
                    var size = new SIZE { Cx = screenRect.Width, Cy = screenRect.Height };
                    var src = new POINT { X = 0, Y = 0 };
                    var blend = new BLENDFUNCTION
                    {
                        BlendOp = AC_SRC_OVER,
                        BlendFlags = 0,
                        SourceConstantAlpha = 255,
                        AlphaFormat = AC_SRC_ALPHA
                    };
                    UpdateLayeredWindow(Handle, screenDc, ref dst, ref size,
                        memDc, ref src, 0, ref blend, ULW_ALPHA);
                }
                finally
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                    DeleteDC(memDc);
                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        public void HideBand()
        {
            if (Visible) Hide();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                bandBitmap?.Dispose();
                bandBitmap = null;
            }
            base.Dispose(disposing);
        }
    }
}
