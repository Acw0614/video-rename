using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VideoRename
{
    /// <summary>滚动偏移换算（纯逻辑，可测）：滚轮格数→像素、偏移钳制。</summary>
    public static class ScrollMath
    {
        /// <summary>把滚动偏移钳到 [0, 内容高-视口高]，内容不足一屏恒 0。</summary>
        public static int ClampOffset(int offset, int contentHeight, int viewportHeight)
        {
            int max = Math.Max(0, contentHeight - viewportHeight);
            if (offset < 0) return 0;
            if (offset > max) return max;
            return offset;
        }

        /// <summary>
        /// 滚轮 delta（每格 120，正=向上滚）换算成偏移增量像素（正=向下滚）。
        /// 触控板会发小于 120 的碎 delta，余数靠 remainder 累积，
        /// 不然小 delta 全被整数除法吃掉、滚不动。
        /// </summary>
        public static int WheelOffsetDelta(int wheelDelta, int stepPixels, ref int remainder)
        {
            long total = (long)remainder + (long)wheelDelta * stepPixels;
            long pixels = total / 120;
            remainder = (int)(total - pixels * 120);
            return -(int)pixels;
        }
    }

    /// <summary>
    /// 隐藏原生滚动条的滚动面板：轨道和滑块都不显示（用户要求整体不可视），
    /// 滚动靠滚轮（本类处理）与程序设置 AutoScrollPosition（框选自动滚动等）。
    /// </summary>
    public class SmoothScrollPanel : Panel
    {
        [DllImport("user32.dll")]
        private static extern int ShowScrollBar(IntPtr hWnd, int bar, int show);

        /// <summary>滚轮每格滚动像素。</summary>
        public int WheelStepPixels = 84;

        private int _wheelRemainder;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
                return cp;
            }
        }

        public SmoothScrollPanel()
        {
            DoubleBuffered = true;
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            ShowScrollBar(Handle, 3, 0); // SB_BOTH=3, hide both scrollbars
        }

        /// <summary>按像素滚动（正=向下），自动钳制到内容范围。</summary>
        public void ScrollByPixels(int pixels)
        {
            int content = DisplayRectangle.Height;
            int offset = ScrollMath.ClampOffset(-AutoScrollPosition.Y + pixels, content, ClientSize.Height);
            AutoScrollPosition = new Point(0, offset);
        }

        /// <summary>处理滚轮 delta（窗体层转发悬停滚轮时也走这里）。</summary>
        public void ScrollByWheelDelta(int wheelDelta)
        {
            ScrollByPixels(ScrollMath.WheelOffsetDelta(wheelDelta, WheelStepPixels, ref _wheelRemainder));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollByWheelDelta(e.Delta);
            if (e is HandledMouseEventArgs h) h.Handled = true;
        }
    }

    /// <summary>
    /// 给原生列表控件（ListBox/ListView）隐藏滚动条：控件每次处理消息后
    /// 把滚动条藏回去。滚轮/键盘/选中项滚动可见都是控件原生行为，不受影响。
    /// </summary>
    public static class ScrollBarHider
    {
        [DllImport("user32.dll")]
        private static extern int ShowScrollBar(IntPtr hWnd, int bar, int show);

        private sealed class Hider : NativeWindow
        {
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (Handle != IntPtr.Zero)
                    ShowScrollBar(Handle, 3, 0); // SB_BOTH=3
            }
        }

        public static void Attach(Control control)
        {
            if (control == null) return;
            var hider = new Hider();
            void Hook()
            {
                if (control.IsHandleCreated && hider.Handle == IntPtr.Zero)
                {
                    hider.AssignHandle(control.Handle);
                    ShowScrollBar(control.Handle, 3, 0);
                }
            }
            control.HandleCreated += delegate { Hook(); };
            control.HandleDestroyed += delegate
            {
                if (hider.Handle != IntPtr.Zero) hider.ReleaseHandle();
            };
            Hook();
        }
    }
}
