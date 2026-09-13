using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{
    // ---------------- SmoothScrollPanel ----------------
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

    // ---------------- SelectCoverForm ----------------
    public class SelectCoverForm : Form
    {
        ListView listView; Button btnOk, btnCancel;
        public string SelectedPath { get; private set; }

        public SelectCoverForm(List<string> imagePaths)
        {
            Text = "选择封面";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(560, 500);
            MinimumSize = new Size(560, 500);

            listView = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false };
            listView.LargeImageList = new ImageList { ImageSize = new Size(120, 90), ColorDepth = ColorDepth.Depth32Bit };
            foreach (string p in imagePaths) {
                try {
                    using (var img = Image.FromFile(p)) {
                        var thumb = new Bitmap(img, new Size(120, 90));
                        listView.LargeImageList.Images.Add(thumb);
                        var item = new ListViewItem(Path.GetFileName(p), listView.LargeImageList.Images.Count - 1) { Tag = p };
                        listView.Items.Add(item);
                    }
                } catch { }
            }
            listView.ItemActivate += (s, e) => { btnOk.PerformClick(); };

            btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 80, Height = 32 };
            btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 80, Height = 32 };
            var btnPanel = new Panel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(0, 10, 20, 10) };
            btnPanel.Controls.Add(btnOk); btnPanel.Controls.Add(btnCancel);
            btnOk.Location = new Point(360, 14); btnCancel.Location = new Point(450, 14);
            btnOk.Click += (s, e) => { if (listView.SelectedItems.Count > 0) SelectedPath = (string)listView.SelectedItems[0].Tag; };

            Controls.Add(listView); Controls.Add(btnPanel);
