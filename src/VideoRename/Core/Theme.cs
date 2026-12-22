using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VideoRename
{
    public static class Theme
    {
        public static bool Dark = false;
        public static Color BG = Color.FromArgb(245, 245, 245);
        public static Color Panel = Color.FromArgb(38, 38, 38);
        public static Color Card = Color.White;
        // 输入类控件（文本框/数字框/列表）底色：夜间比窗体 Panel 再暗一档，
        // 不然输入框和窗体同色、只剩边框，夜间看着像没套主题的白块/灰块。
        public static Color Input = Color.White;
        public static Color Border = Color.FromArgb(220, 220, 220);
        public static Color Text = Color.FromArgb(30, 30, 30);
        public static Color Title = Color.FromArgb(30, 30, 30);
        public static Color Dim = Color.FromArgb(120, 120, 120);
        public static Color Dimmer = Color.FromArgb(130, 130, 130);
        public static Color Drop = Color.FromArgb(45, 45, 45);
        // 语义色按主题分开调对比度：金字在白卡上原 200,160,0 太淡，
        // 夜间深底上红/绿/金又太暗。ApplyLight/ApplyDark 里分别赋值。
        public static Color Gold = Color.FromArgb(160, 120, 0);
        public static Color Accent = Color.FromArgb(0, 120, 215);
        // Accent 当文字色用（帮助页章节标题等）：夜间深底上原蓝对比度不够，
        // 单独给一档亮蓝；按钮底色仍用 Accent，保证白字对比度。
        public static Color AccentText = Color.FromArgb(0, 100, 190);
        // Accent 底色上的文字，恒白。
        public static Color OnAccent = Color.White;
        public static Color Err = Color.FromArgb(200, 60, 60);
        public static Color Ok = Color.FromArgb(40, 160, 80);
        // 视频预览/缩略图底（黑边区）：两主题恒近黑，不随主题翻。
        public static Color Preview = Color.FromArgb(20, 20, 20);
        // 卡片悬停描边（暖金）。
        public static Color HoverBorder = Color.FromArgb(201, 168, 118);

        public static void Toggle() { Dark = !Dark; if (Dark) ApplyDark(); else ApplyLight(); }
        public static void Apply() { if (Dark) ApplyDark(); else ApplyLight(); }

        private static void ApplyLight()
        {
            BG = Color.FromArgb(245, 245, 245); Panel = Color.White; Card = Color.White;
            Input = Color.White; Border = Color.FromArgb(220, 220, 220);
            Text = Color.FromArgb(30, 30, 30); Title = Text;
            Dim = Color.FromArgb(110, 110, 110); Dimmer = Color.FromArgb(130, 130, 130);
            Drop = Color.FromArgb(235, 235, 235);
            Gold = Color.FromArgb(160, 120, 0); AccentText = Color.FromArgb(0, 100, 190);
            Err = Color.FromArgb(200, 60, 60); Ok = Color.FromArgb(30, 140, 70);
        }

        private static void ApplyDark()
        {
            BG = Color.FromArgb(32, 32, 32); Panel = Color.FromArgb(42, 42, 42);
            Card = Color.FromArgb(48, 48, 48); Input = Color.FromArgb(32, 32, 32);
            Border = Color.FromArgb(60, 60, 60);
            Text = Color.FromArgb(230, 230, 230); Title = Text;
            Dim = Color.FromArgb(150, 150, 150); Dimmer = Color.FromArgb(120, 120, 120);
            Drop = Color.FromArgb(45, 45, 45);
            Gold = Color.FromArgb(225, 185, 65); AccentText = Color.FromArgb(96, 180, 255);
            Err = Color.FromArgb(240, 120, 120); Ok = Color.FromArgb(95, 205, 135);
        }

        // ---- 原生窗口部件深色化 ----
        // WinForms 原生标题栏/滚动条不吃 BackColor：夜间模式下系统标题栏
        // 还是系统色（用户截图里帮助窗标题栏深棕、滚动条轨道纯白）。
        // 标题栏走 DWM：沉浸式深色 + 指定标题栏/文字/边框颜色（Win11 支持
        // 指定色，Win10 只认沉浸式深色，老系统失败静默忽略）。
        // 滚动条走 uxtheme 的 DarkMode_Explorer 主题名（Win10 1809+）。
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        private static int ToColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        /// <summary>按当前主题配色的 ToolTip（原生默认浅黄底，夜间刺眼）。</summary>
        public static ToolTip NewToolTip()
        {
            var tip = new ToolTip();
            StyleToolTip(tip);
            return tip;
        }

        public static void StyleToolTip(ToolTip tip)
        {
            if (tip == null) return;
            tip.BackColor = Panel;
            tip.ForeColor = Text;
        }

        /// <summary>给带系统边框的窗体套标题栏颜色；句柄未建时挂 HandleCreated 补套。</summary>
        public static void ApplyNativeChrome(Form form)
        {
            if (form == null) return;
            void Apply()
            {
                try
                {
                    IntPtr hwnd = form.Handle;
                    int dark = Dark ? 1 : 0;
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                    int caption = ToColorRef(Panel);
                    DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                    int text = ToColorRef(Text);
                    DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
                    int border = ToColorRef(Border);
                    DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
                }
                catch { /* 老系统无 dwmapi/属性不支持：保持系统标题栏，不影响功能 */ }
            }
            if (form.IsHandleCreated) Apply();
            else form.HandleCreated += delegate { Apply(); };
        }

        /// <summary>给带原生滚动条的控件（面板/列表/滑轨/数字框）套深色滚动条。</summary>
        public static void ApplyScrollBarTheme(Control control)
        {
            if (control == null) return;
            void Apply()
            {
                try { SetWindowTheme(control.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); }
                catch { /* 老系统无此主题名：保持原生浅色滚动条 */ }
            }
            if (control.IsHandleCreated) Apply();
            else control.HandleCreated += delegate { Apply(); };
        }

        /// <summary>
        /// 递归给控件树补原生部件主题：Flat 按钮的悬停/按下/禁用色
        /// （默认悬停是浅灰，夜间模式下刺眼）、滚动条深色化。
        /// 只补这些原生状态色，不动各控件已设的 BackColor/ForeColor。
        /// </summary>
        public static void ApplyNativeParts(Control root)
        {
            if (root == null) return;
            if (root is Button b && b.FlatStyle == FlatStyle.Flat)
            {
                bool accent = b.BackColor == Accent;
                b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(30, 140, 230) : Drop;
                b.FlatAppearance.MouseDownBackColor = accent ? Color.FromArgb(0, 100, 190) : Border;
                b.FlatAppearance.BorderColor = accent ? Accent : Border;
            }
            if (root is ScrollableControl || root is ListBox || root is ListView ||
                root is TrackBar || root is NumericUpDown)
            {
                ApplyScrollBarTheme(root);
            }
            foreach (Control child in root.Controls)
                ApplyNativeParts(child);
        }
    }
}
