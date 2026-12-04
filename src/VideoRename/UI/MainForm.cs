// VideoRename, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null
// VideoRename.MainForm
using System;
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

    internal partial class MainForm : Form
    {
        // 版本号唯一真相源是 csproj 的 <Version>；这里从程序集读出 major.minor 显示。
        // 之前是硬编码 "v1.5"，csproj 里却是 1.0.0——两边各说各话。
        private static readonly string APP_VERSION = "v" + (typeof(MainForm).Assembly.GetName().Version?.ToString(2) ?? "?");

        // 批量/抽帧运行中标志（由 SetRunButtonState 维护）：处理期间挡下"移除/清空卡片"，
        // 否则 RemoveCard 里的 KillAllTracked 会把正在跑的 ffmpeg 全部杀掉。
        private volatile bool batchRunning;

        private const int WM_NCLBUTTONDOWN = 161;

        private const int HTCAPTION = 2;

        private AppConfig config;

        private Panel header;

        private Panel dropZone;

        private Panel cardsPanel;

        private Panel bar;

        private FadeOverlay overlayTop;

        private FadeOverlay overlayBottom;

        private TemplateEditor tplBox;

        private Panel tplBorder;

        private DotButton btnMin;

        private DotButton btnMax;

        private DotButton btnClose;

        private Button btnContext;

        private GhostButton btnReset;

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
            WindowPlacement.Apply(config, this);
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


        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            WindowPlacement.Capture(config, this);
            config.Save();
            ProcessTracker.KillAllTracked();
            base.OnFormClosing(e);
        }


        internal void SetStatus(string msg, Color c)
        {
            UiThread.InvokeAsync(this, delegate
            {
                statusLabel.Text = msg;
                statusLabel.ForeColor = c;
            });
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
            btnReset.Invalidate();
            tplBox.BackColor = Theme.Panel;
            tplBox.ApplyTheme();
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


        private void SaveConfig()
        {
            // 主页命名栏只存 ListTemplate；设置页的 NameTemplate（右键/拖图标批量用）不被这里牵动
            config.ListTemplate = tplBox.Template;
            config.Save();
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


        private void ToggleContextMenu()
        {
            ContextMenus.Toggle();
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
                // 设置页模板只管右键/拖图标批量，不再回写主页命名栏（两套模板独立）
                SetStatus("配置已保存：拖视频到程序图标即可按此处理", Theme.Ok);
            }
        }
    }
}
