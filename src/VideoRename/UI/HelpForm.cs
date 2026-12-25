using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{

    public class HelpForm : Form
    {
        private SmoothScrollPanel _helpPanel;

        // 滚轮悬停在正文标签上时消息冒泡到窗体：转发给正文面板滚动
        // （滚动条隐藏后滚轮是主要滚动方式，不能失效）。
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && _helpPanel != null) // WM_MOUSEWHEEL
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                Rectangle bounds = _helpPanel.RectangleToScreen(_helpPanel.ClientRectangle);
                if (bounds.Contains(x, y))
                {
                    _helpPanel.ScrollByWheelDelta(delta);
                    return;
                }
            }
            base.WndProc(ref m);
        }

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

            // Name 供测试定位正文面板（断言滚动范围覆盖到最后一行）
            var pnl = new SmoothScrollPanel { Name = "pnlHelpBody", Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(8, 4, 16, 4), WheelStepPixels = 60 };

            var sections = new[]
            {
                new { Title = "基本操作", Body = "1. 导入：把视频文件或整个文件夹拖到虚线框，或点虚线框选文件\n2. 如需封面，可拖入一张图片或为每个视频选帧\n3. 底部模板栏可自定义命名格式，点\"字段\"按钮插入命名内容\n4. 点\"开始处理\"重命名视频：列表里有选中时只处理选中的，没选中处理全部（\"重置封面\"、\"导出 GIF\"同理）\n5. 剪辑视频：选中视频点卡片上的\"剪辑\"，见下方\"无损剪辑\"\n6. 在窗口内除按钮、模板输入区和标题栏外：按住左键拖动框选多个视频（蓝色填充），多次框选叠加不互相清掉；按住右键拖动减选（红色填充，框内视频移出选中）；点列表空白处清除全部选中，Esc 取消正在进行的框选/减选\n7. 有选中时底部\"清空\"变\"移除选中\"，只移除选中的卡片；没选中时清空整个列表\n8. 按住标题栏白色区域拖动移动窗口，双击标题栏最大化/还原" },
                new { Title = "选帧封面", Body = "- 视频卡片点击\"选帧封面\"打开选帧窗口\n- 拖动滑轨或输入时间定位帧，实时预览\n- 点击预览图可用默认播放器播放视频\n- 按确定写入封面，按 Esc 退出\n- 键盘操作见下方\"快捷键\"" },
                new { Title = "无损剪辑", Body = "- 选中一个视频，点卡片上的\"剪辑\"打开剪辑窗口\n- 滑尺上有两个滑块：蓝色管起点，金色管终点；拖滑块或直接在起/终点框里输时间\n- 点\"添加\"或按回车把当前区间加进段列表，可加多段；重叠的段会被拒绝，相邻的段互不合并\n- 加完一段后滑尺自动跳到刚加那段之后（到末尾回全片），活动滑块指回起点；反选模式不跳，仍停在排除区间上\n- 标题栏右侧有\"反选\"：打开后滑尺区间是要排除的部分，点\"添加\"会把剩下的片段加进列表\n- 点\"另存\"生成新文件（原名_trimmed.扩展名），绝不覆盖原视频；右上角 × 是取消\n- 书签（.pbf）会跟着剪辑平移，写到新文件旁边；原视频的书签不动\n- 无损剪辑只能从关键帧切：段起点会自动对齐到之前最近的关键帧，产物开头可能多带几秒段头画面，书签位置按实际切点对齐\n- 总时长显示在终点框右边；显示\"未知\"说明 ffprobe 没读到时长，见下方\"常见问题\"" },
                new { Title = "无损合并", Body = "- 选中至少两个视频，在任意一张高亮卡片上点右键（按下松开、不拖动），直接打开合并窗口；右键拖动是减选，不会打开合并\n- 只选中一个视频时右键什么都不会发生；悬浮在高亮卡片上有右键提示\n- 合并窗口里填目标名，点\"合并并另存\"生成一个新文件（目标名_merged.扩展名），原视频不动\n- 选中里含图片时，图片不进拼接，作合并后视频的封面嵌入（多张图片取列表第一张）\n- 列表里拖动可调顺序，合并按排好的顺序拼\n- 书签按合并后的时间线平移" },
                new { Title = "书签导出 GIF", Body = "- 视频旁有同名书签文件（.pbf）时，点底部\"导出 GIF\"\n- 弹窗里按标记名称筛选：输入 A 只导出名称含 A 的标记，留空为全部；可调标记点前后秒数（默认标记点后 3 秒）\n- 每个标记生成一个 GIF，全部落在同一个输出文件夹（默认第一个视频同目录的 gif 子文件夹，弹窗里可改、只对本次有效），命名为 视频名_标记名.gif；同名加序号，已导出的同名 GIF 会跳过、不重复生成、不覆盖\n- 单个 GIF 不超过 2MB，2MB 内尽量大；超了自动降帧率/宽度，降到最低档仍超的会跳过\n- 没起名的标记用时间命名；导出完状态栏汇总成功/跳过/失败数，想重导已跳过的先删掉已有 GIF\n- 列表里有选中卡片时只处理选中的，没选中处理全部带书签的视频" },
                new { Title = "重置封面", Body = "- 底部\"重置封面\"按钮：提取视频约0.5秒处的画面作为新封面\n- 列表里有选中时只重置选中的，没选中重置全部\n- 同时清除旧的封面流，解决封面不一致问题" },
                new { Title = "命名字段", Body = "大小        文件大小（如 12.3MB）\n清晰度P    清晰度P（如 1080p、1440p）\n清晰度等级  清晰度等级（如 FHD、QHD、4K）\n时长        时长（如 1h2m3s）\n年月日      年月日（如 20260913）\n帧数        总帧数（如 2340帧）\n帧率        每秒帧数（如 30fps）\n\n默认格式：大小-清晰度P-时长\n例如：原名【1.1GB-1440p-5m12s】.mp4" },
                new { Title = "同名文件跟随改名", Body = "重命名视频时，同目录下、同主文件名的下列文件会一起改名：\n- 书签：.pbf（PotPlayer）\n- 字幕：.srt .ass .ssa .sub .idx .vtt\n- 图片：.jpg .jpeg .png .webp .bmp .gif\n\n- PotPlayer 按同名认书签，跟随改名后书签不会丢，无需手动同步\n- 不会带动同名的其它视频：改 a.mp4 不动 a.mkv\n- 不覆盖已有文件：目标名被占用时跳过该项并提示\n- 「开始处理」、右键菜单两种方式都会跟随" },
                new { Title = "右键菜单", Body = "点工具栏\"模板\"打开设置页，其中的按钮为\"安装右键\"/\"卸载右键\"\n安装后，在文件夹或视频文件上右键即可批量处理\n右键处理同样跟随改名书签/字幕/图片" },
                new { Title = "工具依赖", Body = "- ffprobe.exe：读取视频信息（分辨率、时长、内嵌封面）\n- ffmpeg.exe：提取帧、写入封面、无损剪辑/合并、导出 GIF\n请将工具放在程序同目录下（也可放在 PATH 能找到的位置）" },
                new { Title = "快捷键", Body = "Esc - 关闭对话框/取消\nEnter - 确认\n\n滑轨（时间框外）:\n←/→ - 步进5秒\n↑/↓ - 步进0.1秒\n\n剪辑滑尺（双游标，拖哪个滑块键盘就调哪个）:\n←/→ - 当前滑块 ±1 秒\n↑/↓ - 当前滑块 ±0.1 秒\n\n时间输入栏（时间框内）:\n←/→ - 切换时/分/秒/毫秒段\n↑/↓ - 当前段 ±1\nCtrl+↑/↓ - 当前段大步（毫秒 ±100，秒 ±10，分 ±10，时 ±10）\n数字键 - 直接输入当前段" },
                new { Title = "常见问题", Body = "Q: 封面写入失败？\nA: 请关闭播放器或预览窗格后重试，确保 ffmpeg.exe 在程序目录下\n\nQ: 封面显示不对？\nA: 用\"重置封面\"重新处理，会清除旧封面流\n\nQ: 剪辑窗总时长显示\"未知\"？\nA: ffprobe 没读到该视频的时长，请确认 ffprobe.exe 在程序目录下；\n   读不到时长时滑尺只能拖到 0 点，剪辑没法正常定段。\n\nQ: 状态栏出现\"附属文件未跟随：xxx\"？\nA: 视频已改名成功，只是同名的书签/字幕/图片没跟上，\n   通常是播放器正开着占用该文件，或同名目标已被别的文件占用。\n   注意：再点一次\"开始处理\"补不上（视频名已经不变），\n   请到文件夹里把该文件手动改成与新视频同名（只改主文件名部分）\n\nQ: 怎么确认跑的是哪一版？\nA: 主窗口右下角版本号后带构建时间（如 v1.5 · 12-21 22:00），\n   报问题时把这个时间一起发出来" }
            };

            var titleFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            var bodyFont = new Font("Microsoft YaHei UI", 9.5f);
            var titleColor = Theme.AccentText;
            var bodyColor = Theme.Text;

            // 正文标签限宽自动换行：原来 AutoSize 不限宽，长行撑出横向
            // 滚动条，夜间模式下底部一条原生白色横条（用户截图）。
            // 限宽后只剩纵向滚动，横向滚动条不再出现。
            var pairs = new List<(Label Title, Label Body)>();
            foreach (var sec in sections)
            {
                var lblTitle = new Label
                {
                    Text = sec.Title,
                    Font = titleFont,
                    ForeColor = titleColor,
                    AutoSize = true,
                    BackColor = Theme.Panel
                };
                var lblBody = new Label
                {
                    Text = sec.Body,
                    Font = bodyFont,
                    ForeColor = bodyColor,
                    AutoSize = true,
                    BackColor = Theme.Panel
                };
                pnl.Controls.Add(lblTitle);
                pnl.Controls.Add(lblBody);
                pairs.Add((lblTitle, lblBody));
            }

            void LayoutSections()
            {
                // 可用宽 = 面板客户区 - 左右 Padding（滚动条整体隐藏，不预留）
                int avail = pnl.ClientSize.Width - pnl.Padding.Left - pnl.Padding.Right;
                if (avail < 200) avail = 200;
                int y = 8;
                foreach (var (lblTitle, lblBody) in pairs)
                {
                    lblTitle.MaximumSize = new Size(avail, 0);
                    lblTitle.Location = new Point(0, y);
                    y += lblTitle.PreferredHeight + 2;
                    lblBody.MaximumSize = new Size(avail - 16, 0);
                    lblBody.Location = new Point(16, y);
                    y += lblBody.PreferredHeight + 14;
                }
            }
            pnl.Resize += delegate { LayoutSections(); };
            LayoutSections();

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
                ForeColor = Theme.OnAccent,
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
            // 标题栏原生部件随主题（夜间不再深棕标题栏）；滚动条整体隐藏，靠滚轮/键盘滚动
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                int page = Math.Max(60, pnl.ClientSize.Height - 60);
                switch (e.KeyCode)
                {
                    case Keys.Down: pnl.ScrollByPixels(40); e.Handled = true; break;
                    case Keys.Up: pnl.ScrollByPixels(-40); e.Handled = true; break;
                    case Keys.PageDown: pnl.ScrollByPixels(page); e.Handled = true; break;
                    case Keys.PageUp: pnl.ScrollByPixels(-page); e.Handled = true; break;
                    case Keys.Home: pnl.ScrollByPixels(-int.MaxValue / 2); e.Handled = true; break;
                    case Keys.End: pnl.ScrollByPixels(int.MaxValue / 2); e.Handled = true; break;
                }
            };
            _helpPanel = pnl;
            Theme.ApplyNativeChrome(this);
            Theme.ApplyNativeParts(this);
        }
    }
}


