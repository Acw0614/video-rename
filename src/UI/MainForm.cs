// VideoRename, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null
// VideoRename.MainForm
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using VideoRename;

namespace VideoRename
{
    // ---------------- 程序入口 ----------------
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h, out Rectangle r);

        [DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr h);

        [STAThread]
        static int Main(string[] args)
        {
            try {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            } catch { try { SetProcessDPIAware(); } catch { } }

            List<string> load = args.Where(a => File.Exists(a) || Directory.Exists(a)).ToList();

            bool autorun = Environment.GetEnvironmentVariable("VR_AUTORUN") == "1";

            if (load.Count > 0 && !autorun) {
                return SilentRunner.Process(load);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using Mutex instanceMutex = new Mutex(true, "VideoRename.SingleInstance.8F4A7C2E-6B9C-4E1B-9E3B-4F5A1B7C9D10", out bool createdNew);
            if (!createdNew)
            {
                foreach (Process existing in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath)))
                {
                    try { if (existing.Id != Environment.ProcessId && existing.MainWindowHandle != IntPtr.Zero) existing.CloseMainWindow(); } catch { }
                }
            }
            Application.Run(new MainForm(load));
            instanceMutex.ReleaseMutex();
            return 0;
        }
    }

    // ---------------- 静默运行（拖拽到图标） ----------------
    static class SilentRunner
    {
        public static int Process(List<string> paths)
        {
            var config = AppConfig.Load();
            var videos = new List<string>();
            var images = new List<string>();

            foreach (string p in paths) {
                if (Directory.Exists(p)) {
                    foreach (string f in Directory.EnumerateFiles(p, "*.*", SearchOption.TopDirectoryOnly)) {
                        string ext = Path.GetExtension(f).ToLower();
                        if (Media.VIDEO_EXT.Contains(ext)) videos.Add(f);
                        else if (Media.IMAGE_EXT.Contains(ext)) images.Add(f);
                    }
                } else {
                    string ext = Path.GetExtension(p).ToLower();
                    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
                    else if (Media.IMAGE_EXT.Contains(ext)) images.Add(p);
                }
            }

            if (videos.Count == 0) return 2;

string cover = null;
            if (images.Count > 0) {
                cover = images[0];
            } else if (config.CoverImage.Length > 0 && File.Exists(config.CoverImage)) {
                cover = config.CoverImage;
            }
            
            int ok = 0, fail = 0;
            for (int i = 0; i < videos.Count; i++) {
                string v = videos[i];
                if (cover != null) {
                    if (!Media.SetCover(v, cover)) { fail++; continue; }
                }
                string skip;
                string newName = Media.BuildNewName(v, config.NameTemplate, out skip);
                if (newName == null) { fail++; continue; }

                string newPath = Path.Combine(Path.GetDirectoryName(v), newName);
                if (newPath == v || File.Exists(newPath)) { fail++; continue; }

                try { File.Move(v, newPath); ok++; } catch { fail++; }
            }
            return ok > 0 ? 0 : 1;
        }
    }

    internal class MainForm : Form
    {
        private const string APP_VERSION = "v1.5";

        private const int WM_NCLBUTTONDOWN = 161;

        private const int HTCAPTION = 2;

        private AppConfig config;

        private Panel header;

        private Panel dropZone;

        private Panel cardsPanel;

        private Panel bar;

        private FadeOverlay overlayTop;

        private FadeOverlay overlayBottom;

        private TextBox tplBox;

        private Panel tplBorder;

        private DotButton btnMin;

        private DotButton btnMax;

        private DotButton btnClose;

        private Button btnContext;

        private Button btnReset;

        private Button btnConfig;

        private Button btnRun;

        private Button btnRestoreCover;

        private Button btnImportFolder;

        private Label statusLabel;

        private Label versionStatus;

        private Label sponsorBtn;

        private Label helpBtn;

        private Label logo;

        private Label sub;

        private DotButton darkBtn;

        private ToolTip tt;

        private static ConcurrentDictionary<string, byte> thumbBusy = new ConcurrentDictionary<string, byte>();

        private List<CardControl> cards = new List<CardControl>();

        private List<VideoItem> items = new List<VideoItem>();

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public MainForm(List<string> initial)
        {
            base.AutoScaleMode = AutoScaleMode.None;
           config = AppConfig.Load();
            Theme.Dark = config.DarkMode;
            Theme.Apply();
            Text = "淮 · Video Rename";
            base.Size = AdaptSize(880, 640);
            MinimumSize = new Size(560, 500);
            base.StartPosition = FormStartPosition.CenterScreen;
            base.FormBorderStyle = FormBorderStyle.None;
            BackColor = Theme.BG;
            Font = new Font("Microsoft YaHei UI", 9f);
            ForeColor = Theme.Text;
            AllowDrop = true;
            BuildUi();
            Relayout();
            if (initial.Count > 0)
            {
                AddFiles(initial);
            }
            if (Environment.GetEnvironmentVariable("VR_AUTORUN") == "1")
            {
                base.Shown += delegate
                {
                    RunAll();
                };
            }
        }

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
            header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = Theme.Panel
            };
            header.MouseDown += TitleBar_MouseDown;
            logo = new Label
            {
                Text = "淮 · Video Rename",
                Size = new Size(300, 34),
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                ForeColor = Theme.Title,
                Location = new Point(24, 15)
            };
            logo.MouseDown += TitleBar_MouseDown;
            sub = new Label
            {
                Text = "批量重命名 · 封面替换 · 画质无损",
                Size = new Size(460, 20),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = Theme.Dim,
                Location = new Point(24, 44)
            };
            sub.MouseDown += TitleBar_MouseDown;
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
            dropZone.MouseDown += delegate
            {
                OpenImportDialog();
            };
            base.Controls.Add(dropZone);
            btnImportFolder = new Button
            {
                Text = "导入文件夹",
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Cursor = Cursors.Hand
            };
            btnImportFolder.FlatAppearance.BorderSize = 0;
            btnImportFolder.FlatAppearance.BorderColor = Theme.Border;
            btnImportFolder.Click += delegate
            {
                OpenFolderImportDialog();
            };
            base.Controls.Add(btnImportFolder);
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
btnConfig = new Button
            {
                Text = "模板",
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Cursor = Cursors.Hand
            };
            btnConfig.FlatAppearance.BorderSize = 0;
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
            btnContext.FlatAppearance.BorderSize = 0;
            btnContext.FlatAppearance.BorderColor = Theme.Border;
            btnContext.Click += delegate
            {
                ClearCardList();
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
            tplBox = new TextBox
            {
                Text = config.NameTemplate,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 10f)
            };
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
                Text = "删除封面",
               FlatStyle = FlatStyle.Flat,
               BackColor = Theme.Panel,
                ForeColor = Theme.Text,
               Font = new Font("Microsoft YaHei UI", 9f),
               Cursor = Cursors.Hand
           };
           btnRestoreCover.FlatAppearance.BorderSize = 0;
            btnRestoreCover.FlatAppearance.BorderColor = Theme.Border;
            btnRestoreCover.Click += delegate
            {
                RestoreAllCovers();
            };
            base.Controls.Add(btnRestoreCover);

            btnReset = new Button
            {
                Text = "默认",
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Cursor = Cursors.Hand
            };
            btnReset.FlatAppearance.BorderSize = 0;
            btnReset.FlatAppearance.BorderColor = Theme.Border;
            btnReset.Click += delegate
            {
                tplBox.Text = "[{size}-{resolution}-{duration}]";
            };
            tplBorder.Controls.Add(btnReset);
            InitContextButton();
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
            sponsorBtn.Click += delegate
            {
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
            helpBtn.Click += delegate
            {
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
                Text = APP_VERSION,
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
            tt = new ToolTip();
            tt.SetToolTip(btnRun, "开始处理：重命名所有视频并写入封面");
            tt.SetToolTip(btnImportFolder, "导入文件夹中的全部视频");
             tt.SetToolTip(btnRestoreCover, "删除封面：提取首帧作为封面并清除旧封面");
            tt.SetToolTip(darkBtn, "切换夜间模式");
            tt.SetToolTip(btnContext, "清空视频列表");
            tt.SetToolTip(btnConfig, "打开模板设置：自定义封面与重命名模板（拖视频到程序图标上即按此配置处理）");
            tt.SetToolTip(tplBox, "自定义命名模板（仅作用于窗口内视频列表，点右侧开关生效）：\n{name} 原名 {ext} 扩展名 {size} 大小 {resolution} 分辨率 {duration} 时长\n含 {name} 时整体重命名，否则作为后缀加在原名后");
            tt.SetToolTip(btnReset, "恢复默认模板");
            tt.SetToolTip(helpBtn, "打开使用教程");
            tt.SetToolTip(sponsorBtn, "支持开发者");
            tt.SetToolTip(dropZone, "拖入视频、文件夹或封面图片，或点击此处选择视频文件，或点击右侧按钮导入文件夹");
            tt.SetToolTip(btnMin, "最小化");
            tt.SetToolTip(btnMax, "最大化 / 还原");
            tt.SetToolTip(btnClose, "关闭");
            base.Resize += delegate
            {
                Relayout();
                LayoutCards();
            };
        }

        private void Relayout()
        {
            int w = base.ClientSize.Width;
            int h = base.ClientSize.Height;

            btnMin.SetBounds(w - 96, 14, 20, 20);
            btnMax.SetBounds(w - 68, 14, 20, 20);
            btnClose.SetBounds(w - 40, 14, 20, 20);
            darkBtn.SetBounds(w - 124, 14, 20, 20);

            dropZone.SetBounds(24, 96, w - 48, 50);

            int cardsTop = 158;
            int bottomAreaHeight = 88;
            cardsPanel.SetBounds(24, cardsTop, w - 48, h - cardsTop - bottomAreaHeight);
            overlayTop.SetBounds(24, cardsTop, w - 48, 36);
            overlayBottom.SetBounds(24, h - bottomAreaHeight - 36, w - 48, 36);

            int btnRowY = h - bottomAreaHeight + 12;
            
           const int btnGap = 10;
           const int rightMargin = 24;
           const int btnConfigWidth = 68;
            const int btnContextWidth = 60;
            const int btnRestoreWidth = 96;
            const int btnRunWidth = 128;

            btnConfig.SetBounds(24, btnRowY, btnConfigWidth, 36);
            int tplBorderLeft = 24;
            int btnRestoreLeft = tplBorderLeft + Math.Max(160, w - 48 - btnConfigWidth - btnGap - btnRestoreWidth - btnContextWidth - btnGap - btnRunWidth - btnGap) + btnGap;
            int btnClearLeft = btnRestoreLeft + btnRestoreWidth + btnGap;
            int tplBorderWidth = btnRestoreLeft - tplBorderLeft - btnGap;

           tplBorder.SetBounds(tplBorderLeft, btnRowY, tplBorderWidth, 36);
           tplBox.SetBounds(4, 5, tplBorderWidth - 64, 20);
           btnReset.SetBounds(tplBorderWidth - 64, 2, 60, 32);

           btnRestoreCover.SetBounds(btnRestoreLeft, btnRowY, btnRestoreWidth, 36);
           btnContext.SetBounds(btnClearLeft, btnRowY, btnContextWidth, 36);

           btnRun.SetBounds(w - rightMargin - btnRunWidth, btnRowY, btnRunWidth, 36);

            int barW = bar.Width > 0 ? bar.Width : w;
            versionStatus.Location = new Point(barW - versionStatus.PreferredWidth - 24, 3);
        }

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

        private void OpenFolderImportDialog()
        {
            using FileOrFolderPicker fileOrFolderPicker = new FileOrFolderPicker();
            if (fileOrFolderPicker.ShowFolderDialog(base.Handle) && fileOrFolderPicker.Paths.Count > 0)
            {
                int count = items.Count;
                AddFiles(fileOrFolderPicker.Paths);
                int num = items.Count - count;
                SetStatus((num > 0) ? $"已添加 {num} 个文件，点开始处理执行" : "所选内容中没有可处理的视频或图片", (num > 0) ? Theme.Text : Theme.Err);
            }
        }

        private void TitleBar_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(base.Handle, 161, (IntPtr)2, IntPtr.Zero);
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
            PlayEntrance();
            foreach (CardControl card in cards)
            {
                if (!card.ThumbStarted)
                {
                    card.ThumbStarted = true;
                    StartThumb(card.Item, card);
                }
            }
        }

        private void PlayEntrance()
        {
            // Skip entrance animation when many cards: staggered delays create blank-row gaps during scroll
            if (cards.Count > 20) return;
            int num = 0;
            foreach (CardControl card in cards)
            {
                if (!card.AnimPlayed)
                {
                    card.PlayEntrance(card.Top + 14, card.Top, num * 60);
                    num++;
                }
            }
        }

        private void StartThumb(VideoItem item, CardControl card, bool force = false)
        {
            if (item.isImage)
            {
                try
                {
                    card.SetThumb(Image.FromFile(item.path));
                    return;
                }
                catch
                {
                    return;
                }
            }
            string ffmpeg = FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                return;
            }
            string text = Path.Combine(Path.GetTempPath(), "video-rename-thumbs");
            try
            {
                Directory.CreateDirectory(text);
            }
            catch
            {
            }
            string text2 = item.path.Replace(':', '_').Replace('\\', '_').Replace('/', '_')
                .Replace(' ', '_');
            string tmp = Path.Combine(text, text2 + "-" + new FileInfo(item.path).Length + ".jpg");
            if (force)
            {
                try
                {
                    File.Delete(tmp);
                }
                catch
                {
                }
            }
            if (File.Exists(tmp))
            {
                try
                {
                    card.SetThumb(Image.FromFile(tmp));
                    return;
                }
                catch
                {
                }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!thumbBusy.TryAdd(tmp, 0))
                {
                    return;
                }
                try
                {
                    string text3 = FindTool("ffprobe.exe");
                    int num = ((text3 != null) ? Media.FindCoverStreamIndex(text3, item.path) : (-1));
                    ProcessStartInfo startInfo = new ProcessStartInfo(arguments: (num < 0) ? $"-y -ss 0.8 -i \"{item.path}\" -frames:v 1 -vf \"scale=240:-2\" -q:v 5 \"{tmp}\"" : $"-y -i \"{item.path}\" -map 0:{num} -frames:v 1 -vf \"scale=240:-2\" -q:v 5 \"{tmp}\"", fileName: ffmpeg)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process process = Process.Start(startInfo))
                    {
                        process.WaitForExit(8000);
                    }
                    if (File.Exists(tmp))
                    {
                        Image img = Image.FromFile(tmp);
                        if (card.IsHandleCreated)
                        {
                            card.BeginInvoke((Action)delegate
                            {
                                card.SetThumb(img);
                            });
                        }
                        else
                        {
                            card.SetThumb(img);
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    thumbBusy.TryRemove(tmp, out var _);
                }
            });
        }

        private void Cards_Scroll(object sender, ScrollEventArgs e)
        {
            int num = cardsPanel.VerticalScroll.Maximum - cardsPanel.ClientSize.Height + 1;
            if (num < 0)
            {
                num = 0;
            }
            int value = cardsPanel.VerticalScroll.Value;
            overlayTop.Level = ((num <= 0) ? 0f : Math.Min(1f, (float)value / 45f));
            overlayBottom.Level = ((num <= 0) ? 0f : Math.Min(1f, (float)(num - value) / 45f));
            cardsPanel.Invalidate();
        }

        public void RemoveCard(CardControl card)
        {
            items.Remove(card.Item);
            cards.Remove(card);
            cardsPanel.Controls.Remove(card);
            LayoutCards();
            UpdateRunButton();
        }

        private void ClearCardList()
        {
            cardsPanel.SuspendLayout();
            cardsPanel.Controls.Clear();
            foreach (CardControl card in cards)
                card.StopEntranceAnimation();
            cards.Clear();
            items.Clear();
            cardsPanel.ResumeLayout(true);
            LayoutCards();
            UpdateRunButton();
            SetStatus("已清空视频列表", Theme.Gold);
        }

       private void LayoutCards()
       {
           cardsPanel.SuspendLayout();
           cardsPanel.Controls.Clear();
            // Stop all entrance animations to prevent timer ticks from fighting with layout
            foreach (CardControl card in cards)
                card.StopEntranceAnimation();
            int cardWidth = Math.Min(cardsPanel.ClientSize.Width - 4, 820);
            int x = Math.Max(0, (cardsPanel.ClientSize.Width - cardWidth) / 2);
            int y = 0;
            foreach (CardControl card in cards)
            {
                card.SetBounds(x, y, cardWidth, 100);
                y += 112;
                cardsPanel.Controls.Add(card);
            }
            cardsPanel.AutoScrollMinSize = new Size(0, Math.Max(0, y + 4));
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

        private void SetStatus(string msg, Color c)
        {
            statusLabel.Text = msg;
            statusLabel.ForeColor = c;
        }

        private void ToggleTheme()
        {
            Theme.Toggle();
            ApplyTheme();
            config.DarkMode = Theme.Dark;
            config.Save();
            SetStatus(Theme.Dark ? "夜间模式" : "日间模式", Theme.Gold);
        }

        private void ApplyTheme()
        {
            BackColor = Theme.BG;
            ForeColor = Theme.Text;
            header.BackColor = Theme.Panel;
            dropZone.BackColor = Theme.Drop;
            cardsPanel.BackColor = Theme.BG;
            logo.ForeColor = Theme.Title;
            sub.ForeColor = Theme.Dim;
            btnContext.BackColor = Theme.Panel;
            btnContext.ForeColor = Theme.Text;
            btnContext.FlatAppearance.BorderColor = Theme.Border;
            btnConfig.BackColor = Theme.Panel;
            btnConfig.ForeColor = Theme.Text;
            btnConfig.FlatAppearance.BorderColor = Theme.Border;
           btnImportFolder.BackColor = Theme.Panel;
           btnImportFolder.ForeColor = Theme.Text;
           btnImportFolder.FlatAppearance.BorderColor = Theme.Border;
            btnRestoreCover.BackColor = Theme.Panel;
            btnRestoreCover.ForeColor = Theme.Text;
            btnRestoreCover.FlatAppearance.BorderColor = Theme.Border;
           btnReset.ForeColor = Theme.Text;
            btnReset.BackColor = Theme.Panel;
            btnReset.FlatAppearance.BorderColor = Theme.Border;
            tplBox.BackColor = Theme.Panel;
            tplBox.ForeColor = Theme.Text;
            dropZone.Invalidate();
            tplBorder.Invalidate();
            statusLabel.ForeColor = Theme.Dim;
            helpBtn.ForeColor = Theme.Dim;
            sponsorBtn.ForeColor = Theme.Dim;
            bar.BackColor = Theme.BG;
            darkBtn.Invalidate();
            foreach (CardControl card in cards)
            {
                card.ApplyTheme();
            }
            overlayTop.Invalidate();
            overlayBottom.Invalidate();
            btnRun.BackColor = Theme.Panel;
            btnRun.ForeColor = Theme.Text;
            btnRun.FlatAppearance.BorderColor = Theme.Border;
            btnRun.Invalidate();
            tplBorder.BackColor = Theme.Panel;
            Invalidate();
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
                dropZone.BackColor = Color.FromArgb(255, 252, 249, 243);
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

        private void RunAll()
        {
            List<VideoItem> videos = items.Where((VideoItem it) => !it.isImage).ToList();
            if (videos.Count == 0)
            {
                SetStatus("没有视频文件", Theme.Err);
                return;
            }
            List<string> images = (from it in items
                where it.isImage
                select it.path).ToList();
            bool coverMode = images.Count > 0;
            SaveConfig();
            SetRunButtonState(running: true);
            SetStatus(coverMode ? "正在替换封面并重命名…" : "正在重命名…", Theme.Text);
            Thread thread = new Thread((ThreadStart)delegate
            {
                int num = 0;
                int num2 = 0;
                for (int i = 0; i < videos.Count; i++)
                {
                    VideoItem v = videos[i];
                    string text = "";
                    if (coverMode)
                    {
                        string text2 = ((images.Count == 1) ? images[0] : ((images.Count == videos.Count) ? images[i] : null));
                        if (text2 == null)
                        {
                            UpdateStatus(v, "封面：图片数量需为1或等于视频数", Theme.Err);
                            num2++;
                            continue;
                        }
                        if (!Media.SetCover(v.path, text2))
                        {
                            UpdateStatus(v, "封面替换失败，跳过重命名", Theme.Err);
                            num2++;
                            continue;
                        }
                        text = "封面已更新";
                    }
                    RenameResult renameResult = RenameOne(v.path);
                    if (renameResult.ok)
                    {
                        num++;
                        string msg = ((text.Length > 0) ? $"{text} → 已重命名" : "已重命名");
                        UpdateStatus(v, msg, Theme.Ok);
                        v.path = renameResult.newPath;
                        v.name = Path.GetFileName(renameResult.newPath);
                        bool withCover = coverMode;
                        try
                        {
                            BeginInvoke((Action)delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        card.RefreshMeta();
                                        if (withCover)
                                        {
                                            StartThumb(v, card, force: true);
                                        }
                                    }
                                }
                            });
                        }
                        catch
                        {
                        }
                    }
                    else
                    {
                        num2++;
                        UpdateStatus(v, string.Format("{0} → {1}", (text.Length > 0) ? (text + "，但") : "", renameResult.msg), Theme.Err);
                    }
                }
                SetRunButtonState(running: false);
                SetStatus($"完成：成功 {num}，失败 {num2}", (num2 == 0) ? Theme.Ok : Theme.Err);
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void RestoreAllCovers()
        {
            List<VideoItem> videos = items.Where((VideoItem it) => !it.isImage).ToList();
            if (videos.Count == 0)
            {
                SetStatus("没有视频文件", Theme.Err);
                return;
            }

            string ffmpeg = FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                SetStatus("未找到 ffmpeg.exe，无法提取首帧封面", Theme.Err);
                return;
            }

            SetRunButtonState(running: true);
            SetStatus("正在删除所有视频封面…", Theme.Text);

            Thread thread = new Thread((ThreadStart)delegate
            {
                int ok = 0, fail = 0;
                for (int i = 0; i < videos.Count; i++)
                {
                    VideoItem v = videos[i];
                    try
                    {
                        string frameErr;
                        string tmpFrame = ExtractFrame(v.path, 0.5, out frameErr);

                        if (tmpFrame == null)
                        {
                            fail++;
                            UpdateStatus(v, "提取首帧失败: " + frameErr, Theme.Err);
                            continue;
                        }

                    bool success = Media.SetCover(v.path, tmpFrame);

                        try { File.Delete(tmpFrame); } catch { }

                        if (success)
                        {
                            ok++;
                            UpdateStatus(v, "首帧封面已设置", Theme.Ok);
                            BeginInvoke((Action)delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        StartThumb(v, card, force: true);
                                    }
                                }
                            });
                        }
                        else
                        {
                            fail++;
                            UpdateStatus(v, "封面写入失败", Theme.Err);
                        }
                    }
                    catch (Exception ex)
                    {
                        fail++;
                        UpdateStatus(v, "失败: " + ex.Message, Theme.Err);
                    }
                }
                SetRunButtonState(running: false);
                SetStatus($"完成：成功 {ok}，失败 {fail}", (fail == 0) ? Theme.Ok : Theme.Err);
            });
            thread.IsBackground = true;
            thread.Start();
        }

        public void RestoreSingleCover(VideoItem v, CardControl card)
        {
            string ffmpeg = FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                SetStatus("未找到 ffmpeg.exe，无法删除封面", Theme.Err);
                return;
            }

            Thread thread = new Thread((ThreadStart)delegate
            {
                try
                {
                    string ffprobe = FindTool("ffprobe.exe");
                    int coverIdx = -1;
                    if (ffprobe != null)
                    {
                        coverIdx = Media.FindCoverStreamIndex(ffprobe, v.path);
                    }

                    if (coverIdx < 0)
                    {
                        UpdateStatus(v, "无内嵌封面可恢复", Theme.Dim);
                        return;
                    }

                    string tmp = v.path + ".tmp_restore.mp4";
                    string args = string.Format("-y -i \"{0}\" -map 0 -c copy -disposition:{1} attached_pic \"{2}\"", v.path, coverIdx, tmp);
                    ProcessStartInfo psi = new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true };
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit();
                    }

                    if (File.Exists(tmp))
                    {
                        File.Delete(v.path);
                        File.Move(tmp, v.path);
                        UpdateStatus(v, "原始封面已恢复", Theme.Ok);
                        BeginInvoke((Action)delegate
                        {
                            StartThumb(v, card, force: true);
                        });
                    }
                    else
                    {
                        UpdateStatus(v, "恢复失败", Theme.Err);
                    }
                }
                catch (Exception ex)
                {
                    UpdateStatus(v, "恢复失败: " + ex.Message, Theme.Err);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void UpdateStatus(VideoItem v, string msg, Color c)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    v.status = msg;
                    v.statusColor = c;
                    foreach (CardControl card in cards)
                    {
                        if (card.Item == v)
                        {
                            card.RefreshMeta(); card.Refresh();
                        }
                    }
                });
            }
            catch
            {
            }
        }

        private void SetRunButtonState(bool running, string text = "开始处理")
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    btnRun.Enabled = !running;
                    btnRun.Text = (running ? "处理中..." : text);
                });
            }
            catch
            {
            }
        }

        private void SaveConfig()
        {
            config.NameTemplate = tplBox.Text.Trim();
            config.Save();
        }

