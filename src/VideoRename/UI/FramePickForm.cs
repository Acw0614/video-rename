using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Threading;

namespace VideoRename
{

    public class FramePickForm : Form
    {
        TrackBar trackBar; 
        TimeInputControl txtTime;
        Label lblTotalDuration;
        Button btnOk;
        PictureBox picPreview;
        double totalSeconds;
        string videoPath;
        string ffmpegPath;
        public double Seconds { get; private set; }
        TableLayoutPanel mainLayout;
        volatile bool _closing;
        bool _stopped;
       bool _syncingTime;
        long _previewRequestId;
        string _previewStatus = string.Empty;
       System.Threading.CancellationTokenSource _currentPreviewProcessTokenSource;
       Process _currentPreviewProcess;
       Task _currentPreviewTask;
       readonly object _previewCacheLock = new object();
        // Cache for preview frames to reduce latency (key = milliseconds)
       Dictionary<int, Image> previewCache = new Dictionary<int, Image>();
       System.Windows.Forms.Timer _livePreviewUiTimer;
        // Picked frame as JPEG bytes (pipe mode)
        public byte[] PickedFrameBytes { get; private set; }
        private byte[] _lastPreviewBytes;
     bool _draggingTrackBar;
    const int _previewDragDelayTicks = 35;
    long _lastDragPreviewTicks;
    long _lastDragPreviewRequestId;
    int _dragPreviewRequestInFlight;
    System.Windows.Forms.Timer _typingPreviewTimer;
        // 合并式预览调度：新目标不再打断正在跑的那次生成（原实现每次都 Cancel 掉上一次），
        // 而是记下"目标已变"，等当前这次跑完立刻按最新目标补跑。
        // 否则按住 ↑ 微调毫秒时，每次调整都会取消上一次 → 预览永远生成不出来。
        int _previewBusy;
        int _previewDirty;
        long _previewGenerationSerial;
        // 已经真正画到界面上的最新请求号。用来做"渐进式刷新"：
        // 只要求比它新就画，而不是要求等于最新请求号。
        long _previewShownRequestId;
        const int _dragPreviewThrottleMs = 150;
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

          _typingPreviewTimer = new System.Windows.Forms.Timer { Interval = 150 };
          _typingPreviewTimer.Tick += (s, e) => { _typingPreviewTimer.Stop(); if (!_closing) SchedulePreview(); };

