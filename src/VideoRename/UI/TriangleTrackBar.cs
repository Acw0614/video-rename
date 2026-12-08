using System;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
    /// <summary>
    /// 单游标滑尺（FramePickForm 选帧用）：标准 TrackBar 的游标换成三角形。
    /// 标准 TrackBar 不支持换游标形状，这里子类化后自绘整个控件（UserPaint），
    /// 拖动/键盘/Scroll/ValueChanged 逻辑仍走原生 TrackBar，一点没动。
    /// 单游标没有区间，尖角朝下（播放头标记，指向轨道与下方预览）。
    /// 位置换算与 FramePickForm.HandleTrackDragMove 同口径（左右留白 12px），
    /// 游标画在哪、鼠标点到哪就是哪，不会错位。
    /// </summary>
    public sealed class TriangleTrackBar : TrackBar
    {
        private const int PadX = 12;          // 轨道左右留白（和 HandleTrackDragMove 一致）
        private const int ThumbHalf = 7;      // 游标半宽
        private const int ThumbHeight = 20;   // 游标高度
        private const int TrackHeight = 4;    // 轨道粗细

        public TriangleTrackBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        private int ValueToX(int value)
        {
            int w = Math.Max(1, Width - PadX * 2);
            double ratio = Maximum <= Minimum ? 0 : (double)(value - Minimum) / (Maximum - Minimum);
            return PadX + (int)Math.Round(ratio * w);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int cy = Height / 2;
            int left = PadX;
            int right = Width - PadX;
            int x = ValueToX(Value);

            // 轨道
            using (var trackBrush = new SolidBrush(Theme.Border))
            {
                g.FillRectangle(trackBrush, left, cy - TrackHeight / 2, right - left, TrackHeight);
            }
            // 已走过的部分（起点→游标）高亮，像播放进度。
            using (var rangeBrush = new SolidBrush(Theme.Accent))
            {
                g.FillRectangle(rangeBrush, left, cy - TrackHeight / 2 - 1, Math.Max(0, x - left), TrackHeight + 2);
            }
            // 刻度：按 TickFrequency 间隔画在轨道下方（与原生 TickStyle.BottomRight 一致）。
            if (TickFrequency > 0)
            {
                using (var tickPen = new Pen(Theme.Border))
                {
                    for (int v = Minimum; v <= Maximum; v += TickFrequency)
                    {
                        int tx = ValueToX(v);
                        g.DrawLine(tickPen, tx, cy + TrackHeight / 2 + 3, tx, cy + TrackHeight / 2 + 8);
                    }
                    // 末尾一格（Maximum 不一定正好落在间隔上）。
                    int maxX = ValueToX(Maximum);
                    g.DrawLine(tickPen, maxX, cy + TrackHeight / 2 + 3, maxX, cy + TrackHeight / 2 + 8);
                }
            }

            // 三角游标：尖角朝下，指向轨道与下方预览；半宽 7、高 20，与 RangeTrackBar 同尺寸。
            Point[] pts = new[]
            {
                new Point(x - ThumbHalf, cy - ThumbHeight / 2),
                new Point(x + ThumbHalf, cy - ThumbHeight / 2),
                new Point(x, cy + ThumbHeight / 2)
            };
            using (var brush = new SolidBrush(Theme.Accent))
            {
                g.FillPolygon(brush, pts);
            }
            using (var pen = new Pen(Color.White, 1))
            {
                g.DrawPolygon(pen, pts);
            }

            // 键盘焦点时画虚线框（原生控件本来就有焦点框，自绘不能丢）。
            if (Focused)
            {
                ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 0, Width - 1, Height - 1));
            }
        }
    }
}
