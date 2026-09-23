using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{

    public class HelpForm : Form
    {
        public HelpForm()
        {
            Text = "使用帮助";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(720, 600);
            MinimumSize = new Size(720, 600);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(16),
                BackColor = Theme.Panel
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));

            var pnl = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(8, 4, 16, 4) };

            var sections = new[]
            {
                new { Title = "基本操作", Body = "1. 拖入视频文件或文件夹到导入窗口\n2. 如需封面，可拖入一张图片或为每个视频选帧\n3. 底部模板栏可自定义命名格式，点\"字段\"按钮插入命名内容\n4. 点\"开始处理\"重命名所有视频" },
                new { Title = "选帧封面", Body = "- 视频卡片点击\"选帧封面\"打开选帧窗口\n- 拖动滑轨或输入时间定位帧，实时预览\n- 点击预览图可用默认播放器播放视频\n- 按确定写入封面，按 Esc 退出\n- 键盘操作见下方\"快捷键\"" },
                new { Title = "删除封面", Body = "- 底部\"删除封面\"按钮：为所有视频提取首帧作为封面\n- 同时清除旧的封面流，解决封面不一致问题" },
                new { Title = "命名字段", Body = "大小        文件大小（如 12.3MB）\n清晰度 P    清晰度 P（如 1080p、1440p）\n清晰度等级  清晰度等级（如 FHD、QHD、4K）\n时长        时长（如 1h2m3s）\n年月日      年月日（如 20260913）\n\n默认格式：【大小 - 清晰度 P-时长】\n例如：【1.1GB-1440p-5m12s】" },
                new { Title = "右键菜单", Body = "点\"右键菜单\"按钮将视频重命名加入文件夹/视频右键菜单\n在文件夹/视频上右键即可批量处理" },
                new { Title = "工具依赖", Body = "- ffprobe.exe：读取视频信息（分辨率、时长、内嵌封面）\n- ffmpeg.exe：提取帧、写入封面\n请将工具放在程序同目录下" },
                new { Title = "快捷键", Body = "Esc - 关闭对话框/取消\nEnter - 确认\n\n滑轨（时间框外）:\n←/→ - 步进5秒\n↑/↓ - 步进0.1秒\n\n时间输入栏（时间框内）:\n←/→ - 切换时/分/秒/毫秒段\n↑/↓ - 当前段 ±1\nCtrl+↑/↓ - 当前段大步（毫秒 ±100，秒 ±10，分 ±10，时 ±10）\n数字键 - 直接输入当前段" },
                new { Title = "常见问题", Body = "Q: 封面写入失败？\nA: 请关闭播放器或预览窗格后重试，确保 ffmpeg.exe 在程序目录下\n\nQ: 封面显示不对？\nA: 用\"删除封面\"重新处理，会清除旧封面流" }
            };

            int y = 8;
            var titleFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            var bodyFont = new Font("Microsoft YaHei UI", 9.5f);
            var titleColor = Theme.Accent;
            var bodyColor = Theme.Text;

            foreach (var sec in sections)
            {
                var lblTitle = new Label
                {
                    Text = sec.Title,
                    Font = titleFont,
                    ForeColor = titleColor,
                    Location = new Point(0, y),
                    AutoSize = true,
                    BackColor = Theme.Panel
                };
                pnl.Controls.Add(lblTitle);
                y += lblTitle.PreferredHeight + 2;

                var lblBody = new Label
                {
                    Text = sec.Body,
                    Font = bodyFont,
                    ForeColor = bodyColor,
                    Location = new Point(16, y),
                    AutoSize = true,
                    BackColor = Theme.Panel
                };
                pnl.Controls.Add(lblBody);
                y += lblBody.PreferredHeight + 14;
            }

            layout.Controls.Add(pnl, 0, 0);
            var btnClose = new Button
            {
                Text = "关闭",
                DialogResult = DialogResult.OK,
                Width = 80,
                Height = 32,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Accent,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnClose.FlatAppearance.BorderColor = Theme.Accent;
            var btnPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
            btnPanel.Controls.Add(btnClose);
            btnClose.Location = new Point(btnPanel.Width - 90, 8);
            btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            layout.Controls.Add(btnPanel, 0, 1);
            Controls.Add(layout);
            AcceptButton = btnClose;
        }
    }
}


