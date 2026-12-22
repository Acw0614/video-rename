using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using VideoRename;

namespace VideoRename
{
    internal partial class MainForm : Form
    {

        private static Size AdaptSize(int w, int h)
        {
            try
            {
                Rectangle workingArea = Screen.PrimaryScreen.WorkingArea;
                int val = Math.Min(h, workingArea.Height - 40);
                int val2 = Math.Min(w, workingArea.Width - 40);
                return new Size(Math.Max(val2, 560), Math.Max(val, 480));
            }
            catch
            {
                return new Size(w, h);
            }
        }


        private void BuildUi()
        {
            BuildTitleBar();
            BuildDropZone();
            BuildToolbar();
            BuildBottomBar();
            SetupTooltips();
            // 静态控件都建好后再递归挂全窗口框选；动态卡片在 LayoutCards 里补挂。
            SetupCardBoxSelection();
            base.Resize += delegate
            {
                // 尺寸变化时先隐藏选框填充，布局与卡片重排全部完成后再画回。
                EraseBoxSelectionFrame();
                boxSelectLayoutInProgress = true;
                Relayout();
                LayoutCards();
                boxSelectLayoutInProgress = false;
                if (boxSelecting)
                    DrawBoxSelectionFrame();
            };
        }


        private void BuildTitleBar()
        {
            header = new Panel
            {
                Dock = DockStyle.Top,
                // 72 而非 64：标题 15pt 粗体在用户字体/DPI 下实际行高超过
                // 原标签框，字顶被截。加高后与拖放区（y=96）仍留 24px 间隔，
                // 卡片区起始（158）不变；标题栏拖动区域随 header 本身走。
                Height = 72,
                BackColor = Theme.Panel
            };
            // 标题栏白色区域左键拖动移动窗口（在框选 MouseDown 里处理），不参与框选。
            // 双击标题栏切换最大化/还原（无边框窗体默认没有这个行为，得自己加）。
            header.DoubleClick += TitleBar_DoubleClick;
            logo = new Label
            {
                Text = "淮 · Video Rename",
                // 标签框给足行高并垂直居中：15pt 粗体实际行高约 32px+，
                // 原 30px 高贴顶画，字顶被截（用户实机截图）。
                // 底边 10+36=46，不压副标题（y=48）。
                Size = new Size(300, 36),
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                ForeColor = Theme.Title,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(24, 10)
            };
            logo.DoubleClick += TitleBar_DoubleClick;
            sub = new Label
            {
                Text = "批量重命名 · 封面替换 · 画质无损",
                Size = new Size(460, 22),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(24, 48)
            };
            sub.DoubleClick += TitleBar_DoubleClick;
            btnMin = new DotButton("min");
            btnMin.Click += delegate
            {
                base.WindowState = FormWindowState.Minimized;
            };
            btnMax = new DotButton("max");
            btnMax.Click += delegate
            {
                base.WindowState = ((base.WindowState != FormWindowState.Maximized) ? FormWindowState.Maximized : FormWindowState.Normal);
            };
            btnClose = new DotButton("close");
            btnClose.Click += delegate
            {
                Close();
            };
            header.Controls.Add(logo);
            header.Controls.Add(sub);
            header.Controls.Add(btnMin);
            header.Controls.Add(btnMax);
            header.Controls.Add(btnClose);
            darkBtn = new DotButton("dark");
            darkBtn.Click += delegate
            {
                ToggleTheme();
            };
            header.Controls.Add(darkBtn);
            base.Controls.Add(header);
        }


