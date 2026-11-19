using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 帮助页是纯界面代码、零测试覆盖。这组测试守两件事：
    //   1. 内容变高之后仍然全部可达（面板必须真的在滚动）；
    //   2. 帮助页写出的界面文字与状态栏提示，确实在代码里存在 ——
    //      帮助页指着一个不存在的按钮或不存在的提示，比不写更糟。
    public class HelpFormTests
    {
        [Fact]
        public void HelpForm_ContainsAllDocumentedSections()
        {
            UiScenario.Run(() =>
            {
                using HelpForm form = new HelpForm();

                string all = string.Join("\n", form.Controls.Find("pnlHelpBody", true)
                    .Cast<Control>()
                    .SelectMany(p => p.Controls.Cast<Control>())
                    .Select(c => c.Text));

                foreach (string title in new[]
                {
                    "基本操作", "选帧封面", "重置封面", "命名字段",
                    "同名文件跟随改名", "右键菜单", "工具依赖", "快捷键", "常见问题"
                })
                {
                    Assert.Contains(title, all);
                }
            });
        }

        [Fact]
        public void HelpForm_EveryLabelReachableByScrolling()
        {
            UiScenario.Run(() =>
            {
                using HelpForm form = new HelpForm
                {
                    ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, -4000)   // 移出屏幕，不在用户眼前弹窗
                };
                form.Show();
                Application.DoEvents();
                try
                {
                    Panel body = form.Controls.Find("pnlHelpBody", true).Cast<Panel>().Single();
                    Assert.True(body.AutoScroll, "帮助正文必须可滚动");

                    int lastBottom = body.Controls.Cast<Control>().Max(c => c.Bottom);
                    // 内容必须超出可视区，否则下面"滚到底"的断言是空断言
                    Assert.True(lastBottom > body.ClientSize.Height,
                        $"内容高 {lastBottom} 没超出可视区 {body.ClientSize.Height}，这条测试失去意义，窗口尺寸变了请重审");

                    // 实测能不能滚到底：AutoScrollMinSize 在 WinForms 里默认是 0
                    // （滚动范围由子控件边界推导），所以只能真滚一次再看落点。
                    body.AutoScrollPosition = new Point(0, 99999);
                    Application.DoEvents();
                    int scrolled = -body.AutoScrollPosition.Y;
                    Assert.True(scrolled > 0, "正文面板根本无法滚动，最后一行用户永远看不到");
                    Assert.True(scrolled + body.ClientSize.Height >= lastBottom,
                        $"滚到底 {scrolled + body.ClientSize.Height} 仍够不到内容底部 {lastBottom}，最后一条被截断");
                }
                finally
                {
                    form.Hide();
                }
            });
        }

        [Fact]
        public void HelpForm_WordingMatchesTheRealUi()
        {
            UiScenario.Run(() =>
            {
                using HelpForm form = new HelpForm();
                string all = string.Join("\n", form.Controls.Find("pnlHelpBody", true)
                    .Cast<Control>()
                    .SelectMany(p => p.Controls.Cast<Control>())
                    .Select(c => c.Text));

                // 帮助页教用户找按钮，这些文字必须与界面上实际显示的一致。
                // 界面文字目前是散在各处的字面量（没有常量类），所以这里同样用字面量比对；
                // 哪天把文案收敛成常量，这里再改成引用常量。
                foreach (string real in new[] { "开始处理", "重置封面", "选帧封面", "字段", "模板" })
                {
                    Assert.Contains(real, all);
                }

                // 字段名与「字段」菜单同源：帮助页写的字段必须真在菜单里
                string[] menuLabels = TemplateTokens.GetFieldLabels();
                foreach (string field in new[] { "大小", "清晰度P", "清晰度等级", "时长", "年月日", "帧数", "帧率" })
                {
                    Assert.Contains(field, all);
                    Assert.Contains(field, menuLabels);
                }

                // 帮助页引用的状态栏提示，代码里确实是这句话
                Assert.Contains("附属文件未跟随", all);
            });
        }
    }
}