AcceptButton = btnOk; 
            CancelButton = btnOk; // Escape key closes dialog
        }
    }

    // ---------------- TimeInputControl ----------------
    // Custom control for HH:mm:ss.fff input with per-segment gray/black coloring
    public class TimeInputControl : UserControl
    {
        private readonly TextBox[] segmentBoxes = new TextBox[4];
        private readonly Label[] colonLabels = new Label[3];
        private int currentSegment = 0;
        private readonly int[] maxValues = { 99, 59, 59, 999 };
        private readonly int[] segmentLengths = { 2, 2, 2, 3 };
        private bool isUpdating = false;
        private readonly bool[] userEdited = new bool[4]; // Track which segments were typed by user

        public event Action<double> ValueChanged;
        public event Action ValueConfirmed;

        public TimeInputControl()
        {
            Font = new Font("Consolas", 12f);
            Height = 32;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var layout = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            for (int i = 0; i < 4; i++)
            {
                var tb = new TextBox
                {
                    Width = segmentLengths[i] * 18 + 4,
                    Font = new Font("Consolas", 12f),
                    BackColor = Color.White,
                    ForeColor = Theme.Text,
                    BorderStyle = BorderStyle.FixedSingle,
                    TextAlign = HorizontalAlignment.Center,
                    MaxLength = segmentLengths[i],
                    Margin = new Padding(0),
                    TabStop = true
                };
                
                int segmentIndex = i;
                tb.GotFocus += (s, e) => { currentSegment = segmentIndex; UpdateColors(); };
                tb.TextChanged += (s, e) => OnSegmentTextChanged(segmentIndex);
                tb.KeyDown += (s, e) => OnSegmentKeyDown(segmentIndex, e);
                tb.KeyPress += (s, e) => OnSegmentKeyPress(segmentIndex, e);
                
                segmentBoxes[i] = tb;
                layout.Controls.Add(tb);

                if (i < 3)
                {
                    var colon = new Label
                    {
                        Text = ":",
                        Font = new Font("Consolas", 12f, FontStyle.Bold),
                        ForeColor = Theme.Text,
                        AutoSize = true,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Padding = new Padding(0, 2, 0, 0)
                    };
                    colonLabels[i] = colon;
                    layout.Controls.Add(colon);
                }
            }

            Controls.Add(layout);
            
            // Initialize with zeros
            Reset();
        }

        private void OnSegmentTextChanged(int segmentIndex)
        {
            if (isUpdating) return;
            
            var tb = segmentBoxes[segmentIndex];
            // Mark as user-edited when text changes via keyboard
            if (tb.Text.Length > 0)
            {
                userEdited[segmentIndex] = true;
            }
            if (tb.Text.Length == segmentLengths[segmentIndex] && segmentIndex < 3)
            {
                // Auto-advance to next segment
                segmentBoxes[segmentIndex + 1].Focus();
            }
            UpdateColors();
            UpdateValue();
        }

        private void OnSegmentKeyDown(int segmentIndex, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left)
            {
                if (segmentIndex > 0)
                {
                    e.Handled = true;
                    segmentBoxes[segmentIndex - 1].Focus();
                }
            }
            else if (e.KeyCode == Keys.Right)
            {
                if (segmentIndex < 3)
                {
                    e.Handled = true;
                    segmentBoxes[segmentIndex + 1].Focus();
                }
            }
            else if (e.KeyCode == Keys.Up)
            {
                e.Handled = true;
                IncrementSegment(segmentIndex);
            }
            else if (e.KeyCode == Keys.Down)
            {
                e.Handled = true;
                DecrementSegment(segmentIndex);
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ValueConfirmed?.Invoke();
            }
        }

        private void OnSegmentKeyPress(int segmentIndex, KeyPressEventArgs e)
        {
            // Only allow digits
            if (!char.IsDigit(e.KeyChar) && e.KeyChar != '\b')
            {
                e.Handled = true;
            }
        }

        private void IncrementSegment(int segmentIndex)
        {
            var tb = segmentBoxes[segmentIndex];
            if (int.TryParse(tb.Text, out int val))
            {
                int maxVal = (segmentIndex == 0 || segmentIndex == 1 || segmentIndex == 2) ? (segmentIndex == 0 ? 99 : 59) : 999;
                val = Math.Min(val + 1, maxVal);
                tb.Text = val.ToString($"D{segmentLengths[segmentIndex]}");
                UpdateColors();
                UpdateValue();
            }
        }

        private void DecrementSegment(int segmentIndex)
        {
            var tb = segmentBoxes[segmentIndex];
            if (int.TryParse(tb.Text, out int val))
            {
                val = Math.Max(val - 1, 0);
                tb.Text = val.ToString($"D{segmentLengths[segmentIndex]}");
                UpdateColors();
                UpdateValue();
            }
        }

        private void UpdateColors()
        {
            for (int i = 0; i < 4; i++)
            {
                var tb = segmentBoxes[i];
                if (tb.Focused)
                {
                    tb.ForeColor = Theme.Text;
                }
                else
                {
                    // Only show black for user-edited segments; programmatic/trackbar values always gray
                    bool userTyped = userEdited[i];
                    tb.ForeColor = userTyped ? Theme.Text : Theme.Dim;
                }
            }
        }

        private void UpdateValue()
        {
            if (isUpdating) return;
            isUpdating = true;
            
            if (int.TryParse(segmentBoxes[0].Text, out int h) &&
                int.TryParse(segmentBoxes[1].Text, out int m) &&
                int.TryParse(segmentBoxes[2].Text, out int s) &&
                int.TryParse(segmentBoxes[3].Text, out int ms))
            {
                double totalSec = h * 3600 + m * 60 + s + ms / 1000.0;
                ValueChanged?.Invoke(totalSec);
            }
            
            isUpdating = false;
        }

        internal static int MillisecondsFromSeconds(double sec)
        {
            if (sec < 0) sec = 0;
            double frac = sec - Math.Floor(sec);
            int ms = (int)Math.Round(frac * 1000.0, MidpointRounding.AwayFromZero);
            return Math.Max(0, Math.Min(999, ms));
        }

        public void SetValue(double totalSeconds)
        {
            isUpdating = true;
            
            if (totalSeconds < 0) totalSeconds = 0;
            
            int h = (int)(totalSeconds / 3600);
            int m = (int)((totalSeconds % 3600) / 60);
            int s = (int)(totalSeconds % 60);
            int ms = MillisecondsFromSeconds(totalSeconds);
            
            segmentBoxes[0].Text = h.ToString("D2");
            segmentBoxes[1].Text = m.ToString("D2");
            segmentBoxes[2].Text = s.ToString("D2");
            segmentBoxes[3].Text = ms.ToString("D3");
            
            // Trackbar/programmatic values: reset user-edited flags to show all gray
            for (int i = 0; i < 4; i++) userEdited[i] = false;
            
            UpdateColors();
            isUpdating = false;
        }

        public void Reset()
        {
            isUpdating = true;
            for (int i = 0; i < 4; i++)
            {
                segmentBoxes[i].Text = new string('0', segmentLengths[i]);
                userEdited[i] = false;
            }
            UpdateColors();
            isUpdating = false;
        }

        public double GetValue()
        {
            if (int.TryParse(segmentBoxes[0].Text, out int h) &&
                int.TryParse(segmentBoxes[1].Text, out int m) &&
                int.TryParse(segmentBoxes[2].Text, out int s) &&
                int.TryParse(segmentBoxes[3].Text, out int ms))
            {
                return h * 3600 + m * 60 + s + ms / 1000.0;
            }
            return 0;
        }
    }

    // ---------------- File/Folder Picker ----------------
    public class FileOrFolderPicker : IDisposable
    {
        public List<string> Paths = new List<string>();

        public void Dispose() { }

        // File multi-select mode - using WinForms OpenFileDialog with modern dialog
        // Modern Windows 11 dialog supports multi-select when user presses Ctrl/Shift
        public bool ShowDialog(IntPtr owner)
        {
            Paths.Clear();
            try
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Multiselect = true;
                    ofd.Title = "选择视频文件（按住 Ctrl 或 Shift 可多选）";
                    ofd.Filter = "视频和图片|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.wmv;*.webm;*.ts;*.m4v;*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif|视频文件|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.wmv;*.webm;*.ts;*.m4v|图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif|所有文件|*.*";
                    ofd.FilterIndex = 1;
                    ofd.CheckFileExists = true;
                    ofd.CheckPathExists = true;
                    ofd.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

                    var result = owner == IntPtr.Zero ? ofd.ShowDialog() : ofd.ShowDialog(new WindowWrapper(owner));
                    if (result == DialogResult.OK)
                    {
                        Paths.AddRange(ofd.FileNames);
                        return Paths.Count > 0;
                    }
                }
            }
            catch { }
            return false;
        }

        // Folder select mode
        public bool ShowFolderDialog(IntPtr owner)
        {
            Paths.Clear();
            try {
                using (var fbd = new FolderBrowserDialog()) {
                    fbd.Description = "选择文件夹：将导入其中所有视频";
                    fbd.ShowNewFolderButton = false;
                    var result = owner == IntPtr.Zero ? fbd.ShowDialog() : fbd.ShowDialog(new WindowWrapper(owner));
                    if (result == DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath)) {
                        Paths.Add(fbd.SelectedPath);
                        return true;
                    }
                }
            } catch { }
            return false;
        }

        // COM Interop definitions
        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        public class FileOpenDialogRCW { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            [PreserveSig] int SetFileTypes(uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
            [PreserveSig] int SetFileTypeIndex(uint iFileType);
            [PreserveSig] int GetFileTypeIndex(out uint piFileType);
            [PreserveSig] int Advise([MarshalAs(UnmanagedType.IUnknown)] object pfde, out uint pdwCookie);
            [PreserveSig] int Unadvise(uint dwCookie);
            [PreserveSig] int SetOptions(uint fos);
            [PreserveSig] int GetOptions(out uint pfos);
            [PreserveSig] int SetDefaultFolder(IShellItem psi);
            [PreserveSig] int SetFolder(IShellItem psi);
            [PreserveSig] int GetFolder(out IShellItem ppsi);
            [PreserveSig] int GetCurrentSelection(out IShellItem ppsi);
            [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            [PreserveSig] int GetResult(out IShellItem ppsi);
            [PreserveSig] int AddPlace(IShellItem psi, uint fdap);
            [PreserveSig] int SetDefaultSaveFolder(IShellItem psi);
            [PreserveSig] int Close(int hr);
            [PreserveSig] int SetClientGuid(ref Guid guid);
            [PreserveSig] int ClearClientData();
            [PreserveSig] int SetFilter([MarshalAs(UnmanagedType.IUnknown)] object pFilter);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IFileOpenDialog : IFileDialog
        {
            [PreserveSig] new int Show(IntPtr parent);
            [PreserveSig] new int SetFileTypes(uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
            [PreserveSig] new int SetFileTypeIndex(uint iFileType);
            [PreserveSig] new int GetFileTypeIndex(out uint piFileType);
            [PreserveSig] new int Advise([MarshalAs(UnmanagedType.IUnknown)] object pfde, out uint pdwCookie);
            [PreserveSig] new int Unadvise(uint dwCookie);
            [PreserveSig] new int SetOptions(uint fos);
            [PreserveSig] new int GetOptions(out uint pfos);
            [PreserveSig] new int SetDefaultFolder(IShellItem psi);
            [PreserveSig] new int SetFolder(IShellItem psi);
            [PreserveSig] int GetResults(out IShellItemArray ppenum);
            [PreserveSig] int GetSelectedItems(out IShellItemArray ppsai);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetParent(out IShellItem ppsi);
            [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItemArray
        {
            [PreserveSig] int GetCount(out uint pdwNumItems);
            [PreserveSig] int GetItemAt(uint dwIndex, out IShellItem ppsi);
            [PreserveSig] int EnumItems(out object ppenum);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct COMDLG_FILTERSPEC { public string pszName; public string pszSpec; }

        static class NativeConstants
        {
            public const uint SIGDN_FILESYSPATH = 0x80058000;
            public const int FOS_ALLOWMULTISELECT = 0x00000008;
            public const int FOS_FORCEFILESYSTEM = 0x00000040;
            public const int FOS_FILEMUSTEXIST = 0x00001000;
            public const int FOS_PATHMUSTEXIST = 0x00000800;
            public const int FOS_PICKFOLDERS = 0x00000020;
        }
    }

    // Wrapper for showing dialogs from non-WinForms windows
    public class WindowWrapper : IWin32Window
    {
        public IntPtr Handle { get; }
        public WindowWrapper(IntPtr handle) { Handle = handle; }
    }

    // ---------------- Frame Pick Form ----------------
    public class FramePickForm : Form
    {
        TrackBar trackBar; 
        RichTextBox txtTime;
        Label lblTotalDuration;
        Button btnOk;
        PictureBox picPreview;
        double totalSeconds;
        string videoPath;
        string ffmpegPath;
        public double Seconds { get; private set; }
        System.Threading.Timer previewTimer;
        TableLayoutPanel mainLayout;
Process currentFfmpegProcess;
        volatile bool _closing;
        Task _previewTask;
        bool _stopped;
       bool _syncingTime;
        long _previewRequestId;
        readonly object _previewCacheLock = new object();
        // Cache for preview frames to reduce latency (key = milliseconds)
        Dictionary<int, Image> previewCache = new Dictionary<int, Image>();
        // Picked frame as JPEG bytes (pipe mode)
        public byte[] PickedFrameBytes { get; private set; }
        private byte[] _lastPreviewBytes;
        // For segment navigation (keyboard input)
        int[] segmentStarts = { 0, 3, 6, 9 };
        int[] segmentEnds = { 1, 4, 7, 11 };
        int currentSegment = 0;
        // Track which segments have been user-edited (for color differentiation)
        bool[] userEdited = new bool[4];
        // Track typed digit count per segment (for left-to-right fill and color logic)
        int[] segmentTypedCount = { 0, 0, 0, 0 };
        int[] segmentLengths = { 2, 2, 2, 3 };
        string[] segmentTypedDigits = { "", "", "", "" };
        // P/Invoke to hide caret in RichTextBox
        [DllImport("user32.dll")]
        private static extern bool HideCaret(IntPtr hWnd);

        public FramePickForm(string videoName, double totalSeconds, string videoPath, string ffmpegPath)
        {
            this.totalSeconds = totalSeconds;
            this.videoPath = videoPath;
            this.ffmpegPath = ffmpegPath;
            Text = "选帧封面 - " + videoName;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(680, 600);
            MinimumSize = new Size(680, 600);
            Padding = new Padding(20);

            // Main layout: 1 column, 4 rows
            // Row 0: Title (left) only
            // Row 1: TrackBar (full width)
            // Row 2: Time input (fixed 40x180) + Total time (fills) + OK button (right) - same row
            // Row 3: Preview image (Percent 100%) - maximized, takes all remaining space
            mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(0),
                AutoSize = false
            };
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));   // Row 0: Title only
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55F));   // Row 1: TrackBar
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));   // Row 2: Time input + total + OK
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // Row 3: Preview (maximized)

            Controls.Add(mainLayout);

            // Row 0: Title only (left)
            var titleRowPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding(0, 4, 0, 4),
                AutoSize = false
            };
            titleRowPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            
            var lblTitle = new Label 
            { 
                Text = "选择封面帧（支持精确时间输入）", 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold), 
                ForeColor = Theme.Text,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 0)
            };
            
            titleRowPanel.Controls.Add(lblTitle, 0, 0);
            mainLayout.Controls.Add(titleRowPanel, 0, 0);

            // Row 1: TrackBar (full width) - millisecond precision
            trackBar = new TrackBar 
            { 
                Dock = DockStyle.Fill,
                Minimum = 0, 
                Maximum = Math.Max(1, (int)(totalSeconds * 1000.0)), 
                Value = 0, 
                TickStyle = TickStyle.BottomRight,
                Margin = new Padding(0, 5, 0, 5)
            };
            int tickMs = (int)Math.Max(1000, Math.Ceiling(totalSeconds / 10.0) * 1000);
            trackBar.TickFrequency = Math.Min(tickMs, trackBar.Maximum);
            
            trackBar.Scroll += (s, e) => { 
                if (_syncingTime) return;
                UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                SchedulePreview();
            };
            trackBar.ValueChanged += (s, e) => { 
                if (_syncingTime) return;
                SchedulePreview();
            };
            mainLayout.Controls.Add(trackBar, 0, 1);
            trackBar.TabStop = true;
            trackBar.MouseDown += (s, e) => {
                if (e.Button == MouseButtons.Left) {
                    if (e.Y < trackBar.Height / 2 - 5 || e.Y >= trackBar.Height / 2 + 5) return;
                    int pad = 12;
                    int tw = trackBar.Width - pad * 2;
                    if (tw > 0) {
                        double ratio = Math.Max(0, Math.Min(1, (double)(e.X - pad) / tw));
                        int val = (int)(ratio * (trackBar.Maximum - trackBar.Minimum)) + trackBar.Minimum;
                        trackBar.Value = Math.Max(trackBar.Minimum, Math.Min(trackBar.Maximum, val));
                        UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                        SchedulePreview();
                    }
                }
            };
            trackBar.SmallChange = Math.Max(1, trackBar.Maximum / 500);
            trackBar.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Left) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 10);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Right) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 10);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Up) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 1);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Down) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 1);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                }
            };

            // Row 2: Time input - single textbox with HH:mm:ss.fff format + total duration label + OK button
var timeInputPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(0, 4, 0, 4),
                Margin = new Padding(0)
            };
            timeInputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));  // txtTime fixed 180px
            timeInputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));   // lblTotalDuration fills
            timeInputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));  // btnOk fixed 100px (wider for Chinese)


            
            string durationText = totalSeconds > 0 ? FormatTime(totalSeconds) : "未知";
            
            // Single time input textbox with HH:mm:ss.fff format
            txtTime = new RichTextBox
            {
                Dock = DockStyle.Fill,
                Size = new Size(180, 40),
                Font = new Font("Consolas", 12f),
                BackColor = Theme.Panel,
                ForeColor = Theme.Dim,  // Default to gray (placeholder color)
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4),
                MaxLength = 15, // HH:mm:ss.fff = 12 chars, but allow some buffer
                Multiline = false,
                ScrollBars = RichTextBoxScrollBars.None,
                WordWrap = false
            };
            txtTime.Anchor = AnchorStyles.Left;
            txtTime.Text = "00:00:00.000";
            txtTime.SelectionAlignment = HorizontalAlignment.Center;
            // Hide the blinking caret
            txtTime.GotFocus += (s, e) => { HideCaret(txtTime.Handle); };
            txtTime.MouseUp += (s, e) => { HideCaret(txtTime.Handle); };

            // Also hide after key input to prevent caret from reappearing
            txtTime.KeyPress += (s, e) => { HideCaret(txtTime.Handle); };
            txtTime.KeyUp += (s, e) => { HideCaret(txtTime.Handle); };

            // Segment lengths: HH:mm:ss.fff -> 2,2,2,3
            // Track the actual typed digits for each segment (for true left-to-right fill)
            System.Windows.Forms.Timer repeatTimer = null;
            bool isRepeating = false;
            bool isUpdating = false;
            
            txtTime.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter) {
                    ApplyTimeFromSingleField();
                    e.Handled = true;
                }
               else if (e.KeyCode == Keys.Right) {
                   currentSegment = Math.Min(currentSegment + 1, 3);
                   UpdateSelection();
                   // Reset typed state for the newly selected segment
                   segmentTypedCount[currentSegment] = 0;
                   segmentTypedDigits[currentSegment] = "";
                    UpdateSegmentColors();
                   e.Handled = true;
               }
               else if (e.KeyCode == Keys.Left) {
                   currentSegment = Math.Max(currentSegment - 1, 0);
                   UpdateSelection();
                   // Reset typed state for the newly selected segment
                   segmentTypedCount[currentSegment] = 0;
                   segmentTypedDigits[currentSegment] = "";
                    UpdateSegmentColors();
                   e.Handled = true;
               }
                else if (e.KeyCode == Keys.Up) {
                    if (!isRepeating) {
                        isRepeating = true;
                        IncrementCurrentSegment();
                        repeatTimer = new System.Windows.Forms.Timer { Interval = 100 };
                        repeatTimer.Tick += (_, __) => IncrementCurrentSegment();
                        repeatTimer.Start();
                    }
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Down) {
                    if (!isRepeating) {
                        isRepeating = true;
                        DecrementCurrentSegment();
                        repeatTimer = new System.Windows.Forms.Timer { Interval = 100 };
                        repeatTimer.Tick += (_, __) => DecrementCurrentSegment();
                        repeatTimer.Start();
                    }
                    e.Handled = true;
                }
            };
            txtTime.KeyPress += (s, e) => {
                 if (!char.IsDigit(e.KeyChar)) { e.Handled = true; return; }
                 string text = txtTime.Text;
                 int start = segmentStarts[currentSegment];
                 int end = segmentEnds[currentSegment];
                 int segLen = end - start + 1;
                string segVal = text.Substring(start, segLen);
                 // True left-to-right filling: append digit to typed digits for this segment
                // When user re-selects a segment, segmentTypedCount is reset to 0 and segmentTypedDigits is cleared
                if (segmentTypedCount[currentSegment] >= segmentLengths[currentSegment]) {
                    segmentTypedCount[currentSegment] = 0;
                    segmentTypedDigits[currentSegment] = "";
                }
                if (segmentTypedCount[currentSegment] < segmentLengths[currentSegment]) {
                    segmentTypedDigits[currentSegment] += e.KeyChar;
                     segmentTypedCount[currentSegment]++;
                     // Build the segment value: typed digits padded with zeros on the right
                     segVal = segmentTypedDigits[currentSegment].PadRight(segmentLengths[currentSegment], '0');
                 }
                 text = text.Substring(0, start) + segVal + text.Substring(end + 1);
                 isUpdating = true;
                 txtTime.Text = text;
                 isUpdating = false;
                 userEdited[currentSegment] = true;
                 
                 // Auto-advance to next segment when filled
                 if (segmentTypedCount[currentSegment] >= segmentLengths[currentSegment] && currentSegment < 3) {
                     currentSegment = currentSegment + 1;
                     segmentTypedCount[currentSegment] = 0;
                     segmentTypedDigits[currentSegment] = ""; // Clear typed digits for new segment
                     UpdateSelection();
                 }
                 UpdateSegmentColors();
                 UpdateSelection();
                 ApplyTimeFromSingleField();
                 e.Handled = true;
             };
            txtTime.KeyUp += (s, e) => {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) {
                    isRepeating = false;
                    repeatTimer?.Stop();
                    repeatTimer?.Dispose();
                    repeatTimer = null;
                }
            };
            txtTime.Leave += (s, e) => {
                repeatTimer?.Stop();
                repeatTimer?.Dispose();
                repeatTimer = null;
                isRepeating = false;
                ApplyTimeFromSingleField();
            };
           txtTime.GotFocus += (s, e) => {
               currentSegment = 0;
                segmentTypedCount[0] = 0;
                segmentTypedDigits[0] = "";
               UpdateSelection();
                UpdateSegmentColors();
           };
            txtTime.MouseClick += (s, e) => {
                // Determine segment from click position
                int charIndex = txtTime.GetCharIndexFromPosition(e.Location);
                for (int i = 0; i < 4; i++)
                {
                    if (charIndex >= segmentStarts[i] && charIndex <= segmentEnds[i]) {
                        currentSegment = i;
                        break;
                    }
                }
                HideCaret(txtTime.Handle);
                UpdateSelection();
                // 点击只切换焦点段，不重置已输入的数字状态，避免重新输入时旧段被灰色覆盖。
                UpdateSegmentColors();
            };
            
            txtTime.TextChanged += (s, e) => {
                if (isUpdating) return;
                if (currentSegment < 4) userEdited[currentSegment] = true;
                UpdateSegmentColors();
                ApplyTimeFromSingleField();
                if (txtTime.IsHandleCreated) HideCaret(txtTime.Handle);
            };
            
            void UpdateSelection() {
                if (currentSegment >= 0 && currentSegment < 4) {
                    txtTime.Select(segmentStarts[currentSegment], segmentEnds[currentSegment] - segmentStarts[currentSegment] + 1);
                }
                if (txtTime.IsHandleCreated) HideCaret(txtTime.Handle);
            }
            
            void IncrementCurrentSegment() {
                string text = txtTime.Text;
                if (currentSegment < 4) {
                    int start = segmentStarts[currentSegment];
                    int end = segmentEnds[currentSegment];
                    string valStr = text.Substring(start, end - start + 1);
                    if (int.TryParse(valStr, out int val)) {
                        int maxVal = currentSegment == 0 ? 99 : (currentSegment == 3 ? 999 : 59);
                        val = Math.Min(val + 1, maxVal);
                        string newVal = val.ToString(currentSegment == 3 ? "D3" : "D2");
                        txtTime.Text = text.Substring(0, start) + newVal + text.Substring(end + 1);
                        userEdited[currentSegment] = true;
                        UpdateSegmentColors();
                        UpdateSelection();
                        ApplyTimeFromSingleField();
                    }
                }
            }
            
            void DecrementCurrentSegment() {
                string text = txtTime.Text;
                if (currentSegment < 4) {
                    int start = segmentStarts[currentSegment];
                    int end = segmentEnds[currentSegment];
                    string valStr = text.Substring(start, end - start + 1);
                    if (int.TryParse(valStr, out int val)) {
                        int minVal = 0;
                        val = Math.Max(val - 1, minVal);
                        string newVal = val.ToString(currentSegment == 3 ? "D3" : "D2");
                        txtTime.Text = text.Substring(0, start) + newVal + text.Substring(end + 1);
                        userEdited[currentSegment] = true;
                        UpdateSegmentColors();
                        UpdateSelection();
                        ApplyTimeFromSingleField();
                    }
                }
            }
            
            void ApplyTimeFromSingleField() {
                string text = txtTime.Text;
                if (text.Length >= 12) {
                    if (int.TryParse(text.Substring(0, 2), out int h) &&
                        int.TryParse(text.Substring(3, 2), out int m) &&
                        int.TryParse(text.Substring(6, 2), out int s) &&
                        int.TryParse(text.Substring(9, 3), out int ms)) {
                        h = Math.Max(0, Math.Min(h, 99));
                        m = Math.Max(0, Math.Min(m, 59));
                        s = Math.Max(0, Math.Min(s, 59));
                        ms = Math.Max(0, Math.Min(ms, 999));
                        
                        txtTime.Text = $"{h:D2}:{m:D2}:{s:D2}.{ms:D3}";
                        
                        double totalSec = h * 3600 + m * 60 + s + ms / 1000.0;
                        if (totalSec > totalSeconds) totalSec = totalSeconds;
                        
                        SetTrackValue(totalSec);
                        UpdateTimeDisplay(totalSec);
                        SchedulePreview();
                    }
                }
            }
            
            timeInputPanel.Controls.Add(txtTime, 0, 0);
            lblTotalDuration = new Label
            {
                Text = "总时长: " + durationText,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(8, 4, 8, 4)
            };
            timeInputPanel.Controls.Add(lblTotalDuration, 1, 0);

            btnOk = new Button
             {
                 Text = "确定",
                 DialogResult = DialogResult.OK,
                 Width = 90,
                 Height = 32,
                 FlatStyle = FlatStyle.Flat,
                 BackColor = Theme.Accent,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 4, 0, 4)
            };
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnOk.FlatAppearance.BorderSize = 1;
            btnOk.Click += (s, e) => { Seconds = ParseTimeText(txtTime.Text); PickedFrameBytes = _lastPreviewBytes != null ? (byte[])_lastPreviewBytes.Clone() : null; StopPreview(); DialogResult = DialogResult.OK; Close(); };
            timeInputPanel.Controls.Add(btnOk, 2, 0);

            mainLayout.Controls.Add(timeInputPanel, 0, 2);

            // Row 3: Preview (maximized, takes all remaining space)
            picPreview = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(255, 20, 20, 20),
                Margin = new Padding(0, 8, 0, 0)
            };
            picPreview.Paint += (s, e) => {
                if (picPreview.Image == null) {
                    using (var brush = new SolidBrush(Theme.Dimmer)) {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        e.Graphics.DrawString("自动预览当前帧...", new Font("Microsoft YaHei UI", 10f), brush, picPreview.ClientRectangle, sf);
                    }
                }
            };
            mainLayout.Controls.Add(picPreview, 0, 3);
            picPreview.Cursor = Cursors.Hand;
            picPreview.Click += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(videoPath) { UseShellExecute = true }); } catch { } };
            var previewTip = new ToolTip();
            previewTip.SetToolTip(picPreview, "点击播放视频");

           AcceptButton = btnOk; 
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { StopPreview(); DialogResult = DialogResult.Cancel; Close(); } };
           // Initialize time display
           UpdateTimeDisplay(0);
           
           // Set initial trackbar value
           trackBar.Value = 0;
           
           // Generate initial preview
           SchedulePreview();
