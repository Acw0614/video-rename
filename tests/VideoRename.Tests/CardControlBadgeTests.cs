using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace VideoRename.Tests
{
    /// <summary>
    /// 回归测试：图片卡片的缩略图上不许出现"播放"标记。
    /// 缩略图是画出来的（CardControl.Thumb_Paint），没有别的办法断言它画了什么，
    /// 所以这里把画法渲染到一张位图上，再数中心区域的像素。
    /// </summary>
    public class CardControlBadgeTests
    {
        private static void RunSta(Action body)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { body(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "界面绘制测试超时");
            if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
        }

        private static CardControl MakeCard(bool isImage)
        {
            var item = new VideoItem
            {
                path = isImage ? @"C:\no-such\cover.jpg" : @"C:\no-such\a.mkv",
                name = isImage ? "cover.jpg" : "a.mkv",
                isImage = isImage,
                status = isImage ? "图片封面" : "待处理",
                statusColor = Color.White
            };
            return new CardControl(item, null);
        }

        private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>把缩略图面板画到黑底位图上，统计中心区域里的「亮像素」和「金色像素」。</summary>
        private static void CountCenterPixels(CardControl card, out int bright, out int gold)
        {
            var thumb = (Panel)typeof(CardControl).GetField("thumb", Private).GetValue(card);
            var paint = typeof(CardControl).GetMethod("Thumb_Paint", Private);
            Rectangle rect = thumb.ClientRectangle;

            using (var bmp = new Bitmap(rect.Width, rect.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    paint.Invoke(card, new object[] { thumb, new PaintEventArgs(g, rect) });
                }

                // 只取中心区域：避开那圈金色边框，也避开四角
                int x0 = rect.Width / 4, x1 = rect.Width * 3 / 4;
                int y0 = rect.Height / 4, y1 = rect.Height * 3 / 4;
                bright = 0;
                gold = 0;
                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        if (c.R > 180 && c.G > 180 && c.B > 180) bright++;
                        // Theme.Gold = (200,160,0)，灰度混合不会落进这个范围
                        if (c.R > 180 && c.R < 225 && c.G > 140 && c.G < 185 && c.B < 45) gold++;
                    }
                }
            }
        }

        private static bool FrameButtonVisible(CardControl card)
        {
            var field = (Control)typeof(CardControl).GetField("btnFrame", Private).GetValue(card);
            return field.Visible;
        }

        [Fact]
        public void ImageCard_Thumbnail_HasNoPlayBadge()
        {
            RunSta(() =>
            {
                CardControl card = MakeCard(isImage: true);
                CountCenterPixels(card, out int bright, out int gold);

                Assert.True(gold == 0, $"图片卡片的缩略图上出现了金色三角标（{gold} 个像素）");
                Assert.True(bright == 0, $"图片卡片的缩略图上出现了亮的播放三角（{bright} 个像素）");
            });
        }

        [Fact]
        public void VideoCard_Thumbnail_StillHasPlayBadge()
        {
            RunSta(() =>
            {
                CardControl card = MakeCard(isImage: false);
                CountCenterPixels(card, out int bright, out int gold);

                // 反向断言：视频卡片的播放标必须还在，防止"一刀切全关掉"也算通过
                Assert.True(bright > 0, "视频卡片上的播放三角标丢了");
                Assert.True(gold == 0, "视频卡片不该用金色三角标");
            });
        }

        [Fact]
        public void ImageCard_HidesFramePickButton()
        {
            RunSta(() =>
            {
                Assert.False(FrameButtonVisible(MakeCard(isImage: true)), "图片卡片上不该显示「选帧封面」按钮");
                Assert.True(FrameButtonVisible(MakeCard(isImage: false)), "视频卡片上必须有「选帧封面」按钮");
            });
        }

        /// <summary>
        /// 用户报的误会：双击改名框预填完整文件名（含扩展名），用户以为整个内容都是"名字"，
        /// 保留 .mp4 提交会拼出 a.mkv.mkv，再处理一次累积出双【】。
        /// 修法对齐资源管理器 F2 惯例：框里只放主名，扩展名不进框、不可改。
        /// </summary>
        [Fact]
        public void RenameBox_PrefillsBaseNameOnly()
        {
            RunSta(() =>
            {
                CardControl card = MakeCard(isImage: false);   // a.mkv
                var start = typeof(CardControl).GetMethod("StartEditName", Private);
                start.Invoke(card, new object[] { null });

                var box = (TextBox)typeof(CardControl).GetField("editNameBox", Private).GetValue(card);
                Assert.NotNull(box);
                Assert.Equal("a", box.Text);
                Assert.DoesNotContain(".mkv", box.Text);
                Assert.DoesNotContain(".", box.Text);
            });
        }

        /// <summary>
        /// 用户报的 bug：双击改名时不能粘贴。WinForms TextBox 默认不带右键菜单，
        /// 必须自带「粘贴」菜单；Ctrl+V 依赖 ShortcutsEnabled，不许被关掉。
        /// </summary>
        [Fact]
        public void RenameBox_SupportsPaste()
        {
            RunSta(() =>
            {
                CardControl card = MakeCard(isImage: false);
                typeof(CardControl).GetMethod("StartEditName", Private).Invoke(card, new object[] { null });
                var box = (TextBox)typeof(CardControl).GetField("editNameBox", Private).GetValue(card);

                Assert.True(box.ShortcutsEnabled, "改名框禁用了快捷键，Ctrl+V 会失效");
                Assert.NotNull(box.ContextMenuStrip);

                ToolStripItem paste = null;
                foreach (ToolStripItem item in box.ContextMenuStrip.Items)
                    if (item.Text == "粘贴") paste = item;
                Assert.NotNull(paste);

                Clipboard.SetText("新名字");
                paste.PerformClick();          // 等价于用户右键→粘贴
                Assert.Equal("新名字", box.Text);
                Assert.True(box.Visible, "粘贴后改名框被意外关闭");
            });
        }

        /// <summary>
        /// 真机反馈：Ctrl+V「无反应」。剪贴板里是复制的文件（资源管理器 Ctrl+C）时
        /// 剪贴板没有文字格式，纯 TextBox 静默忽略——兜底逻辑应贴入文件主名。
        /// </summary>
        [Fact]
        public void PasteClipboardInto_FileDropClipboard_InsertsBaseName()
        {
            RunSta(() =>
            {
                var box = new TextBox { Text = "a" };
                box.SelectAll();
                var files = new System.Collections.Specialized.StringCollection { "E:\\素材\\我的视频.mp4" };
                Clipboard.SetFileDropList(files);

                CardControl.PasteClipboardInto(box, "a");

                Assert.Equal("我的视频", box.Text);
            });
        }

        [Fact]
        public void PasteClipboardInto_TextClipboard_PastesText()
        {
            RunSta(() =>
            {
                var box = new TextBox { Text = "a" };
                box.SelectAll();
                Clipboard.SetText("新名字");

                CardControl.PasteClipboardInto(box, "a");

                Assert.Equal("新名字", box.Text);
            });
        }

        [Fact]
        public void PasteClipboardInto_EmptyClipboard_DoesNothing()
        {
            RunSta(() =>
            {
                var box = new TextBox { Text = "a" };
                Clipboard.Clear();

                CardControl.PasteClipboardInto(box, "a");

                Assert.Equal("a", box.Text);
            });
        }

        /// <summary>
        /// 剥扩展名（经 PasteClipboardInto 测，StripTrailingKnownExt 是 private）：
        /// 剪贴板是带扩展名的全名时，框里只收主名。
        /// </summary>
        [Fact]
        public void PasteClipboardInto_TextWithKnownExt_StripsExtension()
        {
            RunSta(() =>
            {
                var box = new TextBox { Text = "旧名" };
                box.SelectAll();
                Clipboard.SetText("下载_2.mp4");

                CardControl.PasteClipboardInto(box, "旧名");

                Assert.Equal("下载_2", box.Text);
            });
        }

        /// <summary>
        /// 回归：开框后用户已改过框内容再粘贴，应在光标处插入，不能整框替换。
        /// 旧代码把 editNameBox.Text 当 originalName 传，untouched 恒为真，
        /// 改过的内容会被这次粘贴整体吃掉（本例旧行为会得到「新片」）。
        /// 走真实右键菜单路径测，才能覆盖调用点传参，不只测 PasteClipboardInto 本身。
        /// </summary>
        [Fact]
        public void RenameBox_PasteAfterEdit_InsertsAtCursorInsteadOfReplacingAll()
        {
            RunSta(() =>
            {
                CardControl card = MakeCard(isImage: false);   // a.mkv -> 框里是 "a"
                typeof(CardControl).GetMethod("StartEditName", Private).Invoke(card, new object[] { null });
                var box = (TextBox)typeof(CardControl).GetField("editNameBox", Private).GetValue(card);

                // 用户先改框内容：a -> 下载_2x，光标移到末尾
                box.Text = "下载_2x";
                box.SelectionStart = box.Text.Length;
                box.SelectionLength = 0;

                Clipboard.SetText("新片.mkv");
                ToolStripItem paste = null;
                foreach (ToolStripItem item in box.ContextMenuStrip.Items)
                    if (item.Text == "粘贴") paste = item;
                Assert.NotNull(paste);
                paste.PerformClick();

                Assert.Equal("下载_2x新片", box.Text);
            });
        }

        /// <summary>
        /// 剥扩展名不误伤：尾部不是已知视频/图片扩展名（如 v1.2）原样保留。
        /// </summary>
        [Fact]
        public void PasteClipboardInto_TextWithUnknownDotSuffix_KeepsAsIs()
        {
            RunSta(() =>
            {
                var box = new TextBox { Text = "旧名" };
                box.SelectAll();
                Clipboard.SetText("v1.2");

                CardControl.PasteClipboardInto(box, "旧名");

                Assert.Equal("v1.2", box.Text);
            });
        }
    }
}
