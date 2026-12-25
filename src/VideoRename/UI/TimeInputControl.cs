using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace VideoRename
{
    public sealed class TimeInputControl : Control
    {
        private static readonly int[] SegmentStarts = { 0, 3, 6, 9 };
        private static readonly int[] SegmentLengths = { 2, 2, 2, 3 };
        private static readonly int[] SegmentMaxValues = { 99, 59, 59, 999 };

        private readonly string[] typedDigits = { string.Empty, string.Empty, string.Empty, string.Empty };
        private int currentSegment;

        internal int CurrentSegment
        {
            get => currentSegment;
            set => currentSegment = value;
        }
        private int typedCount;
        private Timer repeatTimer;

        public event Action<double> ValueChanged;
        public event Action ValueConfirmed;
        /// <summary>在最左段按 ← / 最右段按 → 时触发（参数 -1/+1）：
        /// 宿主用它把焦点切到相邻的时间框，起点↔终点靠方向键连通。</summary>
        public event Action<int> BoundaryNavigation;

        public TimeInputControl()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable |
                ControlStyles.StandardClick,
                true);

            TabStop = true;
            Font = new Font("Consolas", 12f);
            BackColor = Theme.Input;
            ForeColor = Theme.Dim;
            Size = new Size(180, 40);
            Text = "00:00:00.000";
        }

        public override string Text
        {
            get => base.Text;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(base.Text, next, StringComparison.Ordinal)) return;
                base.Text = next;
                Invalidate();
            }
        }

        public double GetValue()
        {
            string text = Text;
            if (text.Length < 12) return 0;

            if (int.TryParse(text.Substring(0, 2), out int hours) &&
                int.TryParse(text.Substring(3, 2), out int minutes) &&
                int.TryParse(text.Substring(6, 2), out int seconds) &&
                int.TryParse(text.Substring(9, 3), out int milliseconds))
            {
                return hours * 3600 + minutes * 60 + seconds + milliseconds / 1000.0;
            }

            return 0;
        }

        public void SetValue(double totalSeconds)
        {
            if (totalSeconds < 0) totalSeconds = 0;

            int hours = Math.Min((int)(totalSeconds / 3600), SegmentMaxValues[0]);
            int minutes = (int)((totalSeconds % 3600) / 60);
            int seconds = (int)(totalSeconds % 60);
            int milliseconds = MillisecondsFromSeconds(totalSeconds);

            Text = $"{hours:D2}:{minutes:D2}:{seconds:D2}.{milliseconds:D3}";
        }

        internal static int MillisecondsFromSeconds(double sec)
        {
            if (sec < 0) sec = 0;
            double frac = sec - Math.Floor(sec);
            int ms = (int)Math.Round(frac * 1000.0, MidpointRounding.AwayFromZero);
            return Math.Max(0, Math.Min(999, ms));
        }

        /// <summary>
        /// 秒 → "HH:MM:SS.mmm"（与时间输入框同一口径；负数钳到 0）。
        /// CutForm（段列表/合计）与 FramePickForm（总时长）原来各有一份实现，
        /// 这里是唯一一份。withMilliseconds=false 时只要 "HH:MM:SS"（总时长标签用）。
        /// 注意：SetValue 不走这里——输入框小时段位只有 2 位，要单独把小时钳到 99。
        /// </summary>
        internal static string FormatTime(double sec, bool withMilliseconds = true)
        {
            if (sec < 0) sec = 0;
            int hours = (int)(sec / 3600);
            int minutes = (int)((sec % 3600) / 60);
            int seconds = (int)(sec % 60);
            if (!withMilliseconds)
                return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}", hours, minutes, seconds);
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}.{3:D3}",
                hours, minutes, seconds, MillisecondsFromSeconds(sec));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                    return true;
                default:
                    return base.IsInputKey(keyData);
            }
        }

        private int? pendingSegment;

        /// <summary>把焦点切到本框并落在指定段（方向键跨框切换时用）。</summary>
        public void FocusAtSegment(int segment)
        {
            pendingSegment = Math.Max(0, Math.Min(segment, SegmentStarts.Length - 1));
            if (Focused)
            {
                currentSegment = pendingSegment.Value;
                pendingSegment = null;
                ResetTypedState(currentSegment);
                Invalidate();
            }
            else
            {
                Focus();
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            currentSegment = pendingSegment ?? 0;
            pendingSegment = null;
            ResetTypedState(currentSegment);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            StopRepeat();
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;

            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ValueConfirmed?.Invoke();
                return;
            }

            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int next = e.KeyCode == Keys.Left
                    ? Math.Max(currentSegment - 1, 0)
                    : Math.Min(currentSegment + 1, SegmentStarts.Length - 1);

                if (next != currentSegment)
                {
                    currentSegment = next;
                    ResetTypedState(currentSegment);
                }
                else
                {
                    // 已在最左/最右段：把方向键交给宿主切相邻时间框。
                    BoundaryNavigation?.Invoke(e.KeyCode == Keys.Left ? -1 : 1);
                }

                e.Handled = true;
                e.SuppressKeyPress = true;
                Invalidate();
                return;
            }

            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                int step = StepForKey((e.Modifiers & Keys.Control) == Keys.Control);
                StartRepeat(e.KeyCode == Keys.Up ? 1 : -1, step);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                StopRepeat();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }

            base.OnKeyUp(e);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.Handled) return;

            if (e.KeyChar < '0' || e.KeyChar > '9')
            {
                e.Handled = true;
                return;
            }

            if (typedCount >= SegmentLengths[currentSegment])
            {
                typedCount = 0;
                typedDigits[currentSegment] = string.Empty;
            }

            typedDigits[currentSegment] += e.KeyChar;
            typedCount++;

            string value = typedDigits[currentSegment]
                .PadRight(SegmentLengths[currentSegment], '0');
            ReplaceSegment(currentSegment, value);
            RaiseValueChanged();

            if (typedCount >= SegmentLengths[currentSegment] && currentSegment < SegmentStarts.Length - 1)
            {
                currentSegment++;
                ResetTypedState(currentSegment);
            }

            e.Handled = true;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Focused) Focus();

            currentSegment = SegmentFromPoint(e.Location);
            ResetTypedState(currentSegment);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            string text = Text;
            if (text.Length != 12)
            {
                text = "00:00:00.000";
            }

            float charWidth = CharacterWidth(e.Graphics);
            float textLeft = TextLeft(e.Graphics, charWidth);
            int segmentStart = SegmentStarts[currentSegment];
            int segmentEnd = segmentStart + SegmentLengths[currentSegment];

            if (Focused)
            {
                using var selectionBrush = new SolidBrush(Theme.Accent);
                e.Graphics.FillRectangle(
                    selectionBrush,
                    textLeft + segmentStart * charWidth,
                    0,
                    SegmentLengths[currentSegment] * charWidth,
                    ClientSize.Height);
            }

            for (int index = 0; index < text.Length; index++)
            {
                bool activeDigit = Focused && index >= segmentStart && index < segmentEnd;
                RectangleF bounds = new RectangleF(textLeft + index * charWidth, 0, charWidth, ClientSize.Height);

                Color color = activeDigit ? Theme.Text : ForeColor;
                TextRenderer.DrawText(
                    e.Graphics,
                    text[index].ToString(),
                    Font,
                    Rectangle.Round(bounds),
                    color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }

            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Theme.Border, ButtonBorderStyle.Solid);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopRepeat();
            }

            base.Dispose(disposing);
        }

        private static int SegmentFromCharacter(int characterIndex)
        {
            return characterIndex < SegmentStarts[1] ? 0 :
                characterIndex < SegmentStarts[2] ? 1 :
                characterIndex < SegmentStarts[3] ? 2 : 3;
        }

        private int SegmentFromPoint(Point point)
        {
            using Graphics graphics = CreateGraphics();
            float charWidth = CharacterWidth(graphics);
            float textLeft = TextLeft(graphics, charWidth);
            int characterIndex = (int)Math.Floor((point.X - textLeft) / charWidth);
            characterIndex = Math.Max(0, Math.Min(characterIndex, 11));
            return SegmentFromCharacter(characterIndex);
        }

        private float CharacterWidth(Graphics graphics)
        {
            return graphics.MeasureString("0", Font, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        private float TextLeft(Graphics graphics, float charWidth)
        {
            return (ClientSize.Width - charWidth * 12f) / 2f;
        }

        private void StartRepeat(int direction, int step)
        {
            if (repeatTimer != null) return;

            AdjustCurrentSegment(direction, step);
            repeatTimer = new Timer { Interval = 100 };
            repeatTimer.Tick += (_, __) => AdjustCurrentSegment(direction, step);
            repeatTimer.Start();
        }

        private void StopRepeat()
        {
            if (repeatTimer == null) return;
            repeatTimer.Stop();
            repeatTimer.Dispose();
            repeatTimer = null;
        }

        private static readonly int[] LargeSteps = { 10, 10, 10, 100 };

        internal void AdjustCurrentSegment(int direction, int step)
        {
            if (!TryReadSegment(currentSegment, out int value)) return;

            SplitCarry(value, value + direction * step, currentSegment, out int kept, out int carry);
            ReplaceSegment(currentSegment, kept.ToString($"D{SegmentLengths[currentSegment]}"));
            if (carry != 0) ApplyCarry(currentSegment, carry);

            RaiseValueChanged();
            Invalidate();
        }

        // 进位/借位逐级向上传播，保证结果永远是合法时间：
        // 秒 59 进位会让分 +1，分 59 再让时 +1；时段的进位溢出直接丢弃（99 +1 → 00）。
        private void ApplyCarry(int segment, int carry)
        {
            for (int index = segment - 1; index >= 0 && carry != 0; index--)
            {
                if (!TryReadSegment(index, out int value)) return;

                SplitCarry(value, value + carry, index, out int kept, out carry);
                ReplaceSegment(index, kept.ToString($"D{SegmentLengths[index]}"));
            }
        }

        // 把 total 拆成"留在本段的值"和"进给上一段的量"。
        // 关键：本段**已经顶到上限**时，再加就整格归零并向上进 1 —— 步长多大都一样。
        // （毫秒 999 按 ↑ 或 Ctrl+↑(+100) 都是 000 且 秒 +1，而不是留下 99。）
        // 其余情况按数值加减，越界部分用取模/借位消化，例如 950+100 → 050 且 秒 +1。
        private static void SplitCarry(int value, int total, int segment, out int kept, out int carry)
        {
            int max = SegmentMaxValues[segment];

            if (value == max && total > max)
            {
                kept = 0;
                carry = 1;
                return;
            }

            int span = max + 1;
            carry = total / span;
            kept = total % span;
            if (kept < 0)
            {
                kept += span;
                carry--;
            }
        }

        private bool TryReadSegment(int segment, out int value)
        {
            string text = Text;
            if (text.Length != 12) text = "00:00:00.000";
            return int.TryParse(
                text.Substring(SegmentStarts[segment], SegmentLengths[segment]),
                out value);
        }

        private int StepForKey(bool shift)
        {
            return shift ? LargeSteps[currentSegment] : 1;
        }

        private void ReplaceSegment(int segment, string value)
        {
            int start = SegmentStarts[segment];
            int length = SegmentLengths[segment];
            string text = Text;
            if (text.Length != 12) text = "00:00:00.000";
            Text = text.Substring(0, start) + value + text.Substring(start + length);
        }

        private void RaiseValueChanged()
        {
            ValueChanged?.Invoke(GetValue());
        }

        private void ResetTypedState(int segment)
        {
            typedCount = 0;
            typedDigits[segment] = string.Empty;
        }
    }
}