ApplyTheme();
        }

        // Millisecond trackbar helpers
        private int SecondsToTrackValue(double sec)
        {
            if (trackBar == null) return 0;
            int ms = (int)Math.Round(sec * 1000.0, MidpointRounding.AwayFromZero);
            return Math.Max(trackBar.Minimum, Math.Min(ms, trackBar.Maximum));
        }

        private double TrackValueToSeconds(int ms)
        {
            return ms / 1000.0;
        }

        private void SetTrackValue(double sec)
        {
            int ms = SecondsToTrackValue(sec);
            if (trackBar.Value == ms) return;
            if (_syncingTime) return;

            _syncingTime = true;
            try { trackBar.Value = ms; }
            finally { _syncingTime = false; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopPreview();
            base.OnFormClosing(e);
        }

public void StopPreview()
        {
            if (_stopped) return;
            _stopped = true;
            _closing = true;
            previewTimer?.Dispose();
            previewTimer = null;
            if (currentFfmpegProcess != null && !currentFfmpegProcess.HasExited)
            {
                try { currentFfmpegProcess.Kill(); } catch { }
                try { currentFfmpegProcess.WaitForExit(1500); } catch { }
            }
           if (_previewTask != null && !_previewTask.IsCompleted)
           {
               try { _previewTask.Wait(1500); } catch { }
           }
            lock (_previewCacheLock) {
                foreach (var kv in previewCache)
                {
                    try { kv.Value?.Dispose(); } catch { }
                }
                previewCache.Clear();
            }
           try { picPreview?.BeginInvoke((Action)(() => { picPreview.Image?.Dispose(); picPreview.Image = null; })); } catch { }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            if (mainLayout != null)
            {
                mainLayout.BackColor = Theme.Panel;
            }
            if (trackBar != null)
            {
                trackBar.BackColor = Theme.Panel;
            }
           if (txtTime != null)
           {
                txtTime.BackColor = Theme.Panel;
                txtTime.ForeColor = Theme.Dim;
                UpdateSegmentColors();
           }
            if (lblTotalDuration != null)
            {
                lblTotalDuration.ForeColor = Theme.Dim;
            }
            if (btnOk != null)
            {
                btnOk.BackColor = Theme.Accent;
                btnOk.FlatAppearance.BorderColor = Theme.Accent;
                btnOk.ForeColor = Color.White;
            }

            if (picPreview != null)
            {
                picPreview.BackColor = Theme.Drop;
            }
            foreach (Control c in Controls)
            {
if (c is Label l) l.ForeColor = (l.ForeColor == Theme.Dim) ? Theme.Dim : Theme.Text;
            }
        }
        private double ParseTimeText(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 12) return 0;
            if (int.TryParse(text.Substring(0, 2), out int h) &&
                int.TryParse(text.Substring(3, 2), out int m) &&
                int.TryParse(text.Substring(6, 2), out int s) &&
                int.TryParse(text.Substring(9, 3), out int ms))
            {
                return h * 3600 + m * 60 + s + ms / 1000.0;
            }
            return 0;
        }


