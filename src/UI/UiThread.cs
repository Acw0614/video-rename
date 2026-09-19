using System;
using System.Windows.Forms;

namespace VideoRename
{
    internal static class UiThread
    {
        public static bool InvokeAsync(Control control, Action action)
        {
            if (control == null || control.IsDisposed || !control.IsHandleCreated)
                return false;

            control.BeginInvoke(action);
            return true;
        }

        public static bool InvokeAsync(Form form, Action action)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return false;

            form.BeginInvoke(action);
            return true;
        }
    }
}
