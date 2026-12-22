// VideoRename, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null
// VideoRename.MainForm
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using VideoRename;

namespace VideoRename
{

    internal partial class MainForm : Form
    {
        // 版本号唯一真相源是 csproj 的 <Version>；这里从程序集读出 major.minor 显示。
        // 之前是硬编码 "v1.5"，csproj 里却是 1.0.0——两边各说各话。
        private static readonly string APP_VERSION = "v" + (typeof(MainForm).Assembly.GetName().Version?.ToString(2) ?? "?");

        // 状态栏版本标识带 exe 构建时间（文件最后修改时间，本地时区）：
        // 版本号长期不变，分不清实机跑的是哪一版构建，排查问题先对这个时间。
        private static readonly string VERSION_TEXT = BuildVersionText();

        private static string BuildVersionText()
        {
            try
            {
                string exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                    return APP_VERSION + " · " +
                        File.GetLastWriteTime(exe).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
            catch
            {
                // 取不到构建时间只显示版本号，不报错。
            }
            return APP_VERSION;
        }

        // 批量/抽帧运行中标志（由 SetRunButtonState 维护）：处理期间挡下"移除/清空卡片"，
        // 否则移除卡片里的 KillAllTracked 会把正在跑的 ffmpeg 全部杀掉。
        private volatile bool batchRunning;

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

        private Button btnExportGif;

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

        public MainForm(List<string> initial)
        {
            base.AutoScaleMode = AutoScaleMode.None;
           config = AppConfig.Load();
            Theme.Dark = config.DarkMode;
            Theme.Apply();
            Text = "淮 · Video Rename";
            base.Size = AdaptSize(880, 640);
            // 最小宽度须容下底栏：左右边距 48 + 模板栏下限 200 + 五按钮 400 + 5 间距 40 = 688，
            // 再窄按钮组就会被挤出窗外截断。
            MinimumSize = new Size(700, 500);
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


        // 滚动条整体隐藏后滚轮是卡片列表主要滚动方式：悬停在卡片区时
        // 把冒泡到窗体的滚轮消息转发给卡片面板（焦点在模板框时也有效）。
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && cardsPanel is SmoothScrollPanel panel) // WM_MOUSEWHEEL
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                if (panel.RectangleToScreen(panel.ClientRectangle).Contains(x, y))
                {
                    panel.ScrollByWheelDelta(delta);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 关闭前隐藏并释放选框填充层，不在屏幕上留残影。
            DisposeBoxSelectionOverlay();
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
            btnRestoreCover.BackColor = Theme.Panel;
            btnRestoreCover.ForeColor = Theme.Text;
            btnRestoreCover.FlatAppearance.BorderColor = Theme.Border;
            btnExportGif.BackColor = Theme.Panel;
            btnExportGif.ForeColor = Theme.Text;
            btnExportGif.FlatAppearance.BorderColor = Theme.Border;
           btnReset.ForeColor = Theme.Text;
            btnReset.Invalidate();
            tplBox.BackColor = Theme.Panel;
            tplBox.ApplyTheme();
            dropZone.Invalidate();
            tplBorder.Invalidate();
            statusLabel.ForeColor = Theme.Dim;
            helpBtn.ForeColor = Theme.Dim;
            sponsorBtn.ForeColor = Theme.Dim;
            versionStatus.ForeColor = Theme.Dimmer;
            bar.BackColor = Theme.BG;
            darkBtn.Invalidate();
            btnMin.Invalidate();
            btnMax.Invalidate();
            btnClose.Invalidate();
            // Flat 按钮悬停/按下色与滚动条随主题刷新
            Theme.ApplyNativeParts(this);
            Theme.StyleToolTip(tt);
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
