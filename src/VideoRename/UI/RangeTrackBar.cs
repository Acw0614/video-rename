using System;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{
    /// <summary>
    /// 双游标滑尺：两个滑块分别控制起点和终点（无损剪辑 CutForm 用）。
    /// 标准 TrackBar 只有一个滑块，满足不了"滑尺上两个游标，一个管起点一个管终点"，
    /// 所以这里自己画：轨道 + 高亮区间 + 起点滑块（蓝）+ 终点滑块（金）。
    /// 游标是三角形，锐角指向被选中区间：正常起点朝右、终点朝左；反选时镜像。
    /// 约束：起点 ≤ 终点；拖动哪个滑块，预览就跟哪个滑块走。
    /// </summary>
    public class RangeTrackBar : Control
    {
        public enum Thumb
        {
            None,
            Start,
            End
        }

        private const int PadX = 12;          // 轨道左右留白（和 TrackBar 的点击换算保持一致）
        private const int ThumbHalf = 7;      // 滑块半宽（命中半径）
        private const int ThumbHeight = 20;   // 滑块高度
        private const int TrackHeight = 4;    // 轨道粗细

        private int maximum = 1;
        private int startValue;
        private int endValue;
        private Thumb dragHandle = Thumb.None;
        private Thumb activeHandle = Thumb.Start;
        // 反选状态：游标方向镜像。正常起点尖角朝右、终点尖角朝左（都指向被选区间）；
        // 反选时起点朝左、终点朝右（被选区间在两侧，尖角指向保留部分）。
        private bool inverted;

        /// <summary>反选状态（CutForm 的“反选”按钮切换）：游标方向镜像，并重绘。</summary>
        public bool Inverted
        {
            get => inverted;
            set
            {
                if (inverted == value) return;
                inverted = value;
                Invalidate();
            }
        }
        // 两个滑块命中区重叠时（刚打开都在 0 点、或段很短），先不定抓哪个，
        // 等拖动方向出来再定：往右拖抓终点、往左拖抓起点。downX 是按下时的 X。
        private bool overlapPending;
        private int downX;

        /// <summary>最后动过的滑块：预览跟它走（拖起点看起点那帧，拖终点看终点那帧）。</summary>
        public Thumb ActiveHandle => activeHandle;

        /// <summary>供 CutForm 在“添加”后把活动滑块指回起点：下一次键盘微调/预览跟起点走。</summary>
        public void SetActiveHandle(Thumb thumb)
        {
            if (thumb == Thumb.None) return;
            activeHandle = thumb;
            Invalidate();
        }

        public bool IsDragging => dragHandle != Thumb.None;

        public int Maximum
        {
            get => maximum;
            set
            {
                maximum = Math.Max(1, value);
                if (startValue > maximum) StartValue = maximum;
                if (endValue > maximum) EndValue = maximum;
                Invalidate();
            }
        }

        public int StartValue
        {
            get => startValue;
            set => SetStart(value);
        }

        public int EndValue
        {
            get => endValue;
            set => SetEnd(value);
        }

        /// <summary>起点（秒），供 CutForm 读数。</summary>
        public double StartSeconds => startValue / 1000.0;

        /// <summary>终点（秒），供 CutForm 读数。</summary>
        public double EndSeconds => endValue / 1000.0;

        public event EventHandler StartValueChanged;
        public event EventHandler EndValueChanged;
        /// <summary>拖动结束（松开鼠标）：游标已定住，可以生成精确帧。</summary>
        public event EventHandler DragEnded;

        public RangeTrackBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Theme.BG; // 只用在剪辑窗（底色 BG），别用 Panel 拉出一条异色带
            Height = 44;
        }

        private void SetStart(int value)
        {
            int v = Math.Max(0, Math.Min(value, endValue));
            if (v == startValue) return;
            startValue = v;
            activeHandle = Thumb.Start;
            StartValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        private void SetEnd(int value)
        {
            int v = Math.Max(startValue, Math.Min(value, maximum));
            if (v == endValue) return;
            endValue = v;
            activeHandle = Thumb.End;
            EndValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        // ---------------- 位置换算 ----------------

        private int ValueToX(int value)
        {
            int w = Math.Max(1, Width - PadX * 2);
            double ratio = maximum <= 0 ? 0 : (double)value / maximum;
            return PadX + (int)Math.Round(ratio * w);
        }

        private int XToValue(int x)
        {
            int w = Math.Max(1, Width - PadX * 2);
            double ratio = Math.Max(0.0, Math.Min(1.0, (double)(x - PadX) / w));
            return (int)Math.Round(ratio * maximum);
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int cy = Height / 2;
            int left = PadX;
            int right = Width - PadX;
            int startX = ValueToX(startValue);
            int endX = ValueToX(endValue);

            // 轨道
            using (var trackBrush = new SolidBrush(Theme.Border))
            {
                g.FillRectangle(trackBrush, left, cy - TrackHeight / 2, right - left, TrackHeight);
            }
            // 高亮的是“保留”的部分：正常是滑尺区间 [起点, 终点]；
            // 反选时该区间是要排除的，保留的是它外面的两段，颜色就画在外面两段上。
            using (var rangeBrush = new SolidBrush(Theme.Accent))
            {
                if (inverted)
                {
                    g.FillRectangle(rangeBrush, left, cy - TrackHeight / 2 - 1, Math.Max(0, startX - left), TrackHeight + 2);
                    g.FillRectangle(rangeBrush, endX, cy - TrackHeight / 2 - 1, Math.Max(0, right - endX), TrackHeight + 2);
                }
                else
                {
                    g.FillRectangle(rangeBrush, startX, cy - TrackHeight / 2 - 1, Math.Max(0, endX - startX), TrackHeight + 2);
                }
            }
            // 刻度（每 10% 一小格）
            using (var tickPen = new Pen(Theme.Border))
            {
                for (int i = 0; i <= 10; i++)
                {
                    int x = left + (right - left) * i / 10;
                    g.DrawLine(tickPen, x, cy + TrackHeight / 2 + 3, x, cy + TrackHeight / 2 + 8);
                }
            }

            // 滑块：三角形，锐角指向被选中区间。正常：起点（蓝）朝右、终点（金）朝左；
            // 反选时镜像：起点朝左、终点朝右。重叠时先画起点、后画终点（终点在上层）。
            DrawThumb(g, startX, cy, Theme.Accent, pointRight: !inverted);
            DrawThumb(g, endX, cy, Theme.Gold, pointRight: inverted);
        }

        private void DrawThumb(Graphics g, int x, int cy, Color color, bool pointRight)
        {
            // 三角形游标：半宽 7、高 20，与原来矩形游标同尺寸；锐角指向被选中区间。
            Point[] pts;
            if (pointRight)
            {
                pts = new[]
                {
                    new Point(x + ThumbHalf, cy),
                    new Point(x - ThumbHalf, cy - ThumbHeight / 2),
                    new Point(x - ThumbHalf, cy + ThumbHeight / 2)
                };
            }
            else
            {
                pts = new[]
                {
                    new Point(x - ThumbHalf, cy),
                    new Point(x + ThumbHalf, cy - ThumbHeight / 2),
                    new Point(x + ThumbHalf, cy + ThumbHeight / 2)
                };
            }
            using (var brush = new SolidBrush(color))
            {
                g.FillPolygon(brush, pts);
            }
            using (var pen = new Pen(Color.White, 1))
            {
                g.DrawPolygon(pen, pts);
            }
        }

        // ---------------- 鼠标 ----------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();

            int startX = ValueToX(startValue);
            int endX = ValueToX(endValue);
            bool nearStart = Math.Abs(e.X - startX) <= ThumbHalf + 3;
            bool nearEnd = Math.Abs(e.X - endX) <= ThumbHalf + 3;

            if (nearStart && nearEnd)
            {
                // 两个滑块的命中区重叠：别按左右半边硬分——点在中心抓到的起点会被
                // 终点卡住（起点≤终点），往右拖一点都不动，看着像滑块坏了。
                // 先记下按下位置，等拖动方向出来再定：往右拖抓终点、往左拖抓起点，
                // 重叠时拖动方向就是唯一能动的那个滑块。
                overlapPending = true;
                downX = e.X;
                dragHandle = Thumb.None;
                Capture = true;
                return;
            }

            if (nearStart)
            {
                dragHandle = Thumb.Start;
            }
            else if (nearEnd)
            {
                dragHandle = Thumb.End;
            }
            else if (e.X < startX)
            {
                // 点在区间左侧：抓起点过来。
                dragHandle = Thumb.Start;
            }
            else if (e.X > endX)
            {
                // 点在区间右侧：抓终点过来。
                dragHandle = Thumb.End;
            }
            else
            {
                // 点在区间内：抓最近的那个。
                dragHandle = (e.X - startX <= endX - e.X) ? Thumb.Start : Thumb.End;
            }

            activeHandle = dragHandle;
            Capture = true;
            // 点轨道直接把滑块挪到点击处（不用先拖一下）。
            MoveDraggedHandle(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (overlapPending)
            {
                // 重叠时按第一次拖动方向定抓哪个滑块。3px 死区防手抖：
                // 刚按下时鼠标 1px 的抖动不算方向。
                if (e.X - downX >= 3) dragHandle = Thumb.End;
                else if (downX - e.X >= 3) dragHandle = Thumb.Start;
                else return;
                overlapPending = false;
                activeHandle = dragHandle;
            }
            if (dragHandle == Thumb.None) return;
            MoveDraggedHandle(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (overlapPending)
            {
                // 只点了重叠的滑块、没拖：什么都不改。
                overlapPending = false;
                Capture = false;
                return;
            }
            if (dragHandle == Thumb.None) return;
            dragHandle = Thumb.None;
            Capture = false;
            DragEnded?.Invoke(this, EventArgs.Empty);
        }

        private void MoveDraggedHandle(int x)
        {
            int value = XToValue(x);
            if (dragHandle == Thumb.Start) SetStart(value);
            else if (dragHandle == Thumb.End) SetEnd(value);
        }

        // ---------------- 键盘 ----------------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // ←/→ 按 1 秒步进，↑/↓ 按 100 毫秒微调（和原来 TrackBar 的手感一致）。
            int step = 0;
            if (e.KeyCode == Keys.Left) step = -1000;
            else if (e.KeyCode == Keys.Right) step = 1000;
            else if (e.KeyCode == Keys.Up) step = 100;
            else if (e.KeyCode == Keys.Down) step = -100;
            if (step == 0) return;
            if (activeHandle == Thumb.End) SetEnd(endValue + step);
            else SetStart(startValue + step);
            e.Handled = true;
        }
    }
}
