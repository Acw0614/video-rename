using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoRename
{
    internal class FieldMenu : Form
    {
        private readonly List<string> labels = new List<string>();
        private readonly List<RectangleF> itemRects = new List<RectangleF>();
        private readonly Panel menuPanel;
        private readonly ToolTip _toolTip;
        private int hoverIndex = -1;
        private Point mouseDownPos;
        private bool isDragging = false;
        private bool mouseDown = false;

        private static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "大小", "视频文件的大小，例如 1.2GB" },
            { "清晰度P", "按分辨率高度命名，例如 1080p" },
            { "清晰度等级", "清晰度等级名称，例如 FHD、2K、4K" },
            { "时长", "视频时长，例如 5m12s" },
            { "年月日", "当前日期，例如 20260915" }
        };

        public FieldMenu()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Theme.Panel;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Deactivate += (s, e) => Close();

            menuPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Panel,
                Padding = new Padding(4),
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            menuPanel.Paint += MenuPanel_Paint;
            menuPanel.MouseMove += MenuPanel_MouseMove;
            menuPanel.MouseDown += MenuPanel_MouseDown;
            menuPanel.MouseUp += MenuPanel_MouseUp;
            menuPanel.Leave += (s, e) =>
            {
                hoverIndex = -1;
                _toolTip.SetToolTip(menuPanel, null);
                menuPanel.Invalidate();
            };
            _toolTip = Theme.NewToolTip();
            _toolTip.InitialDelay = 300;
            _toolTip.ReshowDelay = 200;
            _toolTip.ShowAlways = true;

            base.Controls.Add(menuPanel);
        }

        public void ShowBelow(Control anchor, IEnumerable<string> labels, string excludeLabel = null)
        {
            this.labels.Clear();
            foreach (string label in labels)
            {
                if (!string.Equals(label, excludeLabel, StringComparison.Ordinal))
                    this.labels.Add(label);
            }

            hoverIndex = -1;

            Size size = MeasureSize();
            // Keep the popup compact; labels are intentionally short Chinese labels.
            Point anchorScreen = anchor.PointToScreen(new Point(0, anchor.Height));
            Rectangle anchorScreenRect = anchor.RectangleToScreen(anchor.ClientRectangle);
            Screen screen = Screen.FromRectangle(anchorScreenRect);
            Point screenPoint = anchorScreen;

            if (screenPoint.Y + size.Height > screen.WorkingArea.Bottom)
                screenPoint.Y = anchorScreenRect.Top - size.Height - 4;
            if (screenPoint.X + size.Width > screen.WorkingArea.Right)
                screenPoint.X = Math.Max(screen.WorkingArea.Left, screen.WorkingArea.Right - size.Width);

            // Force the form and panel to the measured size; SetBounds alone gets overridden by layout.
            AutoSize = false;
            MinimumSize = size;
            MaximumSize = size;
            ClientSize = size;
            menuPanel.Size = size;
            StartPosition = FormStartPosition.Manual;
            Location = screenPoint;
            menuPanel.Invalidate();
            Show(GetAncestorForm(anchor));
            BringToFront();
            Activate();
        }

        private static Form GetAncestorForm(Control control)
        {
            Control current = control?.Parent;
            while (current != null)
            {
                Form form = current as Form;
                if (form != null)
                    return form;

                current = current.Parent;
            }

            return null;
        }

        private void MenuPanel_MouseMove(object sender, MouseEventArgs e)
        {
            int index = HitTest(e.Location);
            if (index != hoverIndex)
            {
                hoverIndex = index;
                menuPanel.Invalidate();
                if (index >= 0 && index < labels.Count)
                {
                    string desc;
                    if (Descriptions.TryGetValue(labels[index], out desc) && !string.IsNullOrEmpty(desc))
                        _toolTip.SetToolTip(menuPanel, desc + "（单击插入或拖拽到命名框）");
                    else
                        _toolTip.SetToolTip(menuPanel, "单击插入或拖拽到命名框");
                }
            }
        
            if (mouseDown && !isDragging)
            {
                int dx = e.X - mouseDownPos.X;
                int dy = e.Y - mouseDownPos.Y;
                if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5)
                {
                    isDragging = true;
                    int dragIndex = HitTest(mouseDownPos);
                    if (dragIndex >= 0 && dragIndex < labels.Count)
                    {
                        var data = new DataObject("FieldLabel", labels[dragIndex]);
                        menuPanel.DoDragDrop(data, DragDropEffects.Copy);
                    }
                    mouseDown = false;
                }
            }
        }

        private void MenuPanel_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                mouseDownPos = e.Location;
                mouseDown = true;
                isDragging = false;
            }
        }

        private void MenuPanel_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && mouseDown && !isDragging)
            {
                int index = HitTest(e.Location);
                if (index >= 0 && index < labels.Count)
                {
                    OnFieldClicked?.Invoke(this, new FieldClickedEventArgs(labels[index]));
                }
            }
            mouseDown = false;
            isDragging = false;
        }

        public event EventHandler<FieldClickedEventArgs> OnFieldClicked;

        public class FieldClickedEventArgs : EventArgs
        {
            public string Label { get; }
            public FieldClickedEventArgs(string label) { Label = label; }
        }

        private void MenuPanel_Paint(object sender, PaintEventArgs e)
        {
            try
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                itemRects.Clear();

                const int itemHeight = 28;
                const int padding = 4;
                int y = padding;

                if (menuPanel.Width <= padding * 2 + 2 || menuPanel.Height <= 0)
                    return;

                using StringFormat format = new StringFormat
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.None
                };

                for (int i = 0; i < labels.Count; i++)
                {
                    RectangleF itemRect = new RectangleF(padding, y, menuPanel.Width - padding * 2 - 2f, itemHeight - 2f);
                    itemRects.Add(itemRect);

                    if (i == hoverIndex)
                    {
                        using Brush hover = new SolidBrush(Theme.Drop);
                        using GraphicsPath path = RoundedRect(itemRect, 6f);
                        g.FillPath(hover, path);
                    }
                    else
                    {
                        using Brush normalBg = new SolidBrush(Theme.Panel);
                        using GraphicsPath path = RoundedRect(itemRect, 6f);
                        g.FillPath(normalBg, path);
                    }

                    using Brush textColor = new SolidBrush(Theme.Text);
                    g.DrawString(labels[i], menuPanel.Font, textColor, itemRect.X + 10, itemRect.Y + itemHeight / 2f, format);

                    y += itemHeight;
                }

                using Pen border = new Pen(Theme.Border, 1f);
                g.DrawRectangle(border, 0, 0, menuPanel.Width - 1, menuPanel.Height - 1);
            }
            catch (Exception ex)
            {
                try
                {
                    // AppContext.BaseDirectory 在普通与单文件发布下都指向 exe 目录；
                    // Assembly.Location 在单文件模式恒为空串（IL3000），日志会落到随机 CWD
                    string log = System.IO.Path.Combine(
                        System.AppContext.BaseDirectory,
                        "fieldmenu_error.log");
                    System.IO.File.AppendAllText(log,
                        $"[{DateTime.Now}] Paint error: {ex}\n");
                }
                catch { }
            }
        }

        private int HitTest(Point location)
        {
            for (int i = 0; i < itemRects.Count; i++)
            {
                if (itemRects[i].Contains(location))
                    return i;
            }
            return -1;
        }

        private Size MeasureSize()
        {
            const int itemHeight = 28;
            const int padding = 4;

            int maxWidth = 0;
            Font font = menuPanel.Font;
            foreach (string label in labels)
            {
                SizeF size = TextRenderer.MeasureText(label, font);
                if (size.Width > maxWidth)
                    maxWidth = (int)Math.Ceiling(size.Width);
            }

            int width = maxWidth + padding * 2 + 16;

            int height = labels.Count * itemHeight + padding * 2;

            return new Size(Math.Max(60, width), height);
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _toolTip?.Dispose();
            base.Dispose(disposing);
        }
    }
}
