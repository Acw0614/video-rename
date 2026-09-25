using System;
using System.Drawing;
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
            BackColor = Theme.Panel;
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

        public void Reset()
        {
            SetValue(0);
        }

        internal static int MillisecondsFromSeconds(double sec)
        {
            if (sec < 0) sec = 0;
            double frac = sec - Math.Floor(sec);
            int ms = (int)Math.Round(frac * 1000.0, MidpointRounding.AwayFromZero);
            return Math.Max(0, Math.Min(999, ms));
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

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            currentSegment = 0;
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
            int start = SegmentStarts[currentSegment];
            int length = SegmentLengths[currentSegment];
            if (!int.TryParse(Text.Substring(start, length), out int value)) return;

            value = Math.Max(0, Math.Min(value + direction * step, SegmentMaxValues[currentSegment]));
            ReplaceSegment(currentSegment, value.ToString($"D{length}"));
            RaiseValueChanged();
            Invalidate();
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
