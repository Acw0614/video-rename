using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoRename;

namespace VideoRename
{
    internal partial class MainForm : Form
    {
        // 全窗口框选状态。选区锚点存 cardsPanel「内容坐标」
        // （面板客户区坐标 - AutoScrollPosition，滚动后 AutoScrollPosition 为负值），
        // 自动滚动时已选范围不会漂；鼠标位置另存窗体客户区坐标，
        // 这样从标题栏、拖放区、卡片、底栏等任何非按钮处起始都能换算。
        private bool boxSelectArmed;
        private bool boxSelecting;
        private Control boxSelectOrigin;
        private Point boxSelectStartFormPoint;
        private Point boxSelectCurrentFormPoint;
        private Point boxSelectStartContent;
        private Point boxSelectCurrentContent;
        private HashSet<CardControl> boxSelectOriginal;
        private readonly HashSet<Control> boxSelectHookedControls = new HashSet<Control>();

        // 选框用屏幕 DC 的 XOR 粗框（ControlPaint.DrawReversibleFrame）绘制，
        // 画在所有控件之上，不受子控件重画顺序影响。旧的透明覆盖层子控件
        // 方案实机证明不可靠：卡片切换选中整卡重画会擦掉覆盖层选框像素，
        // 失效/补画顺序无法保证覆盖层最后画，拖动中选框消失。
        // XOR 纪律：同一矩形同参数画两次即擦除。已画出的屏幕矩形与颜色
        // 必须原样记录，任何更新/结束/取消/移动/尺寸变化都先擦旧框，
        // 且擦框后、画新框前要同步重画被切换的卡片（Invalidate 是异步的，
        // 不同步的话卡片稍后重画仍会擦掉新框的像素）。
        private Rectangle boxSelectDrawnScreenRect;
        private Color boxSelectDrawnColor;
        private bool boxSelectFrameDrawn;
        // Resize 布局进行中：中途触发的 Scroll 事件不得提前画框，
        // 否则后续卡片重排的异步重画会擦掉它。布局全部完成后再统一画回。
        private bool boxSelectLayoutInProgress;

        // 拖动超过阈值后，本次松开不应再触发起点控件的普通点击
        // （卡片切换、缩略图播放、赞助/帮助）。标志在跨过阈值时就置位，
        // 因为卡片的 MouseUp 处理器订阅得比框选处理器早、会先运行；
        // 点击处理器用 ConsumeBoxSelectClickSuppression 消费它，
        // 下一次 MouseDown 也会清掉，避免误伤后续真正的点击。
        private Control boxSelectSuppressClickControl;
        private DateTime boxSelectSuppressDoubleClickUntil = DateTime.MinValue;

        private readonly System.Windows.Forms.Timer boxSelectScrollTimer =
            new System.Windows.Forms.Timer { Interval = 30 };


        private void OpenImportDialog()
        {
            using FileOrFolderPicker fileOrFolderPicker = new FileOrFolderPicker();
            if (fileOrFolderPicker.ShowDialog(base.Handle) && fileOrFolderPicker.Paths.Count > 0)
            {
                int count = items.Count;
                AddFiles(fileOrFolderPicker.Paths);
                int num = items.Count - count;
                SetStatus((num > 0) ? $"已添加 {num} 个文件，点开始处理执行" : "所选内容中没有可处理的视频或图片", (num > 0) ? Theme.Text : Theme.Err);
            }
        }


