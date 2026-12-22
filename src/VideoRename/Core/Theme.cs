using System.Drawing;

namespace VideoRename
{
    public static class Theme
    {
        public static bool Dark = false;
        public static Color BG = Color.FromArgb(245, 245, 245);
        public static Color Panel = Color.FromArgb(38, 38, 38);
        public static Color Card = Color.White;
        public static Color Border = Color.FromArgb(220, 220, 220);
        public static Color Text = Color.FromArgb(30, 30, 30);
        public static Color Title = Color.FromArgb(30, 30, 30);
        public static Color Dim = Color.FromArgb(120, 120, 120);
        public static Color Dimmer = Color.FromArgb(160, 160, 160);
        public static Color Drop = Color.FromArgb(45, 45, 45);
        public static Color Gold = Color.FromArgb(200, 160, 0);
        public static Color Accent = Color.FromArgb(0, 120, 215);
        public static Color Err = Color.FromArgb(200, 60, 60);
        public static Color Ok = Color.FromArgb(40, 160, 80);

        public static void Toggle() { Dark = !Dark; if (Dark) ApplyDark(); else ApplyLight(); }
        public static void Apply() { if (Dark) ApplyDark(); else ApplyLight(); }

        private static void ApplyLight() { BG = Color.FromArgb(245, 245, 245); Panel = Color.White; Card = Color.White; Border = Color.FromArgb(220, 220, 220); Text = Color.FromArgb(30, 30, 30); Title = Text; Dim = Color.FromArgb(120, 120, 120); Dimmer = Color.FromArgb(160, 160, 160); Drop = Color.FromArgb(235, 235, 235); }
        private static void ApplyDark() { BG = Color.FromArgb(32, 32, 32); Panel = Color.FromArgb(42, 42, 42); Card = Color.FromArgb(48, 48, 48); Border = Color.FromArgb(60, 60, 60); Text = Color.FromArgb(230, 230, 230); Title = Text; Dim = Color.FromArgb(140, 140, 140); Dimmer = Color.FromArgb(100, 100, 100); Drop = Color.FromArgb(45, 45, 45); }
    }
}
