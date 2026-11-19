using System;
using System.IO;
using System.Windows.Forms;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 用户报告：默认封面的源文件已经删掉了，模板页的封面框里还显示着那条路径 ——
    // 会让人以为那个封面还在生效。
    // 运行时两处入口（MainForm.Run / SilentRunner）都用 File.Exists 兜底，界面必须同一口径。
    // 需要真实窗口，与其它界面测试串行（见 FramePickFormCaretTests 的说明）。
    [Collection("FramePickFormUi")]
    public class ConfigFormCoverTests
    {
        [Fact]
        public void CoverBox_WhenSavedCoverFileIsGone_StaysEmptyAndTellsWhy()
        {
            WithTempDir(dir =>
            {
                string deleted = Path.Combine(dir, "已删除的封面.jpg");

                UiScenario.Run(() =>
                {
                    using var form = new ConfigForm(TemplateTokens.DEFAULT_TEMPLATE, deleted);

                    TextBox cover = FindCoverBox(form);
                    Assert.NotNull(cover);
                    Assert.Equal(string.Empty, cover.Text);
                    Assert.Contains("不存在", cover.PlaceholderText);
                });
            });
        }

        [Fact]
        public void CoverBox_WhenSavedCoverFileStillExists_ShowsThePath()
        {
            WithTempDir(dir =>
            {
                string existing = Path.Combine(dir, "还在的封面.jpg");
                File.WriteAllBytes(existing, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });

                UiScenario.Run(() =>
                {
                    using var form = new ConfigForm(TemplateTokens.DEFAULT_TEMPLATE, existing);

                    TextBox cover = FindCoverBox(form);
                    Assert.NotNull(cover);
                    Assert.Equal(existing, cover.Text);
                    Assert.Equal(string.Empty, cover.PlaceholderText);
                });
            });
        }

        [Fact]
        public void CoverBox_WhenNoCoverWasEverSet_IsEmptyWithoutWarning()
        {
            UiScenario.Run(() =>
            {
                using var form = new ConfigForm(TemplateTokens.DEFAULT_TEMPLATE, "");

                TextBox cover = FindCoverBox(form);
                Assert.NotNull(cover);
                Assert.Equal(string.Empty, cover.Text);
                Assert.Equal(string.Empty, cover.PlaceholderText);
            });
        }

        private static TextBox FindCoverBox(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (child is TextBox textBox)
                    return textBox;

                TextBox nested = FindCoverBox(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private static void WithTempDir(Action<string> scenario)
        {
            string dir = Path.Combine(Path.GetTempPath(), "VideoRename.Cover_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                scenario(dir);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