        internal void AddFiles(List<string> paths)
        {
            List<string> list = new List<string>();
            List<string> list2 = new List<string>();
            foreach (string path in paths)
            {
                string value = Path.GetExtension(path).ToLower();
                if (Directory.Exists(path))
                {
                    foreach (string item5 in Directory.EnumerateFiles(path, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        value = Path.GetExtension(item5).ToLower();
                        if (Media.VIDEO_EXT.Contains(value))
                        {
                            list.Add(item5);
                        }
                        else if (Media.IMAGE_EXT.Contains(value))
                        {
                            list2.Add(item5);
                        }
                    }
                }
                else if (Media.VIDEO_EXT.Contains(value))
                {
                    list.Add(path);
                }
                else if (Media.IMAGE_EXT.Contains(value))
                {
                    list2.Add(path);
                }
            }
            string selectedCover = null;
            if (list2.Count > 1)
            {
                using SelectCoverForm selectCoverForm = new SelectCoverForm(list2);
                if (selectCoverForm.ShowDialog(this) == DialogResult.OK)
                {
                    selectedCover = selectCoverForm.SelectedPath;
                }
            }
            else if (list2.Count == 1)
            {
                selectedCover = list2[0];
            }

            int insertIndex = 0;
            if (items.Count > 0 && items[0].isImage)
            {
                insertIndex = 1;
            }

            foreach (string h in list)
            {
                List<VideoItem> source = items;
                Func<VideoItem, bool> predicate = (VideoItem it) => it.path == h;
                if (!source.Any(predicate))
                {
                    VideoItem videoItem = new VideoItem();
                    videoItem.path = h;
                    videoItem.name = Path.GetFileName(h);
                    videoItem.isImage = false;
                    videoItem.status = "待处理";
                    videoItem.statusColor = Theme.Dim;
                    VideoItem item = videoItem;
                    items.Insert(insertIndex, item);
                    CardControl item2 = new CardControl(item, this);
                    cards.Insert(insertIndex, item2);
                    insertIndex++;
                }
            }
            if (selectedCover != null && !items.Any((VideoItem it) => it.path == selectedCover))
            {
                VideoItem videoItem2 = new VideoItem();
                videoItem2.path = selectedCover;
                videoItem2.name = Path.GetFileName(selectedCover);
                videoItem2.isImage = true;
                videoItem2.status = "图片封面";
                videoItem2.statusColor = Theme.Gold;
                VideoItem item3 = videoItem2;
                items.Insert(0, item3);
                CardControl item4 = new CardControl(item3, this);
                cards.Insert(0, item4);
            }
            LayoutCards();
            UpdateRunButton();
            foreach (CardControl card in cards)
            {
                if (!card.ThumbStarted)
                {
                    card.ThumbStarted = true;
                    StartThumb(card.Item, card);
                }
            }
        }


        // 缩略图并发限流：原来每卡一个裸 Task.Run，导入 50 个视频就是 50+ 个 ffprobe/ffmpeg
        // 同时跑；限到 4，和批量并行度一致。
        private static readonly SemaphoreSlim _thumbThrottle = new SemaphoreSlim(4, 4);

        private void StartThumb(VideoItem item, CardControl card)
        {
            if (item.isImage)
            {
                try
                {
                    card.SetThumb(LoadImageFile(item.path));
                    return;
                }
                catch
                {
                    return;
                }
            }
            string ffmpeg = Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                return;
            }

            // 缩略图不落盘缓存。旧实现的缓存键是「完整路径 + 文件大小」，而本程序的主要动作
            // 就是改名 —— 名字一变键就变，旧条目永远不可能再命中，只会在 %TEMP% 里一直堆积。
            // 每张卡片本来就只生成一次，直接现抽即可。
            _ = Task.Run(async () =>
            {
                await _thumbThrottle.WaitAsync();
                string tmp = Path.Combine(Path.GetTempPath(), $"vthumb_{Guid.NewGuid():N}.jpg");
                try
                {
                    string videoPath = item.path;
                    if (!File.Exists(videoPath))
                    {
                        Logger.Warn($"缩略图跳过：源文件不存在 -> {videoPath}");
                        return;
                    }

                    string ffprobe = Media.FindTool("ffprobe.exe");
                    int coverIndex = ((ffprobe != null) ? MediaMetadata.FindCoverStreamIndex(ffprobe, videoPath) : (-1));
                    bool ok = false;
                    if (coverIndex >= 0)
                    {
                        string coverArgs = $"-hide_banner -loglevel error -y -threads 1 -i \"{videoPath}\" -map 0:{coverIndex} -frames:v 1 -update 1 -vf \"scale=240:-2\" -q:v 5 \"{tmp}\"";
                        ok = CreateThumbnailFile(ffmpeg, coverArgs, tmp);
                    }

                    if (!ok)
                    {
                        string frameArgs = $"-hide_banner -loglevel error -y -threads 1 -ss 0.8 -i \"{videoPath}\" -frames:v 1 -update 1 -vf \"scale=240:-2\" -q:v 5 \"{tmp}\"";
                        ok = CreateThumbnailFile(ffmpeg, frameArgs, tmp);
                    }

                    if (ok && File.Exists(tmp))
                    {
                        Image img = LoadImageFile(tmp);
                        if (!UiThread.InvokeAsync(card, delegate
                        {
                            card.SetThumb(img);
                        }))
                        {
                            card.SetThumb(img);
                        }
                    }
                    else if (!ok)
                    {
                        Logger.Warn($"缩略图生成失败：{item.path}");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"缩略图生成失败：{item.path} -> {ex.Message}");
                }
                finally
                {
                    _thumbThrottle.Release();
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            });
        }


        private bool CreateThumbnailFile(string ffmpeg, string arguments, string tmp)
        {
            MediaProcessResult result = MediaProcessRunner.Run(
                ffmpeg,
                arguments,
                TimeSpan.FromSeconds(8),
                captureStandardOutput: false,
                captureStandardError: true);
            if (result.TimedOut || result.Canceled)
            {
                return false;
            }
            if (result.ExitCode != 0)
            {
                Logger.Warn($"缩略图 ffmpeg 失败：{Path.GetFileName(tmp)} code={result.ExitCode} stderr={ErrorMessages.Friendly(result.StandardError)}");
                return false;
            }
            return File.Exists(tmp) && new FileInfo(tmp).Length > 0;
        }


        private static Image LoadImageFile(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                throw new IOException("缩略图文件不存在或为空");
            }
            using (FileStream fs = File.OpenRead(path))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                ms.Position = 0;
                using (Image tmp = Image.FromStream(ms, true, false))
                {
                    return new Bitmap(tmp);
                }
            }
        }