public void OpenFramePicker(VideoItem v)
        {
            if (FindTool("ffmpeg.exe") == null)
            {
                MessageBox.Show("选帧封面需要 ffmpeg.exe（请放到本程序同目录）", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return;
            }
            string text = FindTool("ffprobe.exe");
            double totalSeconds = 0.0;
            if (text != null)
            {
                double? num = Media.ReadDurationSeconds(text, v.path);
                if (num.HasValue)
                {
                    totalSeconds = num.Value;
                }
            }
            string ffmpeg = FindTool("ffmpeg.exe");
            using FramePickForm framePickForm = new FramePickForm(v.name, totalSeconds, v.path, ffmpeg);
            if (framePickForm.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            double sec = framePickForm.Seconds;

            // Fast path: use preview frame bytes directly (no extra ffmpeg)
            if (framePickForm.PickedFrameBytes != null && framePickForm.PickedFrameBytes.Length > 0)
            {
                Thread.Sleep(150); // brief buffer for preview ffmpeg process exit
                string tmpLow = SaveTempJpeg(framePickForm.PickedFrameBytes);
                bool ok = Media.SetCover(v.path, tmpLow);
                try { File.Delete(tmpLow); } catch { }
                if (ok)
                {
                    UpdateStatus(v, "帧封面已更新(预览质量)", Theme.Ok);
                    SetRunButtonState(running: false);
                    SetStatus("帧封面已更新", Theme.Ok);
                    
                    // Background: extract high-quality frame and replace cover silently
                    _ = Task.Run(async () => {
                        try {
                            byte[] hi = await framePickForm.ExtractHighQualityFrameAsync(sec);
                            if (hi != null && hi.Length > 0) {
                                string tmpHi = SaveTempJpeg(hi);
                                Media.SetCover(v.path, tmpHi);
                                try { File.Delete(tmpHi); } catch { }
                                BeginInvoke(() => {
                                    foreach (var card in cards)
                                        if (card.Item == v) { StartThumb(v, card, force: true); break; }
                                });
                            }
                        } catch { /* silent fallback */ }
                    });
                    return;
                }
                // Fast path failed: show error with Media.LastError (contains full exception detail)
                SetRunButtonState(running: false);
                SetStatus("帧封面写入失败: " + Media.LastError, Theme.Err);
                return;
            }

            // Fallback: old path with ExtractFrame (should rarely happen)
            SetRunButtonState(running: true);
            SetStatus($"正在从「{v.name}」提取帧…", Theme.Text);
            Thread thread = new Thread((ThreadStart)delegate
            {
                string text2 = ExtractFrame(v.path, sec, out var err);
                if (text2 == null)
                {
                    SetRunButtonState(running: false);
                    SetStatus($"取帧失败: {err}", Theme.Err);
                }
                else
                {
                    bool flag = false;
                    try
                    {
                        flag = Media.SetCover(v.path, text2);
                    }
                    finally
                    {
                        try
                        {
                            File.Delete(text2);
                        }
                        catch
                        {
                        }
                    }
                    if (flag)
                    {
                        UpdateStatus(v, "帧封面已更新", Theme.Ok);
                        SetRunButtonState(running: false);
                        SetStatus("帧封面已更新", Theme.Ok);
                        try
                        {
                            BeginInvoke((Action)delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        StartThumb(v, card, force: true);
                                    }
                                }
                            });
                            return;
                        }
                        catch
                        {
                            return;
                        }
                    }
                    SetRunButtonState(running: false);
                    SetStatus("帧封面写入失败: " + Media.LastError, Theme.Err);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private string ExtractFrame(string video, double sec, out string err)
        {
            err = null;
            string text = FindTool("ffmpeg.exe");
            if (text == null)
            {
                err = "未找到 ffmpeg.exe";
                return null;
            }
            string text2 = Path.Combine(Path.GetTempPath(), $"vframe_{Process.GetCurrentProcess().Id}_{Environment.TickCount}.jpg");
            string arg = sec.ToString("0.###", CultureInfo.InvariantCulture);
            string arguments = $"-y -ss {arg} -i \"{video}\" -frames:v 1 -q:v 2 \"{text2}\"";
            try
            {
                ProcessStartInfo processStartInfo = new ProcessStartInfo(text, arguments);
                processStartInfo.UseShellExecute = false;
                processStartInfo.CreateNoWindow = true;
                processStartInfo.RedirectStandardOutput = true;
                processStartInfo.RedirectStandardError = true;
                ProcessStartInfo startInfo = processStartInfo;
                using (Process process = Process.Start(startInfo))
                {
                    process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    if (process.ExitCode != 0 || !File.Exists(text2))
                    {
                        err = "提取失败";
                        try
                        {
                            File.Delete(text2);
                        }
                        catch
                        {
                        }
                        return null;
                    }
                }
                return text2;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                try
                {
                    File.Delete(text2);
                }
                catch
                {
                }
                return null;
            }
        }

        private static string SaveTempJpeg(byte[] jpeg)
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"vc_cover_{Guid.NewGuid():N}.jpg");
            File.WriteAllBytes(tmp, jpeg);
            return tmp;
        }

        private string FindTool(string name)
        {
            return Media.FindTool(name);
        }

        private RenameResult RenameOne(string file)
        {
            RenameResult renameResult = new RenameResult();
            try
            {
                string template = tplBox.Text.Trim();
                string text = Media.BuildNewName(file, template, out var skipMsg);
                if (text == null)
                {
                    renameResult.ok = false;
                    renameResult.msg = skipMsg;
                    return renameResult;
                }
                string text2 = Path.Combine(Path.GetDirectoryName(file), text);
                if (text2 == file)
                {
                    renameResult.ok = false;
                    renameResult.msg = "名称未变化";
                    return renameResult;
                }
                if (File.Exists(text2))
                {
                    renameResult.ok = false;
                    renameResult.msg = "目标已存在，跳过";
                    return renameResult;
                }
                File.Move(file, text2);
                renameResult.ok = true;
                renameResult.msg = $"→ {text}";
                renameResult.newPath = text2;
                return renameResult;
            }
            catch (Exception ex)
            {
                renameResult.ok = false;
                renameResult.msg = $"失败: {ex.Message}";
                return renameResult;
            }
        }

        private bool ContextMenuInstalled()
        {
            try
            {
                return Registry.CurrentUser.OpenSubKey("Software\\Classes\\Directory\\shell\\VideoRename") != null;
            }
            catch
            {
                return false;
            }
        }

        private void InitContextButton()
        {
        }

        private void ToggleContextMenu()
        {
            bool flag = ContextMenuInstalled();
            SetupContextMenu(!flag);
            InitContextButton();
        }

        private void SetupContextMenu(bool install)
        {
            string executablePath = Application.ExecutablePath;
            string text = Path.Combine(Path.GetDirectoryName(executablePath), "icon.ico");
            string[] array = new string[3] { "HKCU\\Software\\Classes\\Directory\\shell\\VideoRename", "HKCU\\Software\\Classes\\Directory\\Background\\shell\\VideoRename", "HKCU\\Software\\Classes\\SystemFileAssociations\\video\\shell\\VideoRename" };
            try
            {
                if (install)
                {
                    string[] array2 = array;
                    foreach (string text2 in array2)
                    {
                        Run("reg.exe", $"add \"{text2}\" /ve /d \"淮·视频重命名\" /f");
                        if (File.Exists(text))
                        {
                            Run("reg.exe", $"add \"{text2}\" /v Icon /d \"{text}\" /f");
                        }
                        string arg = (text2.Contains("Background") ? "%V" : "%1");
                        Run("reg.exe", $"add \"{text2}\\command\" /ve /d \"\\\"{executablePath}\\\" {arg}\" /f");
                    }
                    MessageBox.Show("右键菜单安装完成：文件夹 / 文件夹空白处 / 视频文件", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                }
                else
                {
                    string[] array3 = array;
                    foreach (string arg2 in array3)
                    {
                        Run("reg.exe", $"delete \"{arg2}\" /f", ignoreErrors: true);
                    }
                    MessageBox.Show("右键菜单已卸载", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"操作失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
        }

        private void Run(string exe, string args, bool ignoreErrors = false)
        {
            ProcessStartInfo processStartInfo = new ProcessStartInfo(exe, args);
            processStartInfo.UseShellExecute = false;
            processStartInfo.CreateNoWindow = true;
            ProcessStartInfo startInfo = processStartInfo;
            using Process process = Process.Start(startInfo);
            process.WaitForExit();
        }

        private void ShowSponsor()
        {
            using SponsorForm sponsorForm = new SponsorForm();
            sponsorForm.ShowDialog(this);
        }

        private void ShowHelp()
        {
            using HelpForm helpForm = new HelpForm();
            helpForm.ShowDialog(this);
        }

        private void ShowConfig()
        {
            using ConfigForm configForm = new ConfigForm(config.NameTemplate, config.CoverImage, ToggleContextMenu);
            if (configForm.ShowDialog(this) == DialogResult.OK)
            {
config.NameTemplate = configForm.NameTemplate;
            config.CoverImage = configForm.CoverImage;
                config.Save();
                tplBox.Text = config.NameTemplate;
                SetStatus("配置已保存：拖视频到程序图标即可按此处理", Theme.Ok);
            }
        }

        private string formatSize(long bytes)
        {
            return Media.FormatSize(bytes);
        }

        private string FormatDur(double sec)
        {
            return Media.FormatDur(sec);
        }

        private string SimplifyRes(int w, int h)
        {
            return Media.SimplifyRes(w, h);
        }
    }
}
