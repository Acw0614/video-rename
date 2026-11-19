using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VideoRename
{
    // 记住主窗口的位置：关掉程序再打开，窗口回到上次关闭时的位置。
    internal static class WindowPlacement
    {
        // 窗口左上角这段"抓手"必须完整落在某块屏幕的工作区内，位置才算可用。
        // 否则（拔掉外接显示器、改了分辨率或缩放）窗口会被放到屏幕外；
        // 本程序是无边框窗口，没有系统标题栏可以拖回来 —— 那是用户无法自救的状态。
        internal const int GrabSize = 80;

        internal static bool IsUsable(Rectangle bounds, IReadOnlyList<Rectangle> workingAreas, int grabSize = GrabSize)
        {
            if (workingAreas == null || workingAreas.Count == 0)
                return false;

            var grab = new Rectangle(bounds.Left, bounds.Top, grabSize, grabSize);
            return workingAreas.Any(area => area.Contains(grab));
        }

        internal static void Apply(AppConfig config, Form form, IReadOnlyList<Rectangle> workingAreas = null)
        {
            var areas = workingAreas ?? CurrentWorkingAreas();
            if (config?.WindowX is int x && config.WindowY is int y &&
                IsUsable(new Rectangle(x, y, form.Width, form.Height), areas))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(x, y);
            }
            else
            {
                form.StartPosition = FormStartPosition.CenterScreen;
            }

            if (config?.WindowMaximized == true)
                form.WindowState = FormWindowState.Maximized;
        }

        internal static void Capture(AppConfig config, Form form)
        {
            if (config == null || form == null)
                return;

            bool maximized = form.WindowState == FormWindowState.Maximized;
            config.WindowMaximized = maximized;

            // 最大化时记的是"还原后的位置"，否则下次还原会跑到屏幕左上角。
            Rectangle bounds = maximized ? form.RestoreBounds : form.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            config.WindowX = bounds.X;
            config.WindowY = bounds.Y;
        }

        private static IReadOnlyList<Rectangle> CurrentWorkingAreas()
            => Screen.AllScreens.Select(screen => screen.WorkingArea).ToList();
    }
}
