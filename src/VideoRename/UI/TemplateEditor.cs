using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoRename
{
    internal class TemplateEditor : Panel
    {
        public event EventHandler Changed;

        private readonly List<GroupToken> tokens = new List<GroupToken>();
        private int selectedIndex;
        private float selectedCaretOffset;
        private System.Windows.Forms.Timer caretTimer;
        private bool caretVisible = true;

        // 字段清单唯一真相源是 TemplateTokens.Fields（经 GetFieldLabels）。
        // 这里曾经硬编码一份，与 Fields 各说各话——新增字段（如帧数）会在菜单出现却进不了编辑器
        private static readonly string[] FieldLabels = TemplateTokens.GetFieldLabels();

        public TemplateEditor()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            AllowDrop = true;

            caretTimer = new System.Windows.Forms.Timer { Interval = 530 };
            caretTimer.Tick += (s, e) => { caretVisible = !caretVisible; Invalidate(); };

            DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent("FieldLabel"))
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };

            DragDrop += (s, e) =>
            {
                if (e.Data.GetDataPresent("FieldLabel"))
                {
                    string label = e.Data.GetData("FieldLabel") as string;
                    int clientX = PointToClient(new Point(e.X, e.Y)).X;
                    InsertFieldAt(label, GetInsertPosition(clientX));
                }
            };
        }

        public string Display
        {
            get
            {
                string result = string.Empty;
                for (int i = 0; i < tokens.Count; i++)
                    result += tokens[i].Display;
                return result;
            }
            set { SetDisplay(value ?? string.Empty); }
        }

        public string Template
        {
            get { return TemplateTokens.ToTemplate(Display); }
        }

        public void AddField(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return;

            // Remove existing field with the same label before adding
            RemoveExisting(label);

            string display = TemplateTokens.InsertField(Display, label);
            SetDisplay(display);

            selectedIndex = tokens.Count > 0 ? tokens.Count - 1 : 0;
            selectedCaretOffset = float.NaN;
            Focus();
            RaiseChanged();
            Invalidate();
        }

        public void InsertFieldAt(string label, int position)
        {
            if (string.IsNullOrWhiteSpace(label))
                return;

            // Remove existing field with the same label before inserting
            int removedAt = RemoveExisting(label);
            if (removedAt >= 0 && removedAt < position)
                position--;

            position = Math.Max(0, Math.Min(position, tokens.Count));
            if (position > 0 && string.IsNullOrEmpty(tokens[position - 1].Separator))
            {
                tokens[position - 1] = new GroupToken(tokens[position - 1].Label, "-");
            }

            tokens.Insert(position, new GroupToken(label, string.Empty));
            if (position < tokens.Count - 1 && string.IsNullOrEmpty(tokens[position].Separator))
            {
                tokens[position] = new GroupToken(label, "-");
            }
            selectedIndex = position;
            selectedCaretOffset = float.NaN;
            Focus();

            RaiseChanged();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            using StringFormat format = CreateStringFormat();
            using Font fieldFont = new Font("Microsoft YaHei UI", 7.5f);
            using Font normalFont = new Font("Microsoft YaHei UI", 8f);

            const float height = 24f;
            const float radius = 6f;
            const float fieldPadding = 6f;
            const float separatorPadding = 3f;
            float bgTop = (Height - height) / 2f;
            List<RectangleF> rects = MeasureFieldRects();

            if (rects.Count > 0)
            {
                RectangleF combined = new RectangleF(
                    rects[0].Left,
                    bgTop,
                    rects[rects.Count - 1].Right - rects[0].Left,
                    height);

                using GraphicsPath path = RoundedRect(combined, radius);
                using Brush background = new SolidBrush(Theme.Drop);
                using Pen border = new Pen(Theme.Border, 1f);

                g.FillPath(background, path);
                g.DrawPath(border, path);
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                GroupToken token = tokens[i];
                RectangleF rect = rects[i];

                using Brush labelBrush = new SolidBrush(Theme.Text);
                using Brush separatorBrush = new SolidBrush(Theme.Dim);

                RectangleF labelRect = new RectangleF(rect.Left + fieldPadding, bgTop, rect.Width - fieldPadding * 2, height);
                g.DrawString(token.Label, fieldFont, labelBrush, labelRect, format);

                if (!string.IsNullOrEmpty(token.Separator))
                {
                    SizeF labelSize = g.MeasureString(token.Label, fieldFont, 10000, format);
                    RectangleF sepRect = new RectangleF(rect.Left + fieldPadding + labelSize.Width + separatorPadding, bgTop, rect.Width, height);
                    g.DrawString(token.Separator, normalFont, separatorBrush, sepRect, format);
                }
            }

            if (tokens.Count == 0)
            {
                using Brush placeholderBrush = new SolidBrush(Theme.Dimmer);
                RectangleF phRect = new RectangleF(8f, bgTop, Width - 16f, height);
                g.DrawString("点右侧字段按钮添加命名内容", normalFont, placeholderBrush, phRect, format);
            }

            if (Focused && caretVisible)
            {
                using Pen caretPen = new Pen(Theme.Accent, 2f);
                float caretX;
                if (selectedIndex >= 0 && selectedIndex < rects.Count)
                {
                    caretX = rects[selectedIndex].Right + 1f;
                }
                else if (rects.Count > 0)
                {
                    caretX = rects[rects.Count - 1].Right + 1f;
                }
                else
                {
                    caretX = 12f;
                }
                g.DrawLine(caretPen, caretX, bgTop + 2f, caretX, bgTop + height - 2f);
            }
        }

        private List<RectangleF> MeasureFieldRects()
        {
            List<RectangleF> rects = new List<RectangleF>();
            if (tokens.Count == 0)
                return rects;

            using Graphics g = CreateGraphics();
            using StringFormat format = CreateStringFormat();
            using Font fieldFont = new Font("Microsoft YaHei UI", 7.5f);
            using Font normalFont = new Font("Microsoft YaHei UI", 8f);

            const float height = 24f;
            const float fieldPadding = 6f;
            const float separatorPadding = 3f;
            float x = 8f;
            float centerY = Height / 2f;

             foreach (GroupToken token in tokens)
             {
                SizeF labelSize = g.MeasureString(token.Label, fieldFont, 10000, format);
                float width = fieldPadding + labelSize.Width + fieldPadding;

                if (!string.IsNullOrEmpty(token.Separator))
                {
                    SizeF separatorSize = g.MeasureString(token.Separator, normalFont, 10000, format);
                    width += separatorPadding * 2 + separatorSize.Width;
                }

                rects.Add(new RectangleF(x, centerY - height / 2f, width, height));
                x += width;
            }

            return rects;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();

            int target = HitTest(e.X);
            if (target >= 0)
            {
                selectedIndex = target;
                selectedCaretOffset = e.X;
            }
            else
            {
                selectedIndex = tokens.Count > 0 ? tokens.Count - 1 : 0;
                selectedCaretOffset = e.X;
            }
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Back)
                return true;

            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (tokens.Count == 0)
                return;

            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int step = e.KeyCode == Keys.Left ? -1 : 1;
                int next = Math.Max(0, Math.Min(tokens.Count - 1, selectedIndex + step));
                selectedIndex = next;
                selectedCaretOffset = float.NaN;
                e.Handled = true;
                Invalidate();
            }
            else if (e.KeyCode == Keys.Back)
            {
                DeleteSelected();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            caretTimer?.Start();
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            caretTimer?.Stop();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                caretTimer?.Dispose();

            base.Dispose(disposing);
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        private void SetDisplay(string display)
        {
            tokens.Clear();
            int cursor = 0;

            while (cursor < display.Length)
            {
                bool matched = false;

                foreach (string field in FieldLabels.OrderByDescending(f => f.Length))
                {
                    if (display.AsSpan(cursor).StartsWith(field))
                    {
                        cursor += field.Length;
                        string separator = string.Empty;

                        if (cursor < display.Length && (display[cursor] == '-' || display[cursor] == '_' || display[cursor] == ' '))
                        {
                            separator = display[cursor].ToString();
                            cursor++;
                        }

                        tokens.Add(new GroupToken(field, separator));
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                    cursor++;
            }

            selectedIndex = tokens.Count > 0 ? tokens.Count - 1 : 0;
            selectedCaretOffset = float.NaN;
        }

        private int GetInsertPosition(float x)
        {
            if (tokens.Count == 0)
                return 0;

            List<RectangleF> rects = MeasureFieldRects();
            if (x < rects[0].Left)
                return 0;

            for (int i = 0; i < rects.Count; i++)
            {
                if (x >= rects[i].Left && x <= rects[i].Right)
                {
                    float mid = (rects[i].Left + rects[i].Right) / 2f;
                    return x < mid ? i : i + 1;
                }
            }

            return tokens.Count;
        }

        private int HitTest(float x)
        {
            if (base.Width <= 0 || tokens.Count == 0)
                return -1;

            List<RectangleF> rects = MeasureFieldRects();
            for (int i = 0; i < rects.Count; i++)
            {
                if (x >= rects[i].Left && x <= rects[i].Right)
                    return i;
            }

            return -1;
        }

        private void DeleteSelected()
        {
            if (selectedIndex < 0 || selectedIndex >= tokens.Count)
                return;

            tokens.RemoveAt(selectedIndex);

            if (tokens.Count > 0)
            {
                selectedIndex = Math.Max(0, Math.Min(selectedIndex, tokens.Count - 1));

                // 删除的是最后一个时，清理前一个 token 的 Separator
                if (selectedIndex == tokens.Count - 1)
                {
                    var last = tokens[selectedIndex];
                    if (!string.IsNullOrEmpty(last.Separator))
                        tokens[selectedIndex] = new GroupToken(last.Label, string.Empty);
                }
                // 删除的是中间字段时，确保当前 token 有分隔符连接下一个
                else if (selectedIndex < tokens.Count)
                {
                    var cur = tokens[selectedIndex];
                    if (string.IsNullOrEmpty(cur.Separator))
                        tokens[selectedIndex] = new GroupToken(cur.Label, "-");
                }
            }
            else
            {
                selectedIndex = 0;
            }

            selectedCaretOffset = float.NaN;
            RaiseChanged();
            Invalidate();
        }

        private static StringFormat CreateStringFormat()
        {
            return new StringFormat
            {
                Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.None
            };
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;

            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();

            return path;
        }

        private void RaiseChanged()
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        // Remove the first existing token with the same label; returns its index or -1
        private int RemoveExisting(string label)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Label == label)
                {
                    tokens.RemoveAt(i);
                    // If we removed the last token, clear the new last token's separator
                    if (tokens.Count > 0 && i >= tokens.Count)
                    {
                        var last = tokens[tokens.Count - 1];
                        if (!string.IsNullOrEmpty(last.Separator))
                        {
                            tokens[tokens.Count - 1] = new GroupToken(last.Label, string.Empty);
                        }
                    }
                    return i;
                }
            }
            return -1;
        }

        private struct GroupToken
        {
            public string Label { get; }
            public string Separator { get; }
            public string Display { get; }

            public GroupToken(string label, string separator)
            {
                Label = label ?? string.Empty;
                Separator = separator ?? string.Empty;
                Display = Label + Separator;
            }
        }
    }
}


