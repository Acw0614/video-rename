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
        // 视频列表框选状态。坐标统一存「内容坐标」（客户区坐标 - AutoScrollPosition，
        // AutoScrollPosition 滚动后为负值），这样自动滚动时矩形和卡片位置都不会漂。
        private bool boxSelectArmed;
        private bool boxSelecting;
        private bool boxSelectAppend;
        private Point boxSelectStartContent;
        private Point boxSelectCurrentContent;
        private Point boxSelectLastClient;
        private HashSet<CardControl> boxSelectOriginal;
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


        // 空白处左键拖动框选。卡片本身吃掉自己的鼠标事件，所以挂在 cardsPanel 上的
        // MouseDown 只会从空白/间隙触发，不影响卡片点击、右击合并和文件拖放导入
        // （外部拖放走 OLE DragDrop，不经过这里的 MouseDown）。
        private void SetupCardBoxSelection()
        {
            cardsPanel.MouseDown += CardsPanel_MouseDown;
            cardsPanel.MouseMove += CardsPanel_MouseMove;
            cardsPanel.MouseUp += CardsPanel_MouseUp;
            cardsPanel.MouseCaptureChanged += delegate
            {
                // 捕获被系统收走（切窗口等）时按 Esc 同等处理，恢复框选前选中。
                if (boxSelecting && !cardsPanel.Capture) CancelCardBoxSelection();
                else if (boxSelectArmed && !cardsPanel.Capture) boxSelectArmed = false;
            };
            boxSelectScrollTimer.Tick += delegate { AutoScrollCardBoxSelection(); };
        }

        private Point CardsPanelToContent(Point client)
        {
            return new Point(
                client.X - cardsPanel.AutoScrollPosition.X,
                client.Y - cardsPanel.AutoScrollPosition.Y);
        }

        private void CardsPanel_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            boxSelectArmed = true;
            boxSelecting = false;
            // 现有卡片点击是逐个切换、多张可同时选中，没有 Ctrl 区分；
            // 框选按惯例：普通拖替换原选中，按住 Ctrl 拖追加。
            boxSelectAppend = (ModifierKeys & Keys.Control) == Keys.Control;
            boxSelectLastClient = e.Location;
            boxSelectStartContent = CardsPanelToContent(e.Location);
            boxSelectCurrentContent = boxSelectStartContent;
            boxSelectOriginal = new HashSet<CardControl>(cards.Where(c => c.Selected));
            cardsPanel.Capture = true;
        }

        private void CardsPanel_MouseMove(object sender, MouseEventArgs e)
        {
            if (!boxSelectArmed || e.Button != MouseButtons.Left) return;
            boxSelectLastClient = e.Location;
            if (!boxSelecting)
            {
                // 与卡片拖动同一阈值：移动太小算普通点击，空白处点击原行为是无动作，保持不变。
                if (Math.Abs(e.X - (boxSelectStartContent.X + cardsPanel.AutoScrollPosition.X)) +
                    Math.Abs(e.Y - (boxSelectStartContent.Y + cardsPanel.AutoScrollPosition.Y)) <= 6)
                    return;
                boxSelecting = true;
                boxSelectScrollTimer.Start();
            }
            boxSelectCurrentContent = CardsPanelToContent(e.Location);
            ApplyCardBoxSelection();
            cardsPanel.Invalidate();
        }

        private void CardsPanel_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !boxSelectArmed) return;
            if (boxSelecting)
            {
                boxSelectLastClient = e.Location;
                boxSelectCurrentContent = CardsPanelToContent(e.Location);
                ApplyCardBoxSelection();
                UpdateContextButton();
            }
            EndCardBoxSelection();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (boxSelecting && keyData == Keys.Escape)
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
            foreach (CardControl card in cards)
            {
                // 卡片 Bounds 是滚动后的客户区位置，换回内容坐标再与框选矩形比。
                var cardRect = new Rectangle(
                    card.Left - cardsPanel.AutoScrollPosition.X,
                    card.Top - cardsPanel.AutoScrollPosition.Y,
                    card.Width, card.Height);
                bool next = rect.IntersectsWith(cardRect) ||
                    (boxSelectAppend && boxSelectOriginal.Contains(card));
                if (card.Selected != next) card.Selected = next;
            }
        }

        private void DrawCardBoxSelection(Graphics g)
        {
            if (!boxSelecting) return;
            Rectangle rect = CardBoxSelectionRect();
            rect.Offset(cardsPanel.AutoScrollPosition);
            rect.Intersect(cardsPanel.ClientRectangle);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            using (var fill = new SolidBrush(Color.FromArgb(48, Theme.Accent)))
                g.FillRectangle(fill, rect);
            using (var pen = new Pen(Theme.Accent, 1.5f))
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        }

        // 框选拖到上下边缘时自动滚动，鼠标停在边缘也能持续滚。
        private void AutoScrollCardBoxSelection()
        {
            if (!boxSelecting) return;
            const int edge = 28;
            int delta = 0;
            if (boxSelectLastClient.Y < edge)
                delta = -Math.Max(4, (edge - boxSelectLastClient.Y) / 2);
            else if (boxSelectLastClient.Y > cardsPanel.ClientSize.Height - edge)
                delta = Math.Max(4, (boxSelectLastClient.Y - (cardsPanel.ClientSize.Height - edge)) / 2);
            if (delta == 0) return;

            int maxScroll = Math.Max(0, cardsPanel.AutoScrollMinSize.Height - cardsPanel.ClientSize.Height);
            int current = -cardsPanel.AutoScrollPosition.Y;
            int next = Math.Max(0, Math.Min(maxScroll, current + delta));
            if (next == current) return;
            cardsPanel.AutoScrollPosition = new Point(0, next);
            boxSelectCurrentContent = CardsPanelToContent(boxSelectLastClient);
            ApplyCardBoxSelection();
            cardsPanel.Invalidate();
        }

        private void CancelCardBoxSelection()
        {
            if (boxSelectOriginal != null)
            {
                foreach (CardControl card in cards)
                {
                    bool next = boxSelectOriginal.Contains(card);
                    if (card.Selected != next) card.Selected = next;
                }
                UpdateContextButton();
            }
            EndCardBoxSelection();
        }

        private void EndCardBoxSelection()
        {
            boxSelectArmed = false;
            boxSelecting = false;
            boxSelectOriginal = null;
            boxSelectScrollTimer.Stop();
            if (cardsPanel.Capture) cardsPanel.Capture = false;
            cardsPanel.Invalidate();
        }

        // 卡片被点击切换选中后回调：维护选中数、刷新底栏上下文按钮文案。
        internal void ToggleCardSelected(CardControl card, bool selected)
        {
            UpdateContextButton();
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
                cardsPanel.Controls.Add(card);
            }
            int totalH = rows <= 0 ? 0 : (rows - 1) * 112 + 100 + 4;
            cardsPanel.AutoScrollMinSize = new Size(0, Math.Max(0, totalH));
            cardsPanel.ResumeLayout(true);
            cardsPanel.Invalidate();
        }


        private void UpdateRunButton()
        {
            int num = items.Count((VideoItem it) => !it.isImage);
            btnRun.Text = ((num == 0) ? "开始处理" : $"开始处理 {num} 个视频");
            if (items.Any((VideoItem it) => !it.isImage && it.status == "待处理"))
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
                });
            }
            catch (Exception buttonEx)
            {
                Logger.Warn($"按钮状态刷新失败：{buttonEx.Message}");
            }
        }
    }
}