private void UpdateSegmentColors() {
              // 1. 保存原始选中
              int origStart = txtTime.SelectionStart;
              int origLen = txtTime.SelectionLength;

              // 2. 着色循环
              for (int i = 0; i < 4; i++) {
                  int start = segmentStarts[i];
                  int end = segmentEnds[i];
                  bool isCurrentActive = txtTime.Focused && currentSegment == i && segmentTypedCount[i] < segmentLengths[i];
                  txtTime.SelectionStart = start;
                  txtTime.SelectionLength = end - start + 1;
                  txtTime.SelectionColor = isCurrentActive ? Theme.Text : Theme.Dim;
              }

              // 3. 焦点在内时始终保留当前段选中，避免填完一轮后点回秒/毫秒失效。
              if (txtTime.Focused && currentSegment >= 0 && currentSegment < 4) {
                  txtTime.Select(segmentStarts[currentSegment], segmentEnds[currentSegment] - segmentStarts[currentSegment] + 1);
                  txtTime.SelectionColor = Theme.Text;
              } else {
                  txtTime.SelectionStart = origStart;
                  txtTime.SelectionLength = origLen;
                  txtTime.SelectionColor = Theme.Text;
              }

              if (txtTime.IsHandleCreated) HideCaret(txtTime.Handle);
          }

