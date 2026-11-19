using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 用户要求：关掉 exe 再打开，窗口位置和上次关闭时一模一样。
    // seam 选在 WindowPlacement：窗口位置的"存 / 取 / 能不能用"都是纯逻辑，
    // 不需要真的把窗口显示出来，也不会因为多显示器环境不同而随机变红。
    public class WindowPlacementTests
    {
        private static readonly Rectangle Primary = new Rectangle(0, 0, 1920, 1040);
        private static readonly Rectangle Secondary = new Rectangle(1920, 0, 1920, 1040);

        private static IReadOnlyList<Rectangle> Screens(params Rectangle[] areas) => areas;

        [Fact]
        public void IsUsable_WhenWindowInsideWorkingArea_IsTrue()
        {
            Assert.True(WindowPlacement.IsUsable(new Rectangle(300, 200, 880, 640), Screens(Primary)));
        }

        [Fact]
        public void IsUsable_WhenWindowSitsOnSecondScreen_IsTrue()
        {
            Assert.True(WindowPlacement.IsUsable(new Rectangle(2200, 300, 880, 640), Screens(Primary, Secondary)));
        }

        [Fact]
        public void IsUsable_WhenWindowIsEntirelyOffScreen_IsFalse()
        {
            // 副屏被拔掉之后，上次记在副屏上的位置就落到屏幕外了
            Assert.False(WindowPlacement.IsUsable(new Rectangle(2200, 300, 880, 640), Screens(Primary)));
        }

        [Fact]
        public void IsUsable_WhenTopEdgeIsAboveTheScreen_IsFalse()
        {
            // 无边框窗口靠顶部栏拖动；上半截在屏幕外就再也拖不回来了
            Assert.False(WindowPlacement.IsUsable(new Rectangle(300, -200, 880, 640), Screens(Primary)));
        }

        [Fact]
        public void IsUsable_WhenOnlyRightSliverVisible_IsFalse()
        {
            Assert.False(WindowPlacement.IsUsable(new Rectangle(1900, 300, 880, 640), Screens(Primary)));
        }

        [Fact]
        public void IsUsable_WhenNoScreenIsKnown_IsFalse()
        {
            Assert.False(WindowPlacement.IsUsable(new Rectangle(300, 200, 880, 640), Array.Empty<Rectangle>()));
        }

        [Fact]
        public void Apply_WhenSavedPositionIsUsable_PutsWindowThere()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();
                var config = new AppConfig { WindowX = 260, WindowY = 140 };

                WindowPlacement.Apply(config, form, Screens(Primary));

                Assert.Equal(FormStartPosition.Manual, form.StartPosition);
                Assert.Equal(new Point(260, 140), form.Location);
            });
        }

        [Fact]
        public void Apply_WhenSavedPositionIsOffScreen_DoesNotMoveWindowOffScreen()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();
                var config = new AppConfig { WindowX = 5000, WindowY = 4000 };

                WindowPlacement.Apply(config, form, Screens(Primary));

                Assert.Equal(FormStartPosition.CenterScreen, form.StartPosition);
                Assert.NotEqual(new Point(5000, 4000), form.Location);
            });
        }

        [Fact]
        public void Apply_WhenNothingWasSaved_CentersWindow()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();

                WindowPlacement.Apply(new AppConfig(), form, Screens(Primary));

                Assert.Equal(FormStartPosition.CenterScreen, form.StartPosition);
            });
        }

        [Fact]
        public void Apply_WhenClosedMaximized_RestoresMaximizedState()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();
                var config = new AppConfig { WindowX = 260, WindowY = 140, WindowMaximized = true };

                WindowPlacement.Apply(config, form, Screens(Primary));

                Assert.Equal(FormWindowState.Maximized, form.WindowState);
            });
        }

        [Fact]
        public void Capture_RemembersWindowPosition()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(321, 234);

                var config = new AppConfig();
                WindowPlacement.Capture(config, form);

                Assert.Equal(321, config.WindowX);
                Assert.Equal(234, config.WindowY);
                Assert.False(config.WindowMaximized);
            });
        }

        [Fact]
        public void Capture_WhenMaximized_RemembersMaximizedFlag()
        {
            UiScenario.Run(() =>
            {
                using var form = NewForm();
                form.WindowState = FormWindowState.Maximized;

                var config = new AppConfig();
                WindowPlacement.Capture(config, form);

                Assert.True(config.WindowMaximized);
            });
        }

        [Fact]
        public void SavedPosition_SurvivesConfigRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "VideoRename.Placement_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "config.json");
                new AppConfig { WindowX = 111, WindowY = -22, WindowMaximized = true }.Save(path);

                AppConfig loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path));

                Assert.Equal(111, loaded.WindowX);
                Assert.Equal(-22, loaded.WindowY);
                Assert.True(loaded.WindowMaximized);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static Form NewForm() => new Form { Width = 880, Height = 640 };
    }
}
