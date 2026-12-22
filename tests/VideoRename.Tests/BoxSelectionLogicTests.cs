using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 左键框选叠加 / 右键拖动减选的集合运算，以及自绘按钮只认左键。
    // 界面拖动本身无法在测试里跑，纯逻辑与按钮守卫在这里锁住。
    public class BoxSelectionLogicTests
    {
        [Theory]
        // 左键框选：原选中 ∪ 框内
        [InlineData(false, false, false, false)]
        [InlineData(false, true, false, true)]
        [InlineData(true, false, false, true)]
        [InlineData(true, true, false, true)]
        // 右键减选：原选中 − 框内
        [InlineData(false, false, true, false)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, true)]
        [InlineData(true, true, true, false)]
        public void NextBoxSelected_AddAndSubtract(bool was, bool intersects, bool subtract, bool expected)
        {
            Assert.Equal(expected, MainForm.NextBoxSelected(was, intersects, subtract));
        }

        private static void SimulateMouseDownAndClick(Control control, MouseButtons button)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var args = new MouseEventArgs(button, 1, 5, 5, 0);
            // GhostButton/DotButton 重写了这两个方法，须调派生类的实现
            control.GetType().GetMethod("OnMouseDown", flags)
                .Invoke(control, new object[] { args });
            control.GetType().GetMethod("OnClick", flags)
                .Invoke(control, new object[] { EventArgs.Empty });
        }

        [Fact]
        public void GhostButton_RightClick_DoesNotFireClick_LeftClickDoes()
        {
            UiScenario.Run(() =>
            {
                using var button = new GhostButton(true) { Text = "剪辑" };
                int clicks = 0;
                button.Click += delegate { clicks++; };

                SimulateMouseDownAndClick(button, MouseButtons.Right);
                Assert.Equal(0, clicks);

                SimulateMouseDownAndClick(button, MouseButtons.Middle);
                Assert.Equal(0, clicks);

                SimulateMouseDownAndClick(button, MouseButtons.Left);
                Assert.Equal(1, clicks);
            });
        }

        [Fact]
        public void DotButton_RightClick_DoesNotFireClick_LeftClickDoes()
        {
            UiScenario.Run(() =>
            {
                using var button = new DotButton("close");
                int clicks = 0;
                button.Click += delegate { clicks++; };

                SimulateMouseDownAndClick(button, MouseButtons.Right);
                Assert.Equal(0, clicks);

                SimulateMouseDownAndClick(button, MouseButtons.Left);
                Assert.Equal(1, clicks);
            });
        }

        [Theory]
        [InlineData(0, 0, 3, 3, true)]
        [InlineData(0, 0, 6, 0, true)]
        [InlineData(0, 0, 4, 3, false)]
        [InlineData(100, 100, 100, 200, false)]
        public void IsInPlaceClick_ManhattanThreshold(int x1, int y1, int x2, int y2, bool expected)
        {
            Assert.Equal(expected,
                MainForm.IsInPlaceClick(new Point(x1, y1), new Point(x2, y2)));
        }

        [Fact]
        public void GhostButton_SideButtons_DoNotFireClick()
        {
            UiScenario.Run(() =>
            {
                using var button = new GhostButton(true) { Text = "剪辑" };
                int clicks = 0;
                button.Click += delegate { clicks++; };

                SimulateMouseDownAndClick(button, MouseButtons.XButton1);
                SimulateMouseDownAndClick(button, MouseButtons.XButton2);
                Assert.Equal(0, clicks);
            });
        }

        [Fact]
        public void CardControl_LeftFastDrag_DoesNotToggleSelection()
        {
            // 快拖丢 MouseMove 时 dragMoved/抑制标志都没置位，靠松开距离兜底，
            // 与右键合并同一阈值。owner 传 null：快拖路径在碰 owner 前就返回。
            UiScenario.Run(() =>
            {
                var item = new VideoItem
                {
                    path = @"C:\no-such\a.mp4",
                    name = "a.mp4",
                    isImage = false,
                    status = "待处理",
                    statusColor = Color.White
                };
                using var card = new CardControl(item, null);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var down = typeof(CardControl).GetMethod("Card_MouseDown", flags);
                var up = typeof(CardControl).GetMethod("Card_MouseUp", flags);

                down.Invoke(card, new object[] { card, new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0) });
                up.Invoke(card, new object[] { card, new MouseEventArgs(MouseButtons.Left, 1, 200, 10, 0) });

                Assert.False(card.Selected);
            });
        }
    }
}