private void SchedulePreview()
        {
            if (_closing) return;

            _previewRequestId++;

            if (previewTimer == null)
            {
                previewTimer = new System.Threading.Timer(_ =>
                {
                    long requestId = _previewRequestId;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            _previewTask = PreviewFrameAsync(requestId);
                            await _previewTask;
                        }
                        catch { }
                    });
                }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            }

            previewTimer.Change(50, System.Threading.Timeout.Infinite);
        }

private async Task PreviewFrameAsync(long requestId)
        {
            if (_closing || requestId != _previewRequestId) return;
            try {
                int targetMs = SecondsToTrackValue(Seconds);

                // Check cache first for instant preview
                Image cachedImage = null;
                lock (_previewCacheLock) {
                    previewCache.TryGetValue(targetMs, out cachedImage);
                }
                if (cachedImage != null) {
                    ShowPreviewImage(cachedImage, requestId);
                    return;
                }

                string secStr = Seconds.ToString("0.###", CultureInfo.InvariantCulture);
                string args = $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec mjpeg -vf \"scale=480:-2\" -q:v 3 -";
                var psi = new ProcessStartInfo(ffmpegPath, args) {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                currentFfmpegProcess = Process.Start(psi);
                if (currentFfmpegProcess != null) {
                    using (var ms = new MemoryStream()) {
                        await currentFfmpegProcess.StandardOutput.BaseStream.CopyToAsync(ms);
                        _lastPreviewBytes = ms.ToArray();
                    }
                    await Task.Run(() => currentFfmpegProcess.WaitForExit(5000));
                }

                if (_lastPreviewBytes != null && _lastPreviewBytes.Length > 0) {
                    // Stale check: only cache and display if still the latest request
                    if (requestId != _previewRequestId) return;

                    using (var imgMs = new MemoryStream(_lastPreviewBytes)) {
                        var newImage = Image.FromStream(imgMs);
                        lock (_previewCacheLock) {
                            if (previewCache.Count >= 20) {
                                int oldestKey = previewCache.Keys.Min();
                                previewCache[oldestKey]?.Dispose();
                                previewCache.Remove(oldestKey);
                            }
                            previewCache[targetMs] = newImage;
                        }
                        ShowPreviewImage(newImage, requestId);
                    }
                }
} catch { }
        }

        private void ShowPreviewImage(Image image, long requestId)
        {
            if (picPreview == null || !picPreview.IsHandleCreated) return;
            if (requestId != _previewRequestId) return;
            picPreview.BeginInvoke((Action)(() => {
                picPreview.Image?.Dispose();
                picPreview.Image = new Bitmap(image);
            }));
        }

        public async Task<byte[]> ExtractHighQualityFrameAsync(double sec)
        {
            string secStr = sec.ToString("0.###", CultureInfo.InvariantCulture);
            // High quality: original resolution, q:v 2, pipe mode
            string args = $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec mjpeg -q:v 2 -";
            var psi = new ProcessStartInfo(ffmpegPath, args) {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi)) {
                if (p == null) return null;
                using (var ms = new MemoryStream()) {
                    await p.StandardOutput.BaseStream.CopyToAsync(ms);
                    p.WaitForExit(10000);
                    return ms.ToArray();
                }
            }
        }

private string FormatTime(double sec)
        {
            if (sec < 0) return "00:00:00.000";
            int h = (int)(sec / 3600);
            int m = (int)((sec % 3600) / 60);
            int s = (int)(sec % 60);
            int ms = TimeInputControl.MillisecondsFromSeconds(sec);
            return string.Format("{0:D2}:{1:D2}:{2:D2}.{3:D3}", h, m, s, ms);
        }