        // 全窗口左键拖动框选：除按钮和模板输入区外，标题栏、拖放区、卡片、
        // 列表空白、底部栏背景、状态栏等都能按下起始。移动不超过阈值时
        // 原有点击行为照常（卡片切换、缩略图播放、拖放区选文件、赞助/帮助）；
        // 超过阈值进入框选，并抑制这次松开本应触发的点击。
        // 外部文件拖放走 OLE DragDrop，不经过这里的 MouseDown，不受影响。
        private void SetupCardBoxSelection()
        {
            HookBoxSelection(this);
            boxSelectScrollTimer.Tick += delegate { AutoScrollCardBoxSelection(); };
            // 窗体移动（键盘移动等）时旧屏幕矩形位置已失效：
            // 先按记录原样擦掉，再同步重画后按新位置画回，绝不留残影。
            Move += delegate
            {
                if (!boxSelecting) return;
                EraseBoxSelectionFrame();
                SyncBoxSelectionRepaint();
                DrawBoxSelectionFrame();
            };
        }

        // 递归挂框选起始逻辑。动态添加的卡片在 LayoutCards 里调用本方法；
        // HashSet 保证同一控件重复布局/重新加入面板时不重复订阅。
        private void HookBoxSelection(Control root)
        {
            if (root == null) return;
            if (!IsBoxSelectionExcluded(root) && boxSelectHookedControls.Add(root))
            {
                root.MouseDown += BoxSelection_MouseDown;
                root.MouseMove += BoxSelection_MouseMove;
                root.MouseUp += BoxSelection_MouseUp;
                root.MouseCaptureChanged += BoxSelection_MouseCaptureChanged;
            }
            foreach (Control child in root.Controls)
                HookBoxSelection(child);
        }

        // 卡片被移除/清空后不再被列表引用；从跟踪集合摘掉，避免集合长期持有它们。
        // 事件订阅留在卡片对象上随对象一起回收，不影响仍在列表中的卡片。
        private void ForgetBoxSelectionHooks(Control root)
        {
            if (root == null) return;
            boxSelectHookedControls.Remove(root);
            foreach (Control child in root.Controls)
                ForgetBoxSelectionHooks(child);
        }

        private bool IsBoxSelectionExcluded(Control control)
        {
            // 按钮（含自绘 DotButton/GhostButton，如卡片上的选帧封面/剪辑、
            // 底栏各按钮、标题栏圆点）保持纯点击；模板编辑器是文本输入区，
            // 保留它自己的选词/拖字段行为。赞助/帮助是 Label，纳入框选范围，
            // 靠点击抑制保证普通点击仍打开对应窗口、拖动则框选。
            return control is Button ||
                control is GhostButton ||
                control is DotButton ||
                control is TemplateEditor ||
                control is TextBoxBase ||
                control is ComboBox ||
                control is ListBox ||
                control is TrackBar ||
                control is NumericUpDown ||
                control is DateTimePicker ||
                control is MonthCalendar ||
                control is ScrollBar;
        }

        private Point BoxSelectionFormPoint(Control sender, MouseEventArgs e)
        {
            return PointToClient(sender.PointToScreen(e.Location));
        }