          _livePreviewUiTimer = new System.Windows.Forms.Timer { Interval = 50 };
           _livePreviewUiTimer.Tick += (s, e) =>
           {
              if (_closing || !_draggingTrackBar) { _livePreviewUiTimer.Stop(); return; }
               ShowNearestCachedFrame();
               // 拖动时定期生成新预览，避免取消正在进行的预览
               long nowTicks = DateTime.Now.Ticks;
               long elapsedMs = (nowTicks - _lastDragPreviewTicks) / 10000;
               if (elapsedMs >= _dragPreviewThrottleMs)
               {
                    long latestRequestId = Interlocked.Read(ref _previewRequestId);
                    int currentMs = SecondsToTrackValue(Seconds);
                    bool hasCachedCurrentFrame;
                    lock (_previewCacheLock)
                    {
                        hasCachedCurrentFrame = previewCache.ContainsKey(currentMs);
                    }
                    if ((latestRequestId != _lastDragPreviewRequestId || !hasCachedCurrentFrame) &&
                        Interlocked.CompareExchange(ref _dragPreviewRequestInFlight, 1, 0) == 0)
                    {
                        _lastDragPreviewTicks = nowTicks;
                        long requestId = Interlocked.Increment(ref _previewRequestId);
                        _lastDragPreviewRequestId = requestId;
                        StartPreviewGeneration(currentMs, true);
                        return;
                    }

                    _lastDragPreviewTicks = nowTicks;
               }
          };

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
                _draggingTrackBar = true;
               UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
               SchedulePreview();
               _livePreviewUiTimer.Start();
           };
            trackBar.ValueChanged += (s, e) => { 
                if (_syncingTime) return;
                SchedulePreview();
            };
            mainLayout.Controls.Add(trackBar, 0, 1);
            trackBar.TabStop = true;
            trackBar.MouseDown += (s, e) => {
                if (e.Button == MouseButtons.Left) {
                    if (e.Y < trackBar.Height / 2 - 10 || e.Y >= trackBar.Height / 2 + 10) return;
                    int pad = 12;
                    int tw = trackBar.Width - pad * 2;
                    if (tw > 0) {
                        _draggingTrackBar = true;
                        double ratio = Math.Max(0, Math.Min(1, (double)(e.X - pad) / tw));
                        int val = (int)(ratio * (trackBar.Maximum - trackBar.Minimum)) + trackBar.Minimum;
                        trackBar.Value = Math.Max(trackBar.Minimum, Math.Min(trackBar.Maximum, val));
                        UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                        SchedulePreview();
                       _livePreviewUiTimer.Start();
                   }
               }
           };
           trackBar.MouseMove += (s, e) => {
                if (_draggingTrackBar && e.Button == MouseButtons.Left) {
                    HandleTrackDragMove(e.X);
                }
            };
            trackBar.MouseUp += (s, e) => {
                if (_draggingTrackBar) {
               _draggingTrackBar = false;
               _livePreviewUiTimer.Stop();
               StartPreviewGeneration();
                }
            };
            trackBar.SmallChange = 5000;
            trackBar.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Left) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 5000);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Right) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 5000);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Up) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 100);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Down) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 100);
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
            
            txtTime = new TimeInputControl
            {
                Name = "时间输入",
                AccessibleName = "时间输入",
                AccessibleDescription = "输入时分秒和毫秒",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 4)
            };
            txtTime.ValueChanged += _ => ApplyTimeFromSingleField();
            // 回车 / 失焦代表"输入结束"，立刻出图，不再等防抖
            txtTime.ValueConfirmed += ApplyTimeFromSingleFieldNow;
            txtTime.Leave += (s, e) => ApplyTimeFromSingleFieldNow();

            void ApplyTimeFromSingleField()
            {
                double totalSec = Math.Min(txtTime.GetValue(), totalSeconds);
                SetTrackValue(totalSec);
                UpdateTimeDisplay(totalSec);
                // 先用缓存里最接近的一帧顶上，让界面有即时反应，精确帧随后补上
                if (!_draggingTrackBar) ShowNearestCachedFrame(2000);
                RestartTypingThrottle();
            }

            void ApplyTimeFromSingleFieldNow()
            {
                double totalSec = Math.Min(txtTime.GetValue(), totalSeconds);
                SetTrackValue(totalSec);
                UpdateTimeDisplay(totalSec);
                _typingPreviewTimer?.Stop();
                SchedulePreview();
            }

            // 节流而不是防抖：已经在计时就不重新开始。
            // 否则连续调整（按住 ↑）会把计时器无限推后，预览一次都不生成。
            void RestartTypingThrottle()
            {
                if (_typingPreviewTimer == null || _typingPreviewTimer.Enabled) return;
                _typingPreviewTimer.Start();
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
            btnOk.Click += (s, e) => { Seconds = txtTime.GetValue(); PickedFrameBytes = _lastPreviewBytes != null ? (byte[])_lastPreviewBytes.Clone() : null; StopPreview(); DialogResult = DialogResult.OK; Close(); };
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
            picPreview.Click += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(videoPath) { UseShellExecute = true }); } catch (Exception openEx) { Logger.Warn($"打开视频失败：{openEx.Message}"); } };
            var previewTip = new ToolTip();
            previewTip.SetToolTip(picPreview, "点击播放视频");

           AcceptButton = btnOk; 
            KeyPreview = true;
            KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Escape) { StopPreview(); DialogResult = DialogResult.Cancel; Close(); return; }
                if (txtTime.Focused) return;
                if (e.KeyCode == Keys.Left) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 5000);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Right) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 5000);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Up) {
                    trackBar.Value = Math.Min(trackBar.Maximum, trackBar.Value + 100);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                } else if (e.KeyCode == Keys.Down) {
                    trackBar.Value = Math.Max(trackBar.Minimum, trackBar.Value - 100);
                    UpdateTimeDisplay(TrackValueToSeconds(trackBar.Value));
                    SchedulePreview();
                    e.Handled = true;
                }
            };
           // Initialize time display
           UpdateTimeDisplay(0);
           
            // Set initial trackbar value
            trackBar.Value = 0;
           
            // Generate initial preview
            SchedulePreview();
            ApplyTheme();

            AttachFocusRelease(this);
        }

        // 点击不可聚焦区域（预览图、标签、面板间隙）时，把焦点从时间输入栏移开
        private void AttachFocusRelease(Control parent)
        {
            parent.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && txtTime != null && txtTime.Focused && trackBar != null)
                    trackBar.Focus();
            };
            foreach (Control child in parent.Controls)
            {
                if (!ReferenceEquals(child, txtTime))
                    AttachFocusRelease(child);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
           if (e.Button != MouseButtons.Left || trackBar == null)
               return;

            Rectangle trackScreenRect = trackBar.RectangleToScreen(trackBar.ClientRectangle);
            Point clickScreen = this.PointToScreen(e.Location);
            if (trackScreenRect.Contains(clickScreen))
            {
                _draggingTrackBar = true;
                Point pt = trackBar.PointToClient(clickScreen);
                HandleTrackDragMove(pt.X);
                _livePreviewUiTimer.Start();
            }
        }

       protected override void OnMouseMove(MouseEventArgs e)
       {
           base.OnMouseMove(e);
            if (_draggingTrackBar && e.Button == MouseButtons.Left && trackBar != null)
            {
                Point pt = trackBar.PointToClient(this.PointToScreen(e.Location));
                HandleTrackDragMove(pt.X);
            }
       }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_draggingTrackBar)
            {
               _draggingTrackBar = false;
               _livePreviewUiTimer.Stop();
               StartPreviewGeneration();
            }
            base.OnMouseUp(e);
        }

        private void HandleTrackDragMove(double trackRelativeX)
        {
            if (trackBar == null) return;
            int pad = 12;
            int tw = trackBar.Width - pad * 2;
            if (tw <= 0) return;
            double ratio = Math.Max(0, Math.Min(1, (trackRelativeX - pad) / tw));
            int ms = (int)(ratio * (trackBar.Maximum - trackBar.Minimum)) + trackBar.Minimum;
            ms = Math.Max(trackBar.Minimum, Math.Min(trackBar.Maximum, ms));
            SetTrackValue(ms / 1000.0);
            UpdateTimeDisplay(TrackValueToSeconds(ms));
            SchedulePreview();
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
            var cs = Interlocked.Exchange(ref _currentPreviewProcessTokenSource, null);
           if (cs != null) { try { cs.Cancel(); } catch { } }
          _livePreviewUiTimer?.Stop();
            _livePreviewUiTimer?.Dispose();
            _livePreviewUiTimer = null;
            _typingPreviewTimer?.Stop();
            _typingPreviewTimer?.Dispose();
            _typingPreviewTimer = null;
            var t = Interlocked.Exchange(ref _currentPreviewTask, null);
            if (t != null && !t.IsCompleted)
            {
                try { t.Wait(1500); } catch { }
            }
            lock (_previewCacheLock) {
                foreach (var kv in previewCache)
                {
                    try { kv.Value?.Dispose(); } catch { }
                }
                previewCache.Clear();
            }
            UiThread.InvokeAsync(picPreview, () => { picPreview.Image?.Dispose(); picPreview.Image = null; });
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
        private void UpdateSegmentColors()
        {
            txtTime?.Invalidate();
        }

       private void SchedulePreview()
       {
           if (_closing) return;

           if (_draggingTrackBar)
           {
               ShowNearestCachedFrame();
           }
           else
           {
               Interlocked.Increment(ref _previewRequestId);
               _previewStatus = "正在生成预览...";
               picPreview?.Invalidate();
               RequestPreviewGeneration();
           }
       }

       // 同一时刻最多只有一次生成在跑：期间来的请求只记下"目标已变"，
       // 等这次跑完再按最新目标补跑一次。避免互相取消导致的"预览永远出不来"。
       private void RequestPreviewGeneration()
       {
           if (_closing) return;
           if (Interlocked.CompareExchange(ref _previewBusy, 1, 0) != 0)
           {
               Interlocked.Exchange(ref _previewDirty, 1);
               return;
           }

           StartPreviewGeneration();
       }

      private void ShowNearestCachedFrame(int maxDistanceMs = int.MaxValue)
      {
          if (picPreview == null || !picPreview.IsHandleCreated) return;
          int targetMs = SecondsToTrackValue(Seconds);
          Bitmap snapshot = null;
          bool tooFar = false;
          lock (_previewCacheLock)
          {
              if (previewCache.Count > 0)
              {
                  int nearestKey = previewCache.Keys.OrderBy(k => Math.Abs(k - targetMs)).First();
                  // 打字微调时只接受"够近"的缓存帧；差太远宁可不换图，
                  // 免得画面突然跳到一段毫不相干的帧上。
                  if (Math.Abs(nearestKey - targetMs) > maxDistanceMs)
                  {
                      tooFar = true;
                  }
                  else if (previewCache.TryGetValue(nearestKey, out var nearest))
                  {
                      // 同 ShowPreviewImage：必须在缓存锁内复制，避免画到被淘汰释放的图
                      try { snapshot = new Bitmap(nearest); }
                      catch (Exception copyEx) { Logger.Warn($"预览图复制失败：{copyEx.Message}"); }
                  }
              }
          }
          if (snapshot != null)
          {
              UiThread.InvokeAsync(picPreview, () => {
                  if (_closing) { try { snapshot.Dispose(); } catch { } return; }
                  try
                  {
                      var old = picPreview.Image;
                      picPreview.Image = snapshot;
                      old?.Dispose();
                  }
                  catch (Exception thumbEx)
                  {
                      try { snapshot.Dispose(); } catch { }
                      Logger.Warn($"预览图刷新失败：{thumbEx.Message}");
                  }
             });
         }
         else if (!tooFar && _lastPreviewBytes != null && _lastPreviewBytes.Length > 0)
         {
             // 缓存为空时，使用最后一帧预览作为占位。
             // 注意：必须先在外层把位图复制出来，再交给 UI 队列——
             // 否则回调执行时 MemoryStream/Image 早已被 using 释放。
             try
             {
                 Bitmap placeholder = null;
                 using (var ms = new MemoryStream(_lastPreviewBytes))
                 {
                     using (var img = Image.FromStream(ms, false, false))
                     {
                         try { placeholder = new Bitmap(img); }
                         catch (Exception decodeEx) { Logger.Warn($"占位帧解码失败：{decodeEx.Message}"); }
                     }
                 }
                 if (placeholder == null) return;
                 UiThread.InvokeAsync(picPreview, () => {
                     if (_closing) { try { placeholder.Dispose(); } catch { } return; }
                     try
                     {
                         var old = picPreview.Image;
                         picPreview.Image = placeholder;
                         old?.Dispose();
                     }
                     catch (Exception placeholderEx)
                     {
                         try { placeholder.Dispose(); } catch { }
                         Logger.Warn($"占位预览刷新失败：{placeholderEx.Message}");
                     }
                 });
             }
             catch (Exception lastFrameEx) { Logger.Warn($"占位帧解码失败：{lastFrameEx.Message}"); }
         }
         else if (_draggingTrackBar)
         {
             // 拖动时缓存为空，不在此处生成预览，由定时器处理
             // 避免频繁取消正在进行的预览进程
         }
     }
       private void StartPreviewGeneration(int? targetMs = null, bool dragPreview = false)
        {
            long requestId = Interlocked.Read(ref _previewRequestId);
            long serial = Interlocked.Increment(ref _previewGenerationSerial);
            Interlocked.Exchange(ref _previewBusy, 1);

            var oldCs = Interlocked.Exchange(ref _currentPreviewProcessTokenSource, null);
            if (oldCs != null) { try { oldCs.Cancel(); } catch { } }
            var oldProcess = Interlocked.CompareExchange(ref _currentPreviewProcess, (Process)null, (Process)null);
            if (oldProcess != null) KillPreviewProcess(oldProcess);

            var tokenSource = new CancellationTokenSource();
            int requestedTargetMs = targetMs ?? SecondsToTrackValue(Seconds);
            bool useDragQuality = dragPreview || _draggingTrackBar;
            Task currentTask = Task.Run(
                () => PreviewFrameAsync(requestId, requestedTargetMs, useDragQuality, tokenSource.Token),
                CancellationToken.None);

            System.Threading.Interlocked.Exchange(ref _currentPreviewProcessTokenSource, tokenSource);
            Interlocked.Exchange(ref _currentPreviewTask, currentTask);

            if (dragPreview)
            {
                currentTask.ContinueWith(_ =>
                {
                    // Only the most recent drag request may clear the in-flight guard.
                    if (Interlocked.Read(ref _lastDragPreviewRequestId) == requestId)
                    {
                        Interlocked.Exchange(ref _dragPreviewRequestInFlight, 0);
                    }
                }, TaskScheduler.Default);
            }

            currentTask.ContinueWith(t =>
            {
                try
                {
                    if (_closing)
                    {
                        var oldCsToDispose = Interlocked.CompareExchange(ref _currentPreviewProcessTokenSource, null, tokenSource);
                        if (ReferenceEquals(oldCsToDispose, tokenSource))
                        {
                            Interlocked.Exchange(ref _currentPreviewTask, null);
                            oldCsToDispose.Dispose();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception previewEx)
                {
                    Logger.Warn($"预览帧任务异常：{previewEx.Message}");
                }
                finally
                {
                    // 只有"最新一次生成"结束时才释放占用，并把期间攒下的最新目标补跑一次。
                    if (Interlocked.Read(ref _previewGenerationSerial) == serial)
                    {
                        Interlocked.Exchange(ref _previewBusy, 0);
                        if (!_closing && Interlocked.Exchange(ref _previewDirty, 0) == 1)
                        {
                            RequestPreviewGeneration();
                        }
                    }
                }
            }, TaskScheduler.Default);
        }

private async Task PreviewFrameAsync(
            long requestId,
            int targetMs,
            bool useDragQuality,
            CancellationToken cancellationToken)
        {
            if (_closing || requestId != _previewRequestId) return;
            byte[] previewBytes = null;
            Process p = null;
            try {
                // Check cache first for instant preview
                Image cachedImage = null;
                lock (_previewCacheLock) {
                    previewCache.TryGetValue(targetMs, out cachedImage);
                }
                if (cachedImage != null) {
                    ShowPreviewImage(cachedImage, requestId);
                    return;
                }

                Image nearestCachedImage = null;
                lock (_previewCacheLock) {
                    if (previewCache.Count > 0) {
                        int nearestKey = previewCache.Keys.OrderBy(k => Math.Abs(k - targetMs)).First();
                        nearestCachedImage = previewCache[nearestKey];
                    }
                }
                if (nearestCachedImage != null) {
                    // 占位：先拿最接近的一帧顶上，让界面立刻有反应；精确帧下面再补。
                    ShowPreviewImage(nearestCachedImage, requestId, placeholder: true);
                }

                string secStr = TrackValueToSeconds(targetMs).ToString("0.###", CultureInfo.InvariantCulture);
                string args = useDragQuality
                    ? $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec png -vf \"scale=240:-2\" -threads 1 -q:v 5 -"
                    : $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec png -vf \"scale=480:-2\" -q:v 3 -";
                MediaProcessResult result = await MediaProcessRunner.RunAsync(
                    ffmpegPath,
                    args,
                    TimeSpan.FromSeconds(10),
                    captureStandardOutput: true,
                    captureStandardError: true,
                    cancellationToken: cancellationToken,
                    processStarted: process =>
                    {
                        p = process;
                        if (!cancellationToken.IsCancellationRequested &&
                            requestId == Interlocked.Read(ref _previewRequestId))
                        {
                            Interlocked.Exchange(ref _currentPreviewProcess, process);
                        }
                    });
                if (result.TimedOut || result.Canceled || result.ExitCode != 0)
                    return;

                previewBytes = result.StandardOutputBytes;

                if (previewBytes != null && previewBytes.Length > 0) {
                    // 过期结果同样进缓存：缓存按 targetMs 索引，存的本来就是那一时刻的帧，
                    // 不存在"对错"。让连续微调期间缓存持续长大，顶图才有素材。
                    // 但只有"当前最新目标"的那一帧才更新 _lastPreviewBytes —— 按"确定"时用它当封面。
                    bool isLatest = requestId == Interlocked.Read(ref _previewRequestId);
                    if (isLatest) _lastPreviewBytes = previewBytes;
                    using (var imgMs = new MemoryStream(previewBytes)) {
                        Image newImage = ImageFromStreamKeepAlive(imgMs);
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

                    if (isLatest) _previewStatus = string.Empty;
                }
} catch (Exception frameEx) { Logger.Warn($"预览帧生成失败：{frameEx.Message}"); }
                finally
                {
                    KillPreviewProcessIfCurrent(p);
                }
        }

        private static Image ImageFromStreamKeepAlive(MemoryStream ms)
        {
            using (var img = Image.FromStream(ms, false, false))
            {
                using (MemoryStream copy = new MemoryStream())
                {
                    img.Save(copy, System.Drawing.Imaging.ImageFormat.Jpeg);
                    return Image.FromStream(copy);
                }
            }
        }

        private void KillPreviewProcess(Process process)
        {
            try
            {
                if (process != null && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(500);
                }
            }
            catch
            {
            }
            finally
            {
                ClearCurrentPreviewProcess(process);
            }
        }

        private void ClearCurrentPreviewProcess(Process process)
        {
            if (process != null && ReferenceEquals(Interlocked.CompareExchange(ref _currentPreviewProcess, process, process), process))
            {
                Interlocked.Exchange(ref _currentPreviewProcess, null);
            }
        }

        private void KillPreviewProcessIfCurrent(Process process)
        {
            if (process == null) return;

            // A newer task may already own _currentPreviewProcess; never kill that one.
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _currentPreviewProcess, process, process), process))
            {
                return;
            }

            KillPreviewProcess(process);
        }

        // placeholder=true 表示这是"拿缓存里最近的旧帧先顶上"的占位图，
        // 它不是这个请求的最终结果：同一个请求号随后还会送来真正生成的那一帧。
        private void ShowPreviewImage(Image image, long requestId, bool placeholder = false)
        {
            if (picPreview == null || !picPreview.IsHandleCreated) return;
            // 渐进式刷新：只要比"已经画到界面上的那一次"新就画。
            // 原来要求严格等于最新请求号，导致按住 ↑ 连续微调时每个结果都被判过期丢弃 → 预览一直不动。
            long shownBefore = Interlocked.Read(ref _previewShownRequestId);
            if (requestId <= shownBefore) return;
            // 占位帧不能把请求号记成"已显示"：否则同一个请求真正的那一帧到达时
            // 会被 requestId <= shown 挡掉 → 预览停在旧帧上不动
            // （用户看到的就是"输入时间后预览不更新，得点到输入栏外再触发一次"）。
            if (!placeholder)
                Interlocked.Exchange(ref _previewShownRequestId, requestId);

            // image 通常来自 previewCache，随时可能被淘汰（缓存满 20 张）或关窗清理时 Dispose。
            // 旧版直接在 UI 回调里 new Bitmap(image)，一旦缓存先释放了它，
            // GDI+ 抛 "Parameter is not valid" 且发生在 UI 线程 → 未处理异常弹窗。
            // 现在在缓存锁内完成复制：源图被释放时最多丢一次刷新，不再崩溃。
            Bitmap snapshot = null;
            lock (_previewCacheLock)
            {
                try { if (image != null) snapshot = new Bitmap(image); }
                catch (Exception copyEx) { Logger.Warn($"预览图复制失败：{copyEx.Message}"); }
            }
            if (snapshot == null) return;

            UiThread.InvokeAsync(picPreview, () => {
                if (_closing) { try { snapshot.Dispose(); } catch { } return; }
                try
                {
                    var old = picPreview.Image;
                    picPreview.Image = snapshot;
                    old?.Dispose();
                }
                catch (Exception showEx)
                {
                    try { snapshot.Dispose(); } catch { }
                    Logger.Warn($"预览图刷新失败：{showEx.Message}");
                }
            });
        }

        internal static string BuildFrameExtractArgs(string videoPath, string secStr, int scaleWidth, int quality, bool singleThread = false)
        {
            string filterArg = scaleWidth > 0 ? $" -vf \"scale={scaleWidth}:-2\"" : "";
            string threads = singleThread ? " -threads 1" : "";
            return $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec png{filterArg}{threads} -q:v {quality} -";
        }

        // 会被塞进视频文件当封面的那一帧统一用 JPEG：体积约是 PNG 的七分之一，
        // 而且 MKV / MP4 与各类播放器都通吃。
        // 拖动时的预览不走这里 —— 预览用 PNG（无损、不涉及 YUV 范围问题），且永远不会被写进文件。
        // format=yuvj420p 是为了保证输出全范围 YUV；mjpeg 编码器要求这个。
        internal static string BuildCoverJpegArgs(string videoPath, string secStr, int quality = 2)
        {
            return $"-y -ss {secStr} -i \"{videoPath}\" -frames:v 1 -f image2pipe -vcodec mjpeg -vf \"format=yuvj420p\" -q:v {quality} -";
        }
        internal static double ClampSeekSeconds(double totalSeconds, double seek)
        {
            if (totalSeconds <= 0)
                return 0;

            double minSeek = 0.05;
            double maxSeek = totalSeconds < 0.08 ? totalSeconds : totalSeconds - 0.08;
            if (maxSeek < minSeek)
                maxSeek = minSeek;

            return Math.Clamp(seek, minSeek, maxSeek);
        }
        public async Task<byte[]> ExtractHighQualityFrameAsync(double sec)
        {
            double clampedSec = ClampSeekSeconds(totalSeconds, sec);
            string secStr = clampedSec.ToString("0.###", CultureInfo.InvariantCulture);
            // 原分辨率、最高质量，管道输出 JPEG（封面用）
            string args = BuildCoverJpegArgs(videoPath, secStr);
            MediaProcessResult result = await MediaProcessRunner.RunAsync(
                ffmpegPath,
                args,
                TimeSpan.FromSeconds(30),
                captureStandardOutput: true,
                captureStandardError: true);
            if (result.TimedOut || result.Canceled || result.ExitCode != 0)
                return null;

            return result.StandardOutputBytes;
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
            
            txtTime.SetValue(value);
           
           string durationText = totalSeconds > 0 ? FormatTime(totalSeconds) : "未知";
           if (lblTotalDuration != null)
               lblTotalDuration.Text = "总时长: " + durationText;
           
           SetTrackValue(value);
           Seconds = value;
        }
    }
}