private void UpdateTimeDisplay(double value)
        {
            if (_syncingTime) return;
            if (value < 0) value = 0;
            if (value > totalSeconds) value = totalSeconds;
            
            int h = (int)(value / 3600);
            int m = (int)((value % 3600) / 60);
            int s = (int)(value % 60);
            int ms = TimeInputControl.MillisecondsFromSeconds(value);
            
            txtTime.Text = $"{h:D2}:{m:D2}:{s:D2}.{ms:D3}";
            
           // Trackbar/programmatic values: all gray (placeholder color)
           // Reset userEdited flags so all segments show gray
           for (int i = 0; i < 4; i++) userEdited[i] = false;
           UpdateSegmentColors();
           if (txtTime.IsHandleCreated) HideCaret(txtTime.Handle);
           
           string durationText = totalSeconds > 0 ? FormatTime(totalSeconds) : "未知";
           if (lblTotalDuration != null)
               lblTotalDuration.Text = "总时长: " + durationText;
           
           SetTrackValue(value);
           Seconds = value;
        }
    }

    // ---------------- Config Form ----------------
    public class ConfigForm : Form
    {
        TextBox txtTemplate, txtCover; 
        Button btnOk, btnCancel, btnDefault, btnClearCover;
        public string NameTemplate { get; private set; }
        public string CoverImage { get; private set; }

        public ConfigForm(string currentTemplate, string currentCover, Action onContextMenu = null)
        {
            Text = "模板设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
           Size = new Size(560, 360);
            MinimumSize = new Size(560, 360);

            // Use TableLayoutPanel for consistent layout
           var layout = new TableLayoutPanel
           {
               Dock = DockStyle.Fill,
               ColumnCount = 2,
               RowCount = 6,
              Padding = new Padding(20),
               AutoSize = false
           };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));  // Column 0: Input
            
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));   // Column 1: Button
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35F));   // Label 1: 命名模板
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Template row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));   // Tip row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35F));   // Label 2: 默认封面图片
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Cover row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Buttons row


            // Row 0: 命名模板 label
            var lbl1 = new Label 
            { 
                Text = "命名模板:", 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Text,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 0)
            };
            layout.Controls.Add(lbl1, 0, 0);
            layout.SetColumnSpan(lbl1, 2);

            // Row 1: Template input + Default button
            txtTemplate = new TextBox 
          { 
               Text = currentTemplate, 
                Dock = DockStyle.Fill,
               Font = new Font("Consolas", 10f), 
               BackColor = Theme.Panel, 
               ForeColor = Theme.Text, 
               BorderStyle = BorderStyle.FixedSingle,
               Margin = new Padding(0, 3, 8, 3)
           };
            layout.Controls.Add(txtTemplate, 0, 1);

            btnDefault = new Button 
            { 
                Text = "默认", 
                Dock = DockStyle.Right,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnDefault.FlatAppearance.BorderColor = Theme.Border;
            btnDefault.FlatAppearance.BorderSize = 1;
            btnDefault.Click += (s, e) => { txtTemplate.Text = "[{size}-{resolution}-{duration}]"; };
            layout.Controls.Add(btnDefault, 1, 1);

            // Row 2: Tip
            var lblTip = new Label 
            { 
                Text = "{name} 原文件名  {ext} 扩展名  {size} 大小  {resolution} 分辨率  {duration} 时长\n含 {name} 时整体重命名；不含时作为后缀加在原名后", 
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.5f), 
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.TopLeft,
                Margin = new Padding(0, 5, 0, 5)
            };
            layout.Controls.Add(lblTip, 0, 2);
            layout.SetColumnSpan(lblTip, 2);

            // Row 3: 默认封面图片 label (单独一行，跨3列)
            var lbl2 = new Label 
            { 
                Text = "默认封面图片（可选）:", 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Text,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 0)
            };
            layout.Controls.Add(lbl2, 0, 3);
            layout.SetColumnSpan(lbl2, 2);

            // Row 4: Cover input (click to browse) + Clear button
            txtCover = new TextBox 
          { 
              Text = currentCover, 
                Dock = DockStyle.Fill,
               Font = new Font("Microsoft YaHei UI", 9f), 
               BackColor = Theme.Panel, 
               ForeColor = Theme.Text, 
               BorderStyle = BorderStyle.FixedSingle,
               Margin = new Padding(0, 3, 8, 3)
           };
            // Click on cover textbox to open file dialog
            txtCover.Click += (s, e) => {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif", Title = "选择默认封面图片" }) {
                    if (ofd.ShowDialog(this) == DialogResult.OK) txtCover.Text = ofd.FileName;
                }
            };
            // Also open on Enter key
            txtCover.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter) {
                    using (OpenFileDialog ofd = new OpenFileDialog { Filter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif", Title = "选择默认封面图片" }) {
                        if (ofd.ShowDialog(this) == DialogResult.OK) txtCover.Text = ofd.FileName;
                    }
                }
            };
            layout.Controls.Add(txtCover, 0, 4);

            btnClearCover = new Button 
            { 
                Text = "清空", 
                Dock = DockStyle.Right,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnClearCover.FlatAppearance.BorderColor = Theme.Border;
            btnClearCover.FlatAppearance.BorderSize = 1;
            btnClearCover.Click += (s, e) => { txtCover.Text = ""; };
            layout.Controls.Add(btnClearCover, 1, 4);

// Row 5: 右键菜单 (col 0 left) + 确定 (col 1 right) on same row
            btnCancel = new Button
            {
                Text = "右键菜单",
                Dock = DockStyle.None,
                Anchor = AnchorStyles.Left | AnchorStyles.Top,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnCancel.FlatAppearance.BorderColor = Theme.Border;
            btnCancel.FlatAppearance.BorderSize = 1;
            btnCancel.Click += (s, e) => onContextMenu?.Invoke();
            layout.Controls.Add(btnCancel, 0, 5);

            // Row 5 col 1: 确定 button
            btnOk = new Button
            {
                Text = "确定",
                DialogResult = DialogResult.OK,
                Dock = DockStyle.None,
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Accent,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnOk.FlatAppearance.BorderSize = 1;
            layout.Controls.Add(btnOk, 1, 5);

            Controls.Add(layout);
            
            // Ensure values are captured when OK is clicked
            btnOk.Click += (s, e) => { NameTemplate = txtTemplate.Text.Trim(); CoverImage = txtCover.Text.Trim(); };
            
            FormClosing += (s, e) => {
                if (DialogResult == DialogResult.OK) {
                    NameTemplate = txtTemplate.Text.Trim();
                    CoverImage = txtCover.Text.Trim();
                }
            };

            AcceptButton = btnOk; 
            CancelButton = btnOk;
            
            ApplyTheme();
        }

        public void ApplyTheme() {
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            txtTemplate.BackColor = Theme.Panel;
            txtTemplate.ForeColor = Theme.Text;
            txtCover.BackColor = Theme.Panel;
            txtCover.ForeColor = Theme.Text;
            btnDefault.BackColor = Theme.Panel;
            btnDefault.ForeColor = Theme.Text;
            btnDefault.FlatAppearance.BorderColor = Theme.Border;
            btnClearCover.BackColor = Theme.Panel;
            btnClearCover.ForeColor = Theme.Text;
            btnClearCover.FlatAppearance.BorderColor = Theme.Border;
            btnOk.BackColor = Theme.Accent;
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnOk.ForeColor = Color.White;
            btnCancel.BackColor = Theme.Panel;
            btnCancel.FlatAppearance.BorderColor = Theme.Border;
            btnCancel.ForeColor = Theme.Text;
            foreach (Control c in Controls) {
                if (c is Label l) l.ForeColor = (l.ForeColor == Theme.Dim) ? Theme.Dim : Theme.Text;
            }
        }
    }

    // ---------------- Help Form ----------------
    public class HelpForm : Form
    {
        public HelpForm()
        {
            Text = "使用帮助";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(760, 640);
            MinimumSize = new Size(760, 640);

            var txt = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                BackColor = Color.White,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Text = "视频重命名工具 - 使用帮助\n\n" +
                    "[基本操作]\n" +
                    "1. 拖入视频文件或文件夹到导入窗口\n" +
                    "2. 如需封面，可拖入一张图片或为每个视频选帧\n" +
                    "3. 底部模板栏可自定义命名格式，输入\"默认\"恢复\n" +
                    "4. 点\"开始处理\"重命名所有视频\n\n" +
                    "[选帧封面]\n" +
                    "- 视频卡片右键 -> \"选帧封面\"打开选帧窗口\n" +
                    "- 拖动滑轨或输入时间定位帧，实时预览\n" +
                    "- 键盘 ←/→ 步进，点击滑轨空白处跳转\n" +
                    "- 点击预览图可用默认播放器播放视频\n" +
                    "- 按确定写入封面，按 Esc 退出\n\n" +
                   "[删除封面]\n" +
                   "- 底部\"删除封面\"按钮：为所有视频提取首帧作为封面\n" +
                   "- 同时清除旧的封面流，解决封面不一致问题\n\n" +
                    "[模板变量]\n" +
                    "{name}   原文件名（不含扩展名）\n" +
                    "{ext}    扩展名\n" +
                    "{size}   文件大小（如 12.3MB）\n" +
                    "{resolution} 分辨率（如 1080p、4K、FHD）\n" +
                    "{duration} 时长（如 01:30）\n\n" +
                    "含 {name} 时以模板为主名，不含时以原名为前缀\n\n" +
                    "[右键菜单]\n" +
                    "点\"右键菜单\"按钮将视频重命名加入文件夹/视频右键菜单\n" +
                    "在文件夹/视频上右键即可批量处理\n\n" +
                    "[工具依赖]\n" +
                    "- ffprobe.exe：读取视频信息（分辨率、时长、内嵌封面）\n" +
                    "- ffmpeg.exe：提取帧、写入封面\n" +
                    "请将工具放在程序同目录下\n\n" +
                    "[快捷键]\n" +
                    "Esc - 关闭对话框/取消\n" +
                    "Enter - 确认\n\n" +
                    "[常见问题]\n" +
                    "Q: 为什么封面写入失败？\n" +
                    "A: 请关闭播放器或预览窗格后重试，确保 ffmpeg.exe 在程序目录下\n\n" +
                    "Q: 百度相册封面显示不对？\n" +
                    "A: 用\"删除封面\"重新处理，会清除旧封面流\n\n" +
                    "Q: 命名后找不到文件？\n" +
                    "A: 检查模板是否含 {name}，不含时以原名为前缀追加"
            };
            var btnClose = new Button { Text = "关闭", DialogResult = DialogResult.OK, Width = 80, Height = 32, Location = new Point(640, 560), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            Controls.Add(txt); Controls.Add(btnClose);
            AcceptButton = btnClose;
        }
    }

    // ---------------- Sponsor Form ----------------
    public class SponsorForm : Form
    {
        public SponsorForm()
        {
            Text = "赞助开发者";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(460, 420);
            MinimumSize = new Size(460, 420);

            var lbl = new Label
            {
                Text = "视频重命名是一款免费工具\n\n如果觉得好用，欢迎赞助支持：",
                Location = new Point(30, 30),
                Size = new Size(400, 70),
                Font = new Font("Microsoft YaHei UI", 10f),
                ForeColor = Theme.Text
            };

            var lnkGitHub = new LinkLabel 
            { 
                Text = "GitHub Sponsors", 
                Location = new Point(30, 120), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold), 
                LinkColor = Theme.Gold 
            };
            lnkGitHub.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lnkAlipay = new LinkLabel 
            { 
                Text = "支付宝 扫码赞助", 
                Location = new Point(30, 170), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f), 
                LinkColor = Theme.Gold 
            };
            lnkAlipay.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lnkWechat = new LinkLabel 
            { 
                Text = "微信 扫码赞助", 
                Location = new Point(30, 220), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f), 
                LinkColor = Theme.Gold 
            };
            lnkWechat.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lblNote = new Label 
            { 
                Text = "(点击链接将跳转到 GitHub Sponsors 页面)", 
                Location = new Point(30, 275), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Dim 
            };

            var btnClose = new Button { Text = "关闭", DialogResult = DialogResult.OK, Width = 80, Height = 32, Location = new Point(340, 340) };

            Controls.AddRange(new Control[] { lbl, lnkGitHub, lnkAlipay, lnkWechat, lblNote, btnClose });
            AcceptButton = btnClose;
        }
    }

    // ---------------- ToggleButton ----------------
    public class ToggleButton : Button
    {
        bool on;
        public bool On { get { return on; } set { on = value; Invalidate(); } }

        public ToggleButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = ClientRectangle;
            int h = r.Height - 4;
            int w = r.Width - 4;
            using (SolidBrush bg = new SolidBrush(on ? Theme.Accent : Theme.Border))
            using (SolidBrush knob = new SolidBrush(Color.White))
            {
                g.FillRoundedRectangle(bg, r.X + 2, r.Y + 2, w, h, h / 2);
                int kx = on ? r.Right - h - 4 : r.X + 4;
                g.FillEllipse(knob, kx, r.Y + 2, h, h);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            on = !on;
            Invalidate();
            base.OnClick(e);
        }
    }

    // Extension method for rounded rectangle
    public static class GraphicsExtensions
    {
        public static void FillRoundedRectangle(this Graphics g, Brush brush, int x, int y, int w, int h, int r)
        {
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(x, y, r, r, 180, 90);
            path.AddArc(x + w - r, y, r, r, 270, 90);
            path.AddArc(x + w - r, y + h - r, r, r, 0, 90);
            path.AddArc(x, y + h - r, r, r, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }
}

// ---------------- COM Interop ----------------
static class NativeConstants
{
    public const uint SIGDN_FILESYSPATH = 0x80058000;
    public const int FOS_ALLOWMULTISELECT = 0x00000008;
    public const int FOS_FORCEFILESYSTEM = 0x00000040;
    public const int FOS_FILEMUSTEXIST = 0x00001000;
    public const int FOS_PATHMUSTEXIST = 0x00000800;
    public const int FOS_PICKFOLDERS = 0x00000020;
}

[ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
public class FileOpenDialogRCW { }

[ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileDialog
{
    [PreserveSig] int Show(IntPtr parent);
    [PreserveSig] int SetFileTypes(uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
    [PreserveSig] int SetFileTypeIndex(uint iFileType);
    [PreserveSig] int GetFileTypeIndex(out uint piFileType);
    [PreserveSig] int Advise([MarshalAs(UnmanagedType.IUnknown)] object pfde, out uint pdwCookie);
    [PreserveSig] int Unadvise(uint dwCookie);
    [PreserveSig] int SetOptions(uint fos);
    [PreserveSig] int GetOptions(out uint pfos);
    [PreserveSig] int SetDefaultFolder(IShellItem psi);
    [PreserveSig] int SetFolder(IShellItem psi);
    [PreserveSig] int GetFolder(out IShellItem ppsi);
    [PreserveSig] int GetCurrentSelection(out IShellItem ppsi);
    [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
    [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
    [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
    [PreserveSig] int GetResult(out IShellItem ppsi);
    [PreserveSig] int AddPlace(IShellItem psi, uint fdap);
    [PreserveSig] int SetDefaultSaveFolder(IShellItem psi);
    [PreserveSig] int Close(int hr);
    [PreserveSig] int SetClientGuid(ref Guid guid);
    [PreserveSig] int ClearClientData();
    [PreserveSig] int SetFilter([MarshalAs(UnmanagedType.IUnknown)] object pFilter);
}

[ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOpenDialog : IFileDialog
{
    [PreserveSig] new int Show(IntPtr parent);
    [PreserveSig] new int SetFileTypes(uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
    [PreserveSig] new int SetFileTypeIndex(uint iFileType);
    [PreserveSig] new int GetFileTypeIndex(out uint piFileType);
    [PreserveSig] new int Advise([MarshalAs(UnmanagedType.IUnknown)] object pfde, out uint pdwCookie);
    [PreserveSig] new int Unadvise(uint dwCookie);
    [PreserveSig] new int SetOptions(uint fos);
    [PreserveSig] new int GetOptions(out uint pfos);
    [PreserveSig] new int SetDefaultFolder(IShellItem psi);
    [PreserveSig] new int SetFolder(IShellItem psi);
    [PreserveSig] int GetResults(out IShellItemArray ppenum);
    [PreserveSig] int GetSelectedItems(out IShellItemArray ppsai);
}

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetParent(out IShellItem ppsi);
    [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
    [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
    [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
}

[ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItemArray
{
    [PreserveSig] int GetCount(out uint pdwNumItems);
    [PreserveSig] int GetItemAt(uint dwIndex, out IShellItem ppsi);
    [PreserveSig] int EnumItems(out object ppenum);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct COMDLG_FILTERSPEC { public string pszName; public string pszSpec; }