        private Point FormPointToCardsContent(Point formPoint)
        {
            return new Point(
                formPoint.X - cardsPanel.Left - cardsPanel.AutoScrollPosition.X,
                formPoint.Y - cardsPanel.Top - cardsPanel.AutoScrollPosition.Y);
        }

        private bool IsTitleBarControl(Control control)
        {
            return control == header || control == logo || control == sub;
        }

        private void BoxSelection_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var origin = sender as Control;
            if (origin == null) return;

            // 防御：上一次拖动若因异常还留着已画的 XOR 框，先擦掉再开始。
            EraseBoxSelectionFrame();
            // 新的一次按下开始，旧的点击抑制作废（它只应挡住上一次拖动的松开）。
            boxSelectSuppressClickControl = null;

            // 标题栏普通拖动已让位给全窗口框选；保留 Shift+拖动标题栏移动窗口，
            // 否则无边框窗体将无处可拖。双击标题栏最大化/还原不变。
            if (IsTitleBarControl(origin) &&
                (ModifierKeys & Keys.Shift) == Keys.Shift)
            {
                ReleaseCapture();
                SendMessage(Handle, 161, (IntPtr)2, IntPtr.Zero);
                return;
            }

            boxSelectArmed = true;
            boxSelecting = false;
            boxSelectOrigin = origin;
            // 框选一律与原选中叠加（用户要求两次框选不互相清掉），
            // Ctrl 按不按都一样；清选中改点列表空白处。
            boxSelectStartFormPoint = BoxSelectionFormPoint(origin, e);
            boxSelectCurrentFormPoint = boxSelectStartFormPoint;
            boxSelectStartContent = FormPointToCardsContent(boxSelectStartFormPoint);
            boxSelectCurrentContent = boxSelectStartContent;
            boxSelectOriginal = new HashSet<CardControl>(cards.Where(c => c.Selected));
            origin.Capture = true;
        }

        private void BoxSelection_MouseMove(object sender, MouseEventArgs e)
        {
            if (!boxSelectArmed || e.Button != MouseButtons.Left) return;
            var origin = sender as Control;
            if (origin == null) return;

            boxSelectCurrentFormPoint = BoxSelectionFormPoint(origin, e);
            if (!boxSelecting)
            {
                // 与卡片拖动同一阈值：移动太小算普通点击，原行为保持不变。
                if (Math.Abs(boxSelectCurrentFormPoint.X - boxSelectStartFormPoint.X) +
                    Math.Abs(boxSelectCurrentFormPoint.Y - boxSelectStartFormPoint.Y) <= 6)
                    return;
                boxSelecting = true;
                // 跨过阈值立刻置抑制标志：卡片 MouseUp 等处理器订阅更早、
                // 松开时会先于框选 MouseUp 运行，必须在那之前就挡住。
                boxSelectSuppressClickControl = boxSelectOrigin;
                boxSelectScrollTimer.Start();
            }
            else
            {
                // XOR 顺序纪律：先擦旧框，再更新选中/高亮并同步重画，最后画新框。
                EraseBoxSelectionFrame();
            }
            boxSelectCurrentContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
            ApplyCardBoxSelection();
            DrawBoxSelectionFrame();
        }

        private void BoxSelection_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !boxSelectArmed) return;
            var origin = sender as Control;
            if (origin == null) return;

            boxSelectCurrentFormPoint = BoxSelectionFormPoint(origin, e);
            if (boxSelecting)
            {
                // 先擦框，再做最终选中更新，松开后不留残影。
                EraseBoxSelectionFrame();
                boxSelectCurrentContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
                ApplyCardBoxSelection();
                UpdateContextButton();
                UpdateRunButton(refreshStatus: false);
                boxSelectSuppressDoubleClickUntil = DateTime.UtcNow.AddMilliseconds(SystemInformation.DoubleClickTime + 100);
                EndCardBoxSelection();
                return;
            }

            Control clickOrigin = boxSelectOrigin;
            Point releaseFormPoint = boxSelectCurrentFormPoint;
            EndCardBoxSelection();

            // 拖放区原来在 MouseDown 就打开选文件；改到确认是普通点击
            // （未超阈值且在拖放区内松开）才打开，拖动框选不会误弹。
            if (clickOrigin == dropZone && IsFormPointInsideControl(dropZone, releaseFormPoint))
                OpenImportDialog();
            // 框选改为叠加后，清选中靠点列表空白背景（卡片间隙/空白区）：
            // 普通点击不拖动才清，卡片逐个点击切换、拖放区选文件都不受影响。
            else if (clickOrigin == cardsPanel && IsFormPointInsideControl(cardsPanel, releaseFormPoint))
                ClearCardSelection();
        }

        private bool IsFormPointInsideControl(Control control, Point formPoint)
        {
            Point local = control.PointToClient(PointToScreen(formPoint));
            return control.ClientRectangle.Contains(local);
        }

        private void BoxSelection_MouseCaptureChanged(object sender, EventArgs e)
        {
            var origin = sender as Control;
            if (!boxSelectArmed || origin == null || origin != boxSelectOrigin) return;
            // 捕获被系统收走（切窗口等）时按 Esc 同等处理，恢复框选前选中。
            if (!origin.Capture)
                CancelCardBoxSelection();
        }

        internal bool ConsumeBoxSelectClickSuppression(Control control)
        {
            if (control == null || boxSelectSuppressClickControl != control)
                return false;
            boxSelectSuppressClickControl = null;
            return true;
        }

        internal bool ShouldSuppressBoxSelectDoubleClick()
        {
            return DateTime.UtcNow < boxSelectSuppressDoubleClickUntil;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((boxSelecting || boxSelectArmed) && keyData == Keys.Escape)
            {
                CancelCardBoxSelection();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private Rectangle CardBoxSelectionRect()
        {
            int x = Math.Min(boxSelectStartContent.X, boxSelectCurrentContent.X);
            int y = Math.Min(boxSelectStartContent.Y, boxSelectCurrentContent.Y);
            int w = Math.Abs(boxSelectCurrentContent.X - boxSelectStartContent.X);
            int h = Math.Abs(boxSelectCurrentContent.Y - boxSelectStartContent.Y);
            return new Rectangle(x, y, w, h);
        }

        private void ApplyCardBoxSelection()
        {
            Rectangle rect = CardBoxSelectionRect();
            bool toggled = false;
            foreach (CardControl card in cards)
            {
                // 卡片 Bounds 是滚动后的客户区位置，换回内容坐标再与框选矩形比。
                var cardRect = new Rectangle(
                    card.Left - cardsPanel.AutoScrollPosition.X,
                    card.Top - cardsPanel.AutoScrollPosition.Y,
                    card.Width, card.Height);
                // 一律叠加：拖动中实时高亮就是「原选中 ∪ 当前矩形相交」，
                // 原选中的蓝色高亮全程保留，不再被第二次框选清掉。
                bool next = rect.IntersectsWith(cardRect) ||
                    (boxSelectOriginal != null && boxSelectOriginal.Contains(card));
                if (card.Selected != next)
                {
                    card.Selected = next;
                    // 同步重画被切换的卡片：Invalidate 是异步的，若等它稍后
                    // 自己重画，会把随后画上的 XOR 选框像素擦掉。
                    card.Update();
                    toggled = true;
                }
            }
            if (toggled)
            {
                UpdateRunButton(refreshStatus: false);
                // 按钮文字变化的异步重画同理，画新框前先同步刷掉。
                btnRun?.Update();
            }
        }

        // 清除全部选中：框选叠加后的配套出口，挂在列表空白背景的普通点击上。
        private void ClearCardSelection()
        {
            bool any = false;
            foreach (CardControl card in cards)
            {
                if (card.Selected)
                {
                    card.Selected = false;
                    any = true;
                }
            }
            if (!any) return;
            UpdateContextButton();
            UpdateRunButton(refreshStatus: false);
        }

        // 内容坐标选区换回窗体客户区坐标，再转屏幕坐标供 XOR 粗框绘制。
        // 自动滚动时锚点随内容移动，矩形与实际选中范围保持一致。
        private Rectangle CardBoxSelectionFormRect()
        {
            Rectangle rect = CardBoxSelectionRect();
            rect.Offset(
                cardsPanel.Left + cardsPanel.AutoScrollPosition.X,
                cardsPanel.Top + cardsPanel.AutoScrollPosition.Y);
            rect.Intersect(ClientRectangle);
            return rect;
        }

        // 画新框。调用前必须已擦旧框、已更新选中并同步重画被切换的卡片；
        // 这里再同步刷一遍可能被失效的面板/渐变层/按钮，确保画框之后
        // 没有异步重画来擦它的像素。已画状态下重复调用直接返回，
        // 防止同矩形画两次把框擦掉却以为还画着。
        private void DrawBoxSelectionFrame()
        {
            if (!boxSelecting || boxSelectFrameDrawn) return;
            Rectangle formRect = CardBoxSelectionFormRect();
            // 纯水平/纯垂直拖动时一维为 0，补到 1px 保证框可见。
            if (formRect.Width <= 0) formRect.Width = 1;
            if (formRect.Height <= 0) formRect.Height = 1;
            formRect.Intersect(ClientRectangle);
            if (formRect.Width <= 0 || formRect.Height <= 0) return;

            SyncBoxSelectionRepaint();
            Rectangle screenRect = RectangleToScreen(formRect);
            // 粗实线框 + 黑色参数：backColor 名义是框后背景色，但传浅色
            // Theme.BG 时 XOR 结果接近恒等、实机看不见；Thick+Black 是
            // 可逆框的标准可见组合，浅色卡片上反转为深色、深色主题下
            // 反转为浅色，两种主题都对比强烈。擦除必须同参数。
            boxSelectDrawnColor = Color.Black;
            ControlPaint.DrawReversibleFrame(
                screenRect, boxSelectDrawnColor, FrameStyle.Thick);
            boxSelectDrawnScreenRect = screenRect;
            boxSelectFrameDrawn = true;
        }

        // 擦掉已画的 XOR 框：同一屏幕矩形、同一颜色参数再画一次。
        // 所有结束路径（松开/Esc/取消/捕获丢失/移动/尺寸变化/关闭）
        // 都先调它；未画时是空操作，可安全重复调用。
        private void EraseBoxSelectionFrame()
        {
            if (!boxSelectFrameDrawn) return;
            ControlPaint.DrawReversibleFrame(
                boxSelectDrawnScreenRect, boxSelectDrawnColor, FrameStyle.Thick);
            boxSelectFrameDrawn = false;
            boxSelectDrawnScreenRect = Rectangle.Empty;
        }

        // 同步刷掉当前所有待重画区域。Invalidate 异步排队，若画框后
        // 才轮到它们重画，会擦掉选框像素。只刷无效区域，无效为空时是空操作。
        private void SyncBoxSelectionRepaint()
        {
            // 子控件各有自己的无效区域，父控件 Update 不会替它们画，
            // 逐个刷：卡片、面板、渐变层、拖放区、模板栏、按钮、窗体本身。
            // 无效区域为空时 Update 是空操作，每次 MouseMove 调用成本可忽略。
            foreach (CardControl card in cards) card.Update();
            cardsPanel?.Update();
            overlayTop?.Update();
            overlayBottom?.Update();
            dropZone?.Update();
            tplBorder?.Update();
            btnRun?.Update();
            Update();
        }

        // 框选拖到列表上下边缘时自动滚动，鼠标停在边缘（或列表外上下方）
        // 也能持续滚；速度封顶，避免从标题栏/底栏起始时一帧滚过头。
        private void AutoScrollCardBoxSelection()
        {
            if (!boxSelecting) return;
            const int edge = 28;
            int panelClientY = boxSelectCurrentFormPoint.Y - cardsPanel.Top;
            int delta = 0;
            if (panelClientY < edge)
                delta = -Math.Min(28, Math.Max(4, (edge - panelClientY) / 2));
            else if (panelClientY > cardsPanel.ClientSize.Height - edge)
                delta = Math.Min(28, Math.Max(4, (panelClientY - (cardsPanel.ClientSize.Height - edge)) / 2));
            if (delta == 0) return;

            int maxScroll = Math.Max(0, cardsPanel.AutoScrollMinSize.Height - cardsPanel.ClientSize.Height);
            int current = -cardsPanel.AutoScrollPosition.Y;
            int next = Math.Max(0, Math.Min(maxScroll, current + delta));
            if (next == current) return;
            // 先擦框再滚动，滚动/选中更新并同步重画后画新框，框跟随滚动不残影。
            EraseBoxSelectionFrame();
            cardsPanel.AutoScrollPosition = new Point(0, next);
            boxSelectCurrentContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
            ApplyCardBoxSelection();
            DrawBoxSelectionFrame();
        }

        private void CancelCardBoxSelection()
        {
            // Esc/捕获丢失：先擦框，再恢复框选前选中。
            EraseBoxSelectionFrame();
            if (boxSelectOrigin != null)
                boxSelectSuppressClickControl = boxSelectOrigin;
            boxSelectSuppressDoubleClickUntil = DateTime.UtcNow.AddMilliseconds(SystemInformation.DoubleClickTime + 100);
            if (boxSelectOriginal != null)
            {
                foreach (CardControl card in cards)
                {
                    bool next = boxSelectOriginal.Contains(card);
                    if (card.Selected != next)
                    {
                        card.Selected = next;
                        card.Update();
                    }
                }
                UpdateContextButton();
                UpdateRunButton(refreshStatus: false);
            }
            ResetOriginCardDragState();
            EndCardBoxSelection();
        }

        private void ResetOriginCardDragState()
        {
            for (Control c = boxSelectOrigin; c != null; c = c.Parent)
            {
                var card = c as CardControl;
                if (card != null)
                {
                    card.ResetMouseDragState();
                    return;
                }
            }
        }

        private void EndCardBoxSelection()
        {
            // 兜底擦框（各结束路径已先擦过，这里空操作），绝不留残影。
            EraseBoxSelectionFrame();
            Control origin = boxSelectOrigin;
            boxSelectArmed = false;
            boxSelecting = false;
            boxSelectOrigin = null;
            boxSelectOriginal = null;
            boxSelectScrollTimer.Stop();
            if (origin != null && origin.Capture) origin.Capture = false;
        }

        // 卡片被点击切换选中后回调：刷新底栏上下文按钮与「开始处理」计数。
        internal void ToggleCardSelected(CardControl card, bool selected)
        {
            UpdateContextButton();
            UpdateRunButton(refreshStatus: false);
        }

        // 是否有选中的视频卡片（图片卡不算：只选中封面图时批量仍处理全部视频）。
        private bool HasSelectedVideos()
        {
            return cards.Any(c => c.Selected && !c.Item.isImage);
        }

        // 底栏批量按钮的统一作用范围：有选中视频只处理选中的，无选中处理全部。
        // 导出 GIF、开始处理、重置封面共用这一条规则。
        private List<VideoItem> GetBatchScopeVideos()
        {
            bool hasSelection = HasSelectedVideos();
            return cards
                .Where(c => !c.Item.isImage && (!hasSelection || c.Selected))
                .Select(c => c.Item)
                .ToList();
        }

        // 右击合并时取所有选中卡片的视频路径（图片不能参与合并；无选中返回空列表）。
        internal List<string> GetSelectedCardPaths()
        {
            List<string> paths = new List<string>();
            foreach (CardControl card in cards)
            {
                if (card.Selected && !card.Item.isImage)
                {
                    paths.Add(card.Item.path);
                }
            }
            return paths;
        }

        // 底栏上下文按钮：有选中=「移除选中」，无选中=「清空列表」。
        private void UpdateContextButton()
        {
            bool hasSelection = cards.Any((CardControl c) => c.Selected);
            btnContext.Text = hasSelection ? "移除选中" : "清空";
            tt.SetToolTip(btnContext, hasSelection ? "移除选中的卡片" : "清空视频列表");
        }

        private void RemoveSelectedCards()
        {
            if (batchRunning)
            {
                SetStatus("正在处理，暂时不能移除卡片", Theme.Dim);
                return;
            }
            ProcessTracker.KillAllTracked();
            foreach (CardControl card in cards.Where((CardControl c) => c.Selected).ToList())
            {
                items.Remove(card.Item);
                cards.Remove(card);
                cardsPanel.Controls.Remove(card);
                ForgetBoxSelectionHooks(card);
            }
            LayoutCards();
            UpdateRunButton();
            UpdateContextButton();
            SetStatus("已移除选中的卡片", Theme.Gold);
        }


        private void ClearCardList()
        {
            if (batchRunning)
            {
                SetStatus("正在处理，暂时不能清空列表", Theme.Dim);
                return;
            }
            ProcessTracker.KillAllTracked();
            cardsPanel.SuspendLayout();
            cardsPanel.Controls.Clear();
            foreach (CardControl card in cards)
                ForgetBoxSelectionHooks(card);
            cards.Clear();
            items.Clear();
            cardsPanel.ResumeLayout(true);
            LayoutCards();
            UpdateRunButton();
            UpdateContextButton();
            SetStatus("已清空视频列表", Theme.Gold);
        }


      private void LayoutCards()
      {
          cardsPanel.SuspendLayout();
          cardsPanel.Controls.Clear();
            // 卡片改走响应式多列：面板够宽就并排多列，最大化时不再挤在中间一条窄列里。
            // 单列时保持老样子（最宽 800 居中）；多列时卡片铺满整个宽度。
            const int minCardWidth = 520;
            const int maxCardWidth = 800;
            const int gap = 16;
            int panelW = cardsPanel.ClientSize.Width;
            int columns = Math.Max(1, (panelW + gap) / (minCardWidth + gap));
            int cardWidth = (panelW - (columns - 1) * gap) / columns;
            int x0 = 0;
            if (cardWidth > maxCardWidth)
            {
                cardWidth = maxCardWidth;
                x0 = Math.Max(0, (panelW - (columns * cardWidth + (columns - 1) * gap)) / 2);
            }
            int rows = (cards.Count + columns - 1) / columns;
            for (int i = 0; i < cards.Count; i++)
            {
                int col = i % columns;
                int row = i / columns;
                CardControl card = cards[i];
                card.SetBounds(x0 + col * (cardWidth + gap), row * 112, cardWidth, 100);
                // 新导入的卡片也要能从卡片本身起始框选；重复布局不会重复订阅。
                HookBoxSelection(card);
                cardsPanel.Controls.Add(card);
            }
            int totalH = rows <= 0 ? 0 : (rows - 1) * 112 + 100 + 4;
            cardsPanel.AutoScrollMinSize = new Size(0, Math.Max(0, totalH));
            cardsPanel.ResumeLayout(true);
            cardsPanel.Invalidate();
        }


        // 「开始处理」计数随作用范围变：有选中显示选中数，无选中显示全部视频数。
        // refreshStatus=false 供选中变化时调用，只刷按钮不抢状态栏文案。
        private void UpdateRunButton(bool refreshStatus = true)
        {
            int num = GetBatchScopeVideos().Count;
            string text = ((num == 0) ? "开始处理" : $"开始处理 {num}");
            if (btnRun.Text != text) btnRun.Text = text;
            if (tt != null)
            {
                string tip = HasSelectedVideos()
                    ? $"开始处理：只重命名选中的 {num} 个视频并写入封面"
                    : "开始处理：重命名所有视频并写入封面";
                if (tt.GetToolTip(btnRun) != tip) tt.SetToolTip(btnRun, tip);
            }
            if (refreshStatus && items.Any((VideoItem it) => !it.isImage && it.status == "待处理"))
            {
                SetStatus("就绪", Theme.Dim);
            }
        }


        // internal：卡片上手动改名后，附属文件没跟随时由 CardControl 来提示。
        // refreshThumb=true 时同一趟 UI 投递里顺带重抽缩略图：原来成功路径要投递两次
        // （一次 UpdateStatus、一次单独的 StartThumb），中间还多做一次 RefreshMeta。
        internal void UpdateStatus(VideoItem v, string msg, Color c, bool refreshThumb = false)
        {
            try
            {
                UiThread.InvokeAsync(this, delegate
                {
                    v.status = msg;
                    v.statusColor = c;
                    foreach (CardControl card in cards)
                    {
                        if (card.Item == v)
                        {
                            card.RefreshMeta(); card.Refresh();
                            if (refreshThumb) StartThumb(v, card);
                        }
                    }
                });
            }
            catch (Exception statusEx)
            {
                Logger.Warn($"状态刷新失败：{statusEx.Message}");
            }
        }


        private void SetRunButtonState(bool running, string text = "开始处理")
        {
            // RunAll / RestoreAllCovers / 选帧抽帧都走这里 → 一处维护 batchRunning。
            // 顺带把「重置封面」也禁用：批量进行中再触发一次批量封面写入会互相踩文件。
            batchRunning = running;
            try
            {
                UiThread.InvokeAsync(this, delegate
                {
                    btnRun.Enabled = !running;
                    btnRun.Text = (running ? "处理中..." : text);
                    btnRestoreCover.Enabled = !running;
                    btnExportGif.Enabled = !running;
                    // 跑完恢复带计数的文案（选中几个显示几个），别停在光秃秃的「开始处理」。
                    if (!running) UpdateRunButton(refreshStatus: false);
                });
            }
            catch (Exception buttonEx)
            {
                Logger.Warn($"按钮状态刷新失败：{buttonEx.Message}");
            }
        }
    }
}
