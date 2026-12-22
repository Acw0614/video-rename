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
        // 本次框选用的鼠标键：左键=叠加选中，右键=减选（框内卡片移出选中）。
        private MouseButtons boxSelectButton;
        private Control boxSelectOrigin;
        private Point boxSelectStartFormPoint;
        private Point boxSelectCurrentFormPoint;
        private Point boxSelectStartContent;
        private Point boxSelectCurrentContent;
        private HashSet<CardControl> boxSelectOriginal;
        private readonly HashSet<Control> boxSelectHookedControls = new HashSet<Control>();

        // 选框填充用独立顶层分层窗口绘制（SelectionBandOverlay，真 alpha
        // 填充+边框，盖在所有控件之上、鼠标穿透）。历史教训：子控件透明
        // 覆盖层会被卡片重画擦掉；XOR 粗框无填充且颜色参数传浅色近恒等
        // 看不见。分层窗口不受子控件重画顺序影响，拖动中原地更新贴图，
        // 结束/取消/关闭时隐藏即可，无残影问题。
        // 颜色区分：左键框选蓝色填充，右键减选红色填充。
        private SelectionBandOverlay boxSelectOverlay;
        // Resize 布局进行中：中途触发的 Scroll 事件不得提前更新选框，
        // 布局全部完成后再统一画回，避免位置与重排后的卡片对不上。
        private bool boxSelectLayoutInProgress;

        // 标题栏（白色区域）左键拖动移动窗口的状态。手工拖动而非
        // WM_NCLBUTTONDOWN 冒充标题栏：后者会吞掉双击事件，
        // 双击标题栏最大化/还原就失效了。
        private bool titleDragArmed;
        private bool titleDragMoved;
        private Point titleDragStartScreen;
        private Point titleDragStartLocation;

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


        // 全窗口拖动框选：除按钮、模板输入区和标题栏外，拖放区、卡片、
        // 列表空白、底部栏背景、状态栏等都能按下起始。左键拖动=框选叠加，
        // 右键拖动=减选；标题栏白色区域左键拖动移动窗口。
        // 移动不超过阈值时原有点击行为照常（卡片切换、缩略图播放、
        // 拖放区选文件、赞助/帮助、右击已选卡片合并）；
        // 超过阈值进入框选/减选，并抑制这次松开本应触发的点击。
        // 外部文件拖放走 OLE DragDrop，不经过这里的 MouseDown，不受影响。
        private void SetupCardBoxSelection()
        {
            HookBoxSelection(this);
            boxSelectScrollTimer.Tick += delegate { AutoScrollCardBoxSelection(); };
            // 窗体移动（键盘移动等）时选框屏幕位置随之失效，按新位置原地更新。
            Move += delegate
            {
                if (boxSelecting) DrawBoxSelectionFrame();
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
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
            var origin = sender as Control;
            if (origin == null) return;

            // 防御：上一次拖动若因异常还留着选框填充，先隐藏再开始。
            EraseBoxSelectionFrame();
            // 新的一次按下开始，旧的点击抑制作废（它只应挡住上一次拖动的松开）。
            boxSelectSuppressClickControl = null;

            // 标题栏白色区域（标题/副标题那条）左键拖动移动窗口，
            // 不参与框选/减选；标题栏上的圆点按钮不在框选钩子内，
            // 按在按钮上不会移窗。双击标题栏最大化/还原不变。
            if (IsTitleBarControl(origin))
            {
                if (e.Button != MouseButtons.Left) return;
                titleDragArmed = true;
                titleDragMoved = false;
                titleDragStartScreen = origin.PointToScreen(e.Location);
                titleDragStartLocation = Location;
                origin.Capture = true;
                return;
            }

            boxSelectArmed = true;
            boxSelecting = false;
            boxSelectButton = e.Button;
            boxSelectOrigin = origin;
            // 左键框选与原选中叠加（两次框选不互相清掉），
            // 右键减选把框内卡片移出原选中；清选中改点列表空白处。
            boxSelectStartFormPoint = BoxSelectionFormPoint(origin, e);
            boxSelectCurrentFormPoint = boxSelectStartFormPoint;
            boxSelectStartContent = FormPointToCardsContent(boxSelectStartFormPoint);
            boxSelectCurrentContent = boxSelectStartContent;
            boxSelectOriginal = new HashSet<CardControl>(cards.Where(c => c.Selected));
            origin.Capture = true;
        }

        private void BoxSelection_MouseMove(object sender, MouseEventArgs e)
        {
            var origin = sender as Control;
            if (origin == null) return;

            if (titleDragArmed)
            {
                if (e.Button != MouseButtons.Left) return;
                Point screen = origin.PointToScreen(e.Location);
                int dx = screen.X - titleDragStartScreen.X;
                int dy = screen.Y - titleDragStartScreen.Y;
                if (!titleDragMoved)
                {
                    // 移动太小算普通点击（双击最大化靠它），不移窗。
                    if (Math.Abs(dx) + Math.Abs(dy) <= 6) return;
                    titleDragMoved = true;
                    if (WindowState == FormWindowState.Maximized)
                    {
                        // 最大化时拖标题栏：先还原，窗口按光标横向比例跟手，
                        // 与系统标题栏行为一致；纵向贴住光标下方一点。
                        double ratio = Width > 0
                            ? (double)(titleDragStartScreen.X - Location.X) / Width
                            : 0.5;
                        Size restoreSize = RestoreBounds.Size;
                        WindowState = FormWindowState.Normal;
                        Location = new Point(
                            screen.X - (int)(ratio * restoreSize.Width),
                            screen.Y - Math.Min(32, titleDragStartScreen.Y - titleDragStartLocation.Y));
                        titleDragStartScreen = screen;
                        titleDragStartLocation = Location;
                        return;
                    }
                }
                Location = new Point(
                    titleDragStartLocation.X + dx,
                    titleDragStartLocation.Y + dy);
                return;
            }

            if (!boxSelectArmed || (e.Button & boxSelectButton) != boxSelectButton) return;

            boxSelectCurrentFormPoint = BoxSelectionFormPoint(origin, e);
            if (!boxSelecting)
            {
                // 与卡片拖动同一阈值：移动太小算普通点击，原行为保持不变。
                if (IsInPlaceClick(boxSelectStartFormPoint, boxSelectCurrentFormPoint))
                    return;
                boxSelecting = true;
                // 跨过阈值立刻置抑制标志：卡片 MouseUp 等处理器订阅更早、
                // 松开时会先于框选 MouseUp 运行，必须在那之前就挡住
                // （左键防切换/播放，右键防松开时弹出合并）。
                boxSelectSuppressClickControl = boxSelectOrigin;
                boxSelectScrollTimer.Start();
            }
            Point newContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
            // MouseMove 高频触发，内容坐标没变时选中与填充都不用重做：
            // Apply 是 O(卡片数)，Draw 要整幅位图重贴，纯浪费。
            if (newContent == boxSelectCurrentContent) return;
            boxSelectCurrentContent = newContent;
            ApplyCardBoxSelection();
            DrawBoxSelectionFrame();
        }

        private void BoxSelection_MouseUp(object sender, MouseEventArgs e)
        {
            var origin = sender as Control;
            if (origin == null) return;

            if (titleDragArmed && e.Button == MouseButtons.Left)
            {
                titleDragArmed = false;
                titleDragMoved = false;
                if (origin.Capture) origin.Capture = false;
                return;
            }

            if (!boxSelectArmed || e.Button != boxSelectButton) return;

            boxSelectCurrentFormPoint = BoxSelectionFormPoint(origin, e);
            if (boxSelecting)
            {
                // 先隐藏填充，再做最终选中更新，松开后不留残影。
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
            bool wasLeft = boxSelectButton == MouseButtons.Left;
            bool inPlace = IsInPlaceClick(boxSelectStartFormPoint, releaseFormPoint);
            EndCardBoxSelection();
            // 快拖丢了 MouseMove 时 boxSelecting 还没置位，松开点已远离按下点：
            // 这是拖动不是点击，别清选中、别弹选文件框。
            if (!inPlace) return;
            // 右键普通点击（未拖动）不在这里做事：已选卡片的合并由
            // 卡片自己的 MouseUp 触发，其余右键点击保持原样无动作。
            if (!wasLeft) return;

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
            if (origin == null || origin.Capture) return;
            if (titleDragArmed && IsTitleBarControl(origin))
            {
                titleDragArmed = false;
                titleDragMoved = false;
                return;
            }
            if (!boxSelectArmed || origin != boxSelectOrigin) return;
            // 捕获被系统收走（切窗口等）时按 Esc 同等处理，恢复框选前选中。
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

        // 原地点击判定（纯逻辑，单测覆盖）：松开点离按下点曼哈顿距离 ≤6px
        // 才算点击。快拖时 MouseMove 可能被合并/丢失，框选逻辑没机会置抑制
        // 标志，松开时靠距离兜底——右键合并已用同一阈值，左键切换选中、
        // 点空白清选中、点拖放区选文件同样要防快拖误触。
        internal static bool IsInPlaceClick(Point down, Point up)
        {
            return Math.Abs(up.X - down.X) + Math.Abs(up.Y - down.Y) <= 6;
        }

        // 框选集合运算（纯逻辑，单测覆盖）：左键叠加 = 原选中 ∪ 框内；
        // 右键减选 = 原选中 − 框内。框外卡片两种模式都保持原选中不变，
        // 所以拖动中把框缩回去，刚被选上/减掉的卡片会实时恢复。
        internal static bool NextBoxSelected(bool wasSelected, bool intersects, bool subtract)
        {
            return subtract
                ? wasSelected && !intersects
                : wasSelected || intersects;
        }

        private void ApplyCardBoxSelection()
        {
            Rectangle rect = CardBoxSelectionRect();
            bool subtract = boxSelectButton == MouseButtons.Right;
            bool toggled = false;
            foreach (CardControl card in cards)
            {
                // 卡片 Bounds 是滚动后的客户区位置，换回内容坐标再与框选矩形比。
                var cardRect = new Rectangle(
                    card.Left - cardsPanel.AutoScrollPosition.X,
                    card.Top - cardsPanel.AutoScrollPosition.Y,
                    card.Width, card.Height);
                bool next = NextBoxSelected(
                    boxSelectOriginal != null && boxSelectOriginal.Contains(card),
                    rect.IntersectsWith(cardRect),
                    subtract);
                if (card.Selected != next)
                {
                    card.Selected = next;
                    toggled = true;
                }
            }
            if (toggled)
                UpdateRunButton(refreshStatus: false);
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

        // 内容坐标选区换回窗体客户区坐标，再转屏幕坐标供填充层贴图。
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

        // 显示/更新选框填充：左键框选蓝色半透明填充+蓝边框，
        // 右键减选红色半透明填充+红边框。填充层是顶层分层窗口，
        // 重复调用原地更新贴图，不受卡片重画影响、拖动全程可见。
        private void DrawBoxSelectionFrame()
        {
            if (!boxSelecting) return;
            Rectangle formRect = CardBoxSelectionFormRect();
            // 纯水平/纯垂直拖动时一维为 0，补到 1px 保证填充可见。
            if (formRect.Width <= 0) formRect.Width = 1;
            if (formRect.Height <= 0) formRect.Height = 1;
            formRect.Intersect(ClientRectangle);
            if (formRect.Width <= 0 || formRect.Height <= 0)
            {
                EraseBoxSelectionFrame();
                return;
            }

            if (boxSelectOverlay == null)
                boxSelectOverlay = new SelectionBandOverlay();
            bool subtract = boxSelectButton == MouseButtons.Right;
            Color fill = subtract
                ? Color.FromArgb(70, 220, 60, 50)
                : Color.FromArgb(70, 0, 120, 215);
            Color border = subtract
                ? Color.FromArgb(230, 220, 60, 50)
                : Color.FromArgb(230, 0, 120, 215);
            boxSelectOverlay.ShowBand(this, RectangleToScreen(formRect), fill, border);
        }

        // 隐藏选框填充。所有结束路径（松开/Esc/取消/捕获丢失/关闭）
        // 都调它；未显示时是空操作，可安全重复调用。
        private void EraseBoxSelectionFrame()
        {
            boxSelectOverlay?.HideBand();
        }

        // 关闭主窗体时一并释放填充层窗口。
        private void DisposeBoxSelectionOverlay()
        {
            if (boxSelectOverlay == null) return;
            boxSelectOverlay.HideBand();
            boxSelectOverlay.Dispose();
            boxSelectOverlay = null;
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
            // 滚动后更新选中并原地更新填充层，选框跟随滚动不残影。
            cardsPanel.AutoScrollPosition = new Point(0, next);
            boxSelectCurrentContent = FormPointToCardsContent(boxSelectCurrentFormPoint);
            ApplyCardBoxSelection();
            DrawBoxSelectionFrame();
        }

        private void CancelCardBoxSelection()
        {
            // Esc/捕获丢失：先隐藏填充，再恢复框选前选中。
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
            // 兜底隐藏填充（各结束路径已先隐藏，这里空操作），绝不留残影。
            EraseBoxSelectionFrame();
            Control origin = boxSelectOrigin;
            boxSelectArmed = false;
            boxSelecting = false;
            boxSelectButton = MouseButtons.None;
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

        // 合并范围（纯逻辑，单测覆盖）：选中的视频进拼接列表（列表顺序）；
        // 选中的图片不进拼接，第一张作合并后视频的封面（多张取第一张）；
        // 未选中的一概不算。
        internal static (List<string> Videos, string CoverImage) MergeSelectionScope(
            IEnumerable<(string Path, bool IsImage, bool Selected)> entries)
        {
            var videos = new List<string>();
            string cover = null;
            foreach (var e in entries)
            {
                if (!e.Selected) continue;
                if (e.IsImage)
                {
                    if (cover == null) cover = e.Path;
                }
                else
                {
                    videos.Add(e.Path);
                }
            }
            return (videos, cover);
        }

        private (List<string> Videos, string CoverImage) GetMergeSelectionScope()
        {
            return MergeSelectionScope(cards.Select(c => (c.Item.path, c.Item.isImage, c.Selected)));
        }

        // 右击合并时取所有选中卡片的视频路径（图片不进拼接；无选中返回空列表）。
        internal List<string> GetSelectedCardPaths()
        {
            return GetMergeSelectionScope().Videos;
        }

        // 选中含图片时取第一张作合并后封面；没选图片返回 null。
        internal string GetSelectedCoverImagePath()
        {
            return GetMergeSelectionScope().CoverImage;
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
            const int maxCardWidth = 720;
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


        // 「开始处理」按钮不带数字（用户要求删掉），作用范围只在悬停提示里报数：
        // 有选中只处理选中，无选中处理全部。
        // refreshStatus=false 供选中变化时调用，只刷按钮不抢状态栏文案。
        private void UpdateRunButton(bool refreshStatus = true)
        {
            int num = GetBatchScopeVideos().Count;
            if (btnRun.Text != "开始处理") btnRun.Text = "开始处理";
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
                    // 跑完恢复按钮文案与悬停提示的作用范围。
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
