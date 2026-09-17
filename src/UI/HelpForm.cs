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
            Size = new Size(760, 640);
            MinimumSize = new Size(760, 640);

            var txt = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                BackColor = Color.White,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Text = "视频重命名工具 - 使用帮助\n\n" +
                    "[基本操作]\n" +
                    "1. 拖入视频文件或文件夹到导入窗口\n" +
                    "2. 如需封面，可拖入一张图片或为每个视频选帧\n" +
                    "3. 底部模板栏可自定义命名格式，点\"字段\"插入命名内容\n" +
                    "4. 点\"开始处理\"重命名所有视频\n\n" +
                    "[选帧封面]\n" +
                    "- 视频卡片右键 -> \"选帧封面\"打开选帧窗口\n" +
                    "- 拖动滑轨或输入时间定位帧，实时预览\n" +
                    "- 键盘 ←/→ 步进，点击滑轨空白处跳转\n" +
                    "- 点击预览图可用默认播放器播放视频\n" +
                    "- 按确定写入封面，按 Esc 退出\n\n" +
                   "[删除封面]\n" +
                   "- 底部\"删除封面\"按钮：为所有视频提取首帧作为封面\n" +
                   "- 同时清除旧的封面流，解决封面不一致问题\n\n" +
                    "[命名字段]\n" +
                    "原名     原文件名（不含扩展名）\n" +
                    "扩展名   扩展名\n" +
                    "大小     文件大小（如 12.3MB）\n" +
                    "清晰度P  清晰度P（如 1080p、1440p）\n" +
                    "清晰度等级 清晰度等级（如 FHD、QHD、4K）\n" +
                    "时长     时长（如 1h2m3s）\n" +
                    "年月日   年月日（如 20260913）\n\n" +
                    "包含\"原名\"时以模板为主名，不包含时以原名为前缀\n\n" +
                    "[右键菜单]\n" +
                    "点\"右键菜单\"按钮将视频重命名加入文件夹/视频右键菜单\n" +
                    "在文件夹/视频上右键即可批量处理\n\n" +
                    "[工具依赖]\n" +
                    "- ffprobe.exe：读取视频信息（分辨率、时长、内嵌封面）\n" +
                    "- ffmpeg.exe：提取帧、写入封面\n" +
                    "请将工具放在程序同目录下\n\n" +
                    "[快捷键]\n" +
                    "Esc - 关闭对话框/取消\n" +
                    "Enter - 确认\n\n" +
                    "[常见问题]\n" +
                    "Q: 为什么封面写入失败？\n" +
                    "A: 请关闭播放器或预览窗格后重试，确保 ffmpeg.exe 在程序目录下\n\n" +
                    "Q: 百度相册封面显示不对？\n" +
                    "A: 用\"删除封面\"重新处理，会清除旧封面流\n\n" +
                    "Q: 命名后找不到文件？\n" +
                    "A: 检查模板是否含\"原名\"，不含时以原名为前缀追加"
            };
            var btnClose = new Button { Text = "关闭", DialogResult = DialogResult.OK, Width = 80, Height = 32, Location = new Point(640, 560), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            Controls.Add(txt); Controls.Add(btnClose);
            AcceptButton = btnClose;
        }
    }
}
