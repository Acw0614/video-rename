using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VideoRename
{

    public class SmoothScrollPanel : Panel
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int ShowScrollBar(IntPtr hWnd, int bar, int show);
        
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
                return cp;
            }
        }
        
        public SmoothScrollPanel()
        {
            DoubleBuffered = true;
        }
        
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            ShowScrollBar(Handle, 3, 0); // SB_BOTH=3, hide both scrollbars
        }
    }
}