        private void BuildDropZone()
        {
            dropZone = new Panel
            {
                AllowDrop = true,
                BackColor = Theme.Drop
            };
            dropZone.Paint += DropZone_Paint;
            dropZone.DragEnter += DropZone_DragEnter;
            dropZone.DragLeave += delegate
            {
                dropZone.BackColor = Theme.Drop;
                dropZone.Invalidate();
            };
            dropZone.DragDrop += DropZone_DragDrop;
            // 点击打开选文件改由框选逻辑在 MouseUp 确认普通点击后触发，
            // 否则从拖放区拖动框选会在按下瞬间误弹文件对话框。
            base.Controls.Add(dropZone);
            cardsPanel = new SmoothScrollPanel
           {
                AutoScroll = true,
                BackColor = Theme.BG
           };
            cardsPanel.HorizontalScroll.Enabled = false;
            cardsPanel.HorizontalScroll.Visible = false;
            cardsPanel.Scroll += Cards_Scroll;
            cardsPanel.AllowDrop = true;
            cardsPanel.DragEnter += DropZone_DragEnter;
            cardsPanel.DragDrop += DropZone_DragDrop;
            cardsPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Dark ? Color.FromArgb(255, 120, 120, 120) : Color.FromArgb(255, 180, 180, 180), 1.4f))
                {
                    pen.DashStyle = DashStyle.Dash;
                    e.Graphics.DrawRectangle(pen, 0, 0, cardsPanel.Width - 1, cardsPanel.Height - 1);
                }
                // 选框填充用顶层分层窗口绘制，盖在所有控件之上，不画在面板层。
            };
            base.Controls.Add(cardsPanel);
            overlayTop = new FadeOverlay(top: true)
            {
                Location = new Point(24, 198),
                Size = new Size(base.Width - 48, 36)
            };
            overlayBottom = new FadeOverlay(top: false)
            {
                Location = new Point(24, base.Height - 188),
                Size = new Size(base.Width - 48, 36)
            };
            base.Controls.Add(overlayTop);
            base.Controls.Add(overlayBottom);
        }


        private void BuildToolbar()
        {
            btnConfig = new Button
           {
               Text = "模板",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
               Cursor = Cursors.Hand
           };
           btnConfig.FlatAppearance.BorderSize = 1;
           btnConfig.FlatAppearance.BorderColor = Theme.Border;
           btnConfig.Click += delegate
          {
              ShowConfig();
          };
           base.Controls.Add(btnConfig);
           btnContext = new Button
           {
               Text = "清空",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
           };
           btnContext.FlatAppearance.BorderSize = 1;
           btnContext.FlatAppearance.BorderColor = Theme.Border;
           btnContext.Click += delegate
           {
               // 上下文按钮：有选中卡片时是「移除选中」，否则是「清空列表」
               if (cards.Any((CardControl c) => c.Selected))
               {
                   RemoveSelectedCards();
               }
               else
               {
                   ClearCardList();
               }
           };
           base.Controls.Add(btnContext);
           tplBorder = new Panel
           {
               BackColor = Theme.Panel
           };
           tplBorder.Paint += delegate(object s, PaintEventArgs e)
           {
               using Pen pen = new Pen(Theme.Border, 1f);
               Rectangle clientRectangle = tplBorder.ClientRectangle;
               e.Graphics.DrawRectangle(pen, clientRectangle.X, clientRectangle.Y, clientRectangle.Width - 1, clientRectangle.Height - 1);
           };
           base.Controls.Add(tplBorder);
           tplBox = new TemplateEditor
           {
               BackColor = Theme.Panel
           };
           tplBox.Display = TemplateTokens.ToDisplay(config.ListTemplate);
           tplBox.Changed += (s, e) => SaveConfig();
           tplBorder.Controls.Add(tplBox);
           btnRun = new Button
           {
               Text = "开始处理",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
               Cursor = Cursors.Hand
           };
           btnRun.FlatAppearance.BorderSize = 1;
           btnRun.FlatAppearance.BorderColor = Theme.Border;
           btnRun.Click += delegate
           {
               RunAll();
           };
           base.Controls.Add(btnRun);

           btnRestoreCover = new Button
           {
               Text = "重置封面",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
               Cursor = Cursors.Hand
           };
           btnRestoreCover.FlatAppearance.BorderSize = 1;
           btnRestoreCover.FlatAppearance.BorderColor = Theme.Border;
           btnRestoreCover.Click += delegate
           {
               int scopeCount = GetBatchScopeVideos().Count;
               string scopeText = HasSelectedVideos() ? $"选中的 {scopeCount} 个视频" : "所有视频";
               if (MessageBox.Show($"确定要将{scopeText}的封面重置为视频画面吗？", "淮 · Video Rename", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
               {
                   RestoreAllCovers();
               }
           };
           base.Controls.Add(btnRestoreCover);

           btnExportGif = new Button
           {
               Text = "导出 GIF",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
               Cursor = Cursors.Hand
           };
           btnExportGif.FlatAppearance.BorderSize = 1;
           btnExportGif.FlatAppearance.BorderColor = Theme.Border;
           btnExportGif.Click += delegate
           {
               ExportGifs();
           };
           base.Controls.Add(btnExportGif);

            btnReset = new GhostButton(true)
            {
                Text = "字段",
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnReset.Click += (s, e) =>
            {
                try
                {
                    var menu = new FieldMenu();
                    menu.OnFieldClicked += (s, args) => { tplBox.AddField(args.Label); menu.Close(); };
                    menu.ShowBelow(btnReset, TemplateTokens.GetFieldLabels());
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"字段菜单打开失败:\n{ex.Message}\n\n{ex.StackTrace}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            tplBorder.Controls.Add(btnReset);
        }


        private void BuildBottomBar()
        {
            bar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                BackColor = Theme.BG,
                Padding = new Padding(24, 0, 24, 0)
            };
            sponsorBtn = new Label
            {
                Text = "赞助",
                Size = new Size(44, 22),
                ForeColor = Theme.Dim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Location = new Point(24, 3),
                Cursor = Cursors.Hand
            };
            sponsorBtn.MouseEnter += delegate
            {
                sponsorBtn.ForeColor = Theme.Gold;
            };
            sponsorBtn.MouseLeave += delegate
            {
                sponsorBtn.ForeColor = Theme.Dim;
            };
            sponsorBtn.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (ConsumeBoxSelectClickSuppression(sponsorBtn)) return;
                if (e.Button != MouseButtons.Left) return;
                ShowSponsor();
            };
            helpBtn = new Label
            {
                Text = "帮助",
                Size = new Size(44, 22),
                ForeColor = Theme.Dim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Location = new Point(76, 3),
                Cursor = Cursors.Hand
            };
            helpBtn.MouseEnter += delegate
            {
                helpBtn.ForeColor = Theme.Gold;
            };
            helpBtn.MouseLeave += delegate
            {
                helpBtn.ForeColor = Theme.Dim;
            };
            helpBtn.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (ConsumeBoxSelectClickSuppression(helpBtn)) return;
                if (e.Button != MouseButtons.Left) return;
                ShowHelp();
            };
            statusLabel = new Label
            {
                Text = "就绪",
                AutoSize = true,
                MaximumSize = new Size(300, 0),
                ForeColor = Theme.Dim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Location = new Point(128, 3)
            };
            versionStatus = new Label
            {
                Text = VERSION_TEXT,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = Theme.Dimmer,
                AutoSize = true,
                Location = new Point(0, 0)
            };
            bar.Controls.Add(sponsorBtn);
            bar.Controls.Add(helpBtn);
            bar.Controls.Add(statusLabel);
            bar.Controls.Add(versionStatus);
            base.Controls.Add(bar);
        }


        private void SetupTooltips()
        {
            tt = new ToolTip();
            tt.SetToolTip(btnRun, "开始处理：重命名所有视频并写入封面（有选中时只处理选中的）");
            tt.SetToolTip(btnExportGif, "按书签标记批量导出 GIF：每个标记一个，不超过 2MB，可按标记名称筛选");
             tt.SetToolTip(btnRestoreCover, "重置封面：提取视频画面作为新封面并清除旧封面（有选中时只重置选中的）");
            tt.SetToolTip(darkBtn, "切换夜间模式");
            tt.SetToolTip(btnContext, "清空视频列表");
            tt.SetToolTip(btnConfig, "打开模板设置：自定义封面与重命名模板（拖视频到程序图标上即按此配置处理）");
            tt.SetToolTip(tplBox, "拖字段插入；←→选择；Backspace删除整段字段");
            tt.SetToolTip(btnReset, "拖拽字段到命名框插入");
            tt.SetToolTip(helpBtn, "打开使用教程");
            tt.SetToolTip(sponsorBtn, "支持开发者");
            tt.SetToolTip(dropZone, "拖入视频、文件夹或封面图片，或点击此处选择视频文件");
            tt.SetToolTip(btnMin, "最小化");
            tt.SetToolTip(btnMax, "最大化 / 还原");
            tt.SetToolTip(btnClose, "关闭");
        }


        private void Relayout()
        {
            // 布局会移动控件；若正框选，先隐藏选框填充，
            // 画回由 Resize 处理器在 LayoutCards 后统一做。
            EraseBoxSelectionFrame();
            int w = base.ClientSize.Width;
            int h = base.ClientSize.Height;

            btnMin.SetBounds(w - 96, 18, 20, 20);
            btnMax.SetBounds(w - 68, 18, 20, 20);
            btnClose.SetBounds(w - 40, 18, 20, 20);
           darkBtn.SetBounds(w - 124, 18, 20, 20);

            dropZone.SetBounds(24, 96, w - 48, 50);

            int cardsTop = 158;
            int bottomAreaHeight = 88;
            cardsPanel.SetBounds(24, cardsTop, w - 48, h - cardsTop - bottomAreaHeight);
            overlayTop.SetBounds(24, cardsTop, w - 48, 36);
            overlayBottom.SetBounds(24, h - bottomAreaHeight - 36, w - 48, 36);

            int btnRowY = h - bottomAreaHeight + 12;
            
           const int btnGap = 8;
           const int rightMargin = 24;
           const int btnGifWidth = 104;
           const int btnConfigWidth = 56;
           const int btnContextWidth = 56;
           const int btnRestoreWidth = 96;
           const int btnRunWidth = 112;
           const int tplMinWidth = 184;
           const int resetWidth = 60;

            // 底部一行：模板栏（弹性缩窄让位）| 导出 GIF | 模板 | 清空 | 重置封面 | 开始处理
            // 模板栏与五个按钮之间共 5 个等宽间距，公式必须全算进去：
            // 旧公式少算一个 gap，「重置封面」与「开始处理」间距恒为 0 贴在一起，
            // 窄窗时模板栏下限 300 还会把按钮链挤出窗外、右端截断。
            // 按钮宽度按各自文案收紧（开始处理文案已缩短为「开始处理 {num}」），
            // 模板栏下限降到 200，窄窗先缩模板栏、按钮组间距恒定不挤压。
            int tplBorderLeft = 24;
            int buttonsWidth = btnGifWidth + btnConfigWidth + btnContextWidth
                + btnRestoreWidth + btnRunWidth + btnGap * 5;
            int tplBorderWidth = Math.Max(tplMinWidth,
                w - tplBorderLeft - rightMargin - buttonsWidth);
            int btnGifLeft = tplBorderLeft + tplBorderWidth + btnGap;
            int btnConfigLeft = btnGifLeft + btnGifWidth + btnGap;
            int btnContextLeft = btnConfigLeft + btnConfigWidth + btnGap;
            int btnRestoreLeft = btnContextLeft + btnContextWidth + btnGap;
            int btnRunLeft = btnRestoreLeft + btnRestoreWidth + btnGap;

           tplBorder.SetBounds(tplBorderLeft, btnRowY, tplBorderWidth, 40);
           tplBox.SetBounds(4, 6, Math.Max(20, tplBorderWidth - resetWidth - 8), 28);
           btnReset.SetBounds(tplBorderWidth - resetWidth - 4, 2, resetWidth, 32);

           btnExportGif.SetBounds(btnGifLeft, btnRowY, btnGifWidth, 36);
           btnConfig.SetBounds(btnConfigLeft, btnRowY, btnConfigWidth, 36);
           btnContext.SetBounds(btnContextLeft, btnRowY, btnContextWidth, 36);
           btnRestoreCover.SetBounds(btnRestoreLeft, btnRowY, btnRestoreWidth, 36);
           btnRun.SetBounds(btnRunLeft, btnRowY, btnRunWidth, 36);

            int barW = bar.Width > 0 ? bar.Width : w;
            versionStatus.Location = new Point(barW - versionStatus.PreferredWidth - 24, 3);

            // 自定义绘制的控件默认不在尺寸变化时整面重绘：最大化后只画新露出的
            // 一条，旧画面残留，拖放区会看成两个框。每次布局后强制它们整面重画。
            dropZone.Invalidate();
            cardsPanel.Invalidate();
            tplBorder.Invalidate();
            overlayTop.Invalidate();
            overlayBottom.Invalidate();
        }


        // 双击标题栏：最大化/还原来回切（和右上角那个最大化圆点同一个动作）。
        // 刚结束一次框选拖动时抑制，避免拖完紧接着的点击被误判成双击。
        private void TitleBar_DoubleClick(object sender, EventArgs e)
        {
            if (ShouldSuppressBoxSelectDoubleClick()) return;
            base.WindowState = ((base.WindowState != FormWindowState.Maximized) ? FormWindowState.Maximized : FormWindowState.Normal);
        }


        private void Cards_Scroll(object sender, ScrollEventArgs e)
        {
            // 框选/减选拖动中滚动（自动滚动或滚轮）后更新选中与填充层。
            int num = cardsPanel.VerticalScroll.Maximum - cardsPanel.ClientSize.Height + 1;
            if (num < 0)
            {
                num = 0;
            }
            int value = cardsPanel.VerticalScroll.Value;
            overlayTop.Level = ((num <= 0) ? 0f : Math.Min(1f, (float)value / 45f));
            overlayBottom.Level = ((num <= 0) ? 0f : Math.Min(1f, (float)(num - value) / 45f));
            cardsPanel.Invalidate();
            if (boxSelecting && !boxSelectLayoutInProgress)
            {
                boxSelectCurrentContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
                ApplyCardBoxSelection();
                DrawBoxSelectionFrame();
            }
        }


        private void DropZone_Paint(object sender, PaintEventArgs e)
        {
            int num = 5;
            int num2 = 5;
            int num3 = dropZone.Width - 5;
            int num4 = dropZone.Height - 5;
            using (Pen pen = new Pen(Theme.Gold, 1.4f))
            {
                pen.DashStyle = DashStyle.Dash;
                e.Graphics.DrawLine(pen, num, num2, num3, num2);
                e.Graphics.DrawLine(pen, num3, num2, num3, num4);
                e.Graphics.DrawLine(pen, num3, num4, num, num4);
                e.Graphics.DrawLine(pen, num, num4, num, num2);
            }
            using Brush brush = new SolidBrush(Theme.Dimmer);
            StringFormat stringFormat = new StringFormat();
            stringFormat.Alignment = StringAlignment.Center;
            stringFormat.LineAlignment = StringAlignment.Center;
            e.Graphics.DrawString("拖入文件或文件夹，或点击此处选择文件", new Font("Microsoft YaHei UI", 9.5f), brush, new RectangleF(10f, 5f, dropZone.Width - 20, dropZone.Height - 10), stringFormat);
        }


            private void DropZone_DragEnter(object sender, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effect = DragDropEffects.Copy;
                    dropZone.BackColor = Theme.Drop;
                    dropZone.Invalidate();
                }
            }


        private void DropZone_DragDrop(object sender, DragEventArgs e)
        {
            dropZone.BackColor = Theme.Drop;
            dropZone.Invalidate();
            string[] source = (string[])e.Data.GetData(DataFormats.FileDrop);
            AddFiles(source.ToList());
        }
    }
}
