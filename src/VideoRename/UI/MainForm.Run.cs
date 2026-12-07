using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoRename;

namespace VideoRename
{
    internal partial class MainForm : Form
    {
        // 批量并行度上限：SetCover 是整文件拷贝（I/O 为主），并行太多会在机械硬盘上互相拖慢，
        // 在 SSD 上也受带宽封顶；4 是保守值，够吃满常见家用盘又不至于把磁盘队列打爆。
        private const int MaxBatchParallelism = 4;

        // 批量并行时多线程共用 movedSidecars：ResolvePath 的读与 AddRange 的写必须互斥，
        // 否则 List 内部数组会被并发改坏。串行时锁无竞争。锁不改变"累积表在调用线程更新"的约定。
        private readonly object _movedSidecarsLock = new object();

        /// <summary>
        /// 并行预检：本批任一视频的附属文件里有没有封面图。
        /// 有 = 该视频改名会把封面图搬走，后续视频的封面路径依赖改名顺序，只能串行；
        /// 没有 = 各视频的改名互不影响，可以并行。只读目录做判断，不动任何文件。
        /// </summary>
        private static bool AnyCoverIsSidecar(List<VideoItem> videos, List<string> images)
        {
            if (images == null || images.Count == 0) return false;
            var coverSet = new HashSet<string>(images, StringComparer.OrdinalIgnoreCase);
            foreach (VideoItem v in videos)
            {
                foreach (string sidecar in SidecarFiles.Find(v.path))
                {
                    if (coverSet.Contains(sidecar)) return true;
                }
            }
            return false;
        }

        private void RunAll()
        {
            List<VideoItem> videos = items.Where((VideoItem it) => !it.isImage).ToList();
            if (videos.Count == 0)
            {
                SetStatus("没有视频文件", Theme.Err);
                return;
            }
            List<string> images = (from it in items
                where it.isImage
                select it.path).ToList();
            bool coverMode = images.Count > 0;
            if (!coverMode && config.CoverImage.Length > 0 && File.Exists(config.CoverImage))
            {
                coverMode = true;
                images.Add(config.CoverImage);
            }
            // 模板字符串必须在 UI 线程先取快照：下面 Task.Run 的循环会反复用它，
            // 在后台循环里读 tplBox.Template 是跨线程摸 UI；而且批量中途改模板会漏进批次，
            // 同一次运行改出两种名字。拍下快照，整轮用同一个模板。
            string template = tplBox.Template;
            SaveConfig();
            SetRunButtonState(running: true);
            SetStatus(coverMode ? "正在替换封面并重命名…" : "正在重命名…", Theme.Text);
            _ = Task.Run(() =>
            {
                int num = 0;
                int num2 = 0;
                // 累积"旧路径→新路径"：封面图被当附属文件搬走后，images 里记的还是旧路径，
                // 每次取封面都要先过这张表，否则第二个视频开始就 SetCover 找不到文件。
                List<KeyValuePair<string, string>> movedSidecars = new List<KeyValuePair<string, string>>();

                // 单个视频的全部工作（封面+改名+附属文件同步）：串行与并行共用同一份逻辑，
                // 计数用 Interlocked、累积表用锁，所以两种模式下都正确。
                void ProcessOneVideo(int i)
                {
                    VideoItem v = videos[i];
                    string text = "";
                    if (coverMode)
                    {
                        string text2 = ((images.Count == 1) ? images[0] : ((images.Count == videos.Count) ? images[i] : null));
                        lock (_movedSidecarsLock) { text2 = SidecarFiles.ResolvePath(movedSidecars, text2); }
                        if (text2 == null)
                        {
                            UpdateStatus(v, "封面：图片数量需为1或等于视频数", Theme.Err);
                            Interlocked.Increment(ref num2);
                            return;
                        }
                        if (!Media.SetCover(v.path, text2))
                        {
                            UpdateStatus(v, "封面替换失败，跳过重命名", Theme.Err);
                            Interlocked.Increment(ref num2);
                            return;
                        }
                        text = "封面已更新";
                    }
                    RenameResult renameResult = RenameOne(v.path, template);
                    if (renameResult.ok)
                    {
                        Interlocked.Increment(ref num);
                        string msg = ((text.Length > 0) ? $"{text} → 已重命名" : "已重命名");
                        if (renameResult.sidecarIssues != null && renameResult.sidecarIssues.Count > 0)
                        {
                            // 改名成功了，但书签/字幕没跟上 —— 必须说出来：PotPlayer 靠同名认书签，
                            // 不说就是"看起来一切正常、书签静默失效"。
                            msg += $"，但附属文件未跟随：{string.Join("、", renameResult.sidecarIssues)}";
                        }
                        UpdateStatus(v, msg, (renameResult.sidecarIssues != null && renameResult.sidecarIssues.Count > 0) ? Theme.Gold : Theme.Ok);
                        v.path = renameResult.newPath;
                        v.name = Path.GetFileName(renameResult.newPath);
                        bool withCover = coverMode;
                        SyncSidecarReferences(renameResult.movedSidecars, movedSidecars);
                        try
                        {
                            UiThread.InvokeAsync(this, delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        card.RefreshMeta();
                                        if (withCover)
                                        {
                                            StartThumb(v, card);
                                        }
                                    }
                                }
                            });
                        }
                        catch (Exception updateEx)
                        {
                            Logger.Warn($"卡片状态刷新失败：{updateEx.Message}");
                        }
                    }
                    else
                    {
                        Interlocked.Increment(ref num2);
                        UpdateStatus(v, string.Format("{0} → {1}", (text.Length > 0) ? (text + "，但") : "", renameResult.msg), Theme.Err);
                    }
                }

                // 并行预检：只要有任何一张封面图是本批任一视频的附属文件，
                // 该视频改名就会把封面图搬走，后续视频的封面路径依赖改名顺序——必须串行。
                // 预检通过时各视频互不依赖，并行跑（SetCover 是整文件拷贝，I/O 为主）。
                if (!coverMode || !AnyCoverIsSidecar(videos, images))
                {
                    Parallel.ForEach(Enumerable.Range(0, videos.Count),
                        new ParallelOptions { MaxDegreeOfParallelism = MaxBatchParallelism },
                        ProcessOneVideo);
                }
                else
                {
                    for (int i = 0; i < videos.Count; i++) ProcessOneVideo(i);
                }

                SetRunButtonState(running: false);
                SetStatus($"完成：成功 {num}，失败 {num2}", (num2 == 0) ? Theme.Ok : Theme.Err);
            });
        }


        /// <summary>
        /// 附属文件（书签/字幕/图片）跟着视频改名之后，把所有"记住了旧路径"的地方同步过去：
        /// 累积表（后续视频的封面路径靠它解析）、默认封面配置、图片卡片。
        /// 漏掉哪一处，哪一处就指向一个已经不存在的文件。
        /// 线程约定：累积表在调用线程同步更新（批量循环的下一轮立刻要用）；
        /// 其余全部投递到 UI 线程执行，避免与 AddFiles / RemoveCard 并发增删 items 打架。
        /// </summary>
        /// <param name="moved">本次搬迁的「旧路径→新路径」清单</param>
        /// <param name="accumulated">整轮运行的累积表（封面路径靠它解析）；卡片改名传 null</param>
        internal void SyncSidecarReferences(List<KeyValuePair<string, string>> moved, List<KeyValuePair<string, string>> accumulated = null)
        {
            if (moved == null || moved.Count == 0) return;
            // accumulated 累积表只有批量后台线程读写，必须在调用线程同步更新：
            // 下一轮视频取封面路径要靠它解析，推迟到 UI 线程就会落后于循环。
            // 并行批量时多线程同时 AddRange/ResolvePath，用同一把锁互斥（仍在调用线程执行，不改约定）。
            lock (_movedSidecarsLock) { accumulated?.AddRange(moved); }

            // 其余状态（items / cards / config）的读写方都在 UI 线程（AddFiles、RemoveCard、
            // ConfigForm），而本方法通常从后台线程调来 —— List 不是线程安全的，
            // 后台遍历 items 会和并发的增删互踩，所以全部投递到 UI 线程做。
            UiThread.InvokeAsync(this, delegate
            {
                try
                {
                    if (moved.Any(kv => string.Equals(config.CoverImage, kv.Key, StringComparison.OrdinalIgnoreCase)))
                    {
                        config.CoverImage = SidecarFiles.ResolvePath(moved, config.CoverImage);
                        config.Save();
                        Logger.Info($"默认封面路径已随附属文件改名：{config.CoverImage}");
                    }

                    foreach (VideoItem it in items.Where((VideoItem it) => it.isImage).ToList())
                    {
                        string resolved = SidecarFiles.ResolvePath(moved, it.path);
                        if (!string.Equals(resolved, it.path, StringComparison.OrdinalIgnoreCase))
                        {
                            it.path = resolved;
                            it.name = Path.GetFileName(resolved);
                            foreach (CardControl card in cards)
                            {
                                if (card.Item == it)
                                {
                                    card.RefreshMeta();
                                }
                            }
                        }
                    }
                }
                catch (Exception syncEx)
                {
                    Logger.Warn($"附属文件路径同步失败：{syncEx.Message}");
                }
            });
        }


        private void RestoreAllCovers()
        {
            List<VideoItem> videos = items.Where((VideoItem it) => !it.isImage).ToList();
            if (videos.Count == 0)
            {
                SetStatus("没有视频文件", Theme.Err);
                return;
            }

            string ffmpeg = Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                SetStatus("未找到 ffmpeg.exe，无法重置封面", Theme.Err);
                return;
            }

            SetRunButtonState(running: true);
            SetStatus("正在重置所有视频封面…", Theme.Text);

            _ = Task.Run(() =>
            {
                int ok = 0, fail = 0;

                // 单个视频的重置封面：各视频互不依赖（临时帧名已用 Guid，不会撞），可以并行。
                void RestoreOneVideo(int i)
                {
                    VideoItem v = videos[i];
                    try
                    {
                        string frameErr;
                        string tmpFrame = ExtractFrame(v.path, 0.5, out frameErr);

                        if (tmpFrame == null)
                        {
                            Interlocked.Increment(ref fail);
                            UpdateStatus(v, "提取画面失败: " + frameErr, Theme.Err);
                            return;
                        }

                    bool success = Media.SetCover(v.path, tmpFrame);

                        try { File.Delete(tmpFrame); } catch { }

                        if (success)
                        {
                            Interlocked.Increment(ref ok);
                            UpdateStatus(v, "封面已重置", Theme.Ok);
                            UiThread.InvokeAsync(this, delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        StartThumb(v, card);
                                    }
                                }
                            });
                        }
                        else
                        {
                            Interlocked.Increment(ref fail);
                            UpdateStatus(v, "封面写入失败", Theme.Err);
                        }
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref fail);
                        UpdateStatus(v, "失败: " + ex.Message, Theme.Err);
                    }
                }

                Parallel.ForEach(Enumerable.Range(0, videos.Count),
                    new ParallelOptions { MaxDegreeOfParallelism = MaxBatchParallelism },
                    RestoreOneVideo);

                SetRunButtonState(running: false);
                SetStatus($"完成：成功 {ok}，失败 {fail}", (fail == 0) ? Theme.Ok : Theme.Err);
            });
        }


        public void RestoreSingleCover(VideoItem v, CardControl card)
        {
            string ffmpeg = Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                SetStatus("未找到 ffmpeg.exe，无法删除封面", Theme.Err);
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    string ffprobe = Media.FindTool("ffprobe.exe");
                    int coverIdx = -1;
                    if (ffprobe != null)
                    {
                        coverIdx = Media.FindCoverStreamIndex(ffprobe, v.path);
                    }

                    if (coverIdx < 0)
                    {
                        UpdateStatus(v, "无内嵌封面可恢复", Theme.Dim);
                        return;
                    }

                    string tmp = v.path + ".tmp_restore.mp4";
                    string args = string.Format("-y -i \"{0}\" -map 0 -c copy -disposition:{1} attached_pic \"{2}\"", v.path, coverIdx, tmp);
                    MediaProcessResult result = MediaProcessRunner.Run(
                        ffmpeg,
                        args,
                        TimeSpan.FromMinutes(30));
                    if (result.TimedOut || result.Canceled || result.ExitCode != 0)
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                        UpdateStatus(v, result.TimedOut ? "恢复超时" : "恢复失败", Theme.Err);
                        return;
                    }

                    if (File.Exists(tmp))
                    {
                        File.Delete(v.path);
                        File.Move(tmp, v.path);
                        UpdateStatus(v, "原始封面已恢复", Theme.Ok);
                        UiThread.InvokeAsync(this, delegate
                        {
                            StartThumb(v, card);
                        });
                    }
                    else
                    {
                        UpdateStatus(v, "恢复失败", Theme.Err);
                    }
                }
                catch (Exception ex)
                {
                    UpdateStatus(v, "恢复失败: " + ex.Message, Theme.Err);
                }
            });
        }


        public void OpenFramePicker(VideoItem v)
        {
            if (Media.FindTool("ffmpeg.exe") == null)
            {
                MessageBox.Show("选帧封面需要 ffmpeg.exe（请放到本程序同目录）", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return;
            }
            string text = Media.FindTool("ffprobe.exe");
            double totalSeconds = 0.0;
            if (text != null)
            {
                double? num = Media.ReadDurationSeconds(text, v.path);
                if (num.HasValue)
                {
                    totalSeconds = num.Value;
                }
            }
            string ffmpeg = Media.FindTool("ffmpeg.exe");
            using FramePickForm framePickForm = new FramePickForm(v.name, totalSeconds, v.path, ffmpeg);
            if (framePickForm.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            double sec = framePickForm.Seconds;

            SetRunButtonState(running: true);
            SetStatus($"正在从「{v.name}」提取帧…", Theme.Text);
            _ = Task.Run(() =>
            {
                string text2 = null;
                string err = null;
                // Extract high-quality frame matching what the user saw in preview
                try
                {
                    byte[] hi = framePickForm.ExtractHighQualityFrameAsync(sec).GetAwaiter().GetResult();
                    if (hi != null && hi.Length > 0)
                    {
                        text2 = SaveTempJpeg(hi);
                    }
                    else
                    {
                        err = "提取高质量帧失败";
                    }
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
                if (text2 == null)
                {
                    SetRunButtonState(running: false);
                    SetStatus($"取帧失败: {err}", Theme.Err);
                }
                else
                {
                    bool flag = false;
                    try
                    {
                        flag = Media.SetCover(v.path, text2);
                    }
                    finally
                    {
                        try
                        {
                            File.Delete(text2);
                        }
                        catch
                        {
                        }
                    }
                    if (flag)
                    {
                        UpdateStatus(v, "帧封面已更新", Theme.Ok);
                        SetRunButtonState(running: false);
                        SetStatus("帧封面已更新", Theme.Ok);
                        try
                        {
                            UiThread.InvokeAsync(this, delegate
                            {
                                foreach (CardControl card in cards)
                                {
                                    if (card.Item == v)
                                    {
                                        StartThumb(v, card);
                                    }
                                }
                            });
                            return;
                        }
                        catch
                        {
                            return;
                        }
                    }
                    SetRunButtonState(running: false);
                    SetStatus("帧封面写入失败: " + Media.LastError, Theme.Err);
                }
            });
        }


        // 无损剪辑：多段另存为「原名_trimmed.ext」，书签随内容平移后写到产物旁。
        public void OpenCut(VideoItem v)
        {
            string ffmpeg = Media.FindTool("ffmpeg.exe");
            if (ffmpeg == null)
            {
                MessageBox.Show("无损剪辑需要 ffmpeg.exe（请放到本程序同目录）", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return;
            }
            string ffprobe = Media.FindTool("ffprobe.exe");
            double totalSeconds = 0.0;
            if (ffprobe != null)
            {
                double? num = Media.ReadDurationSeconds(ffprobe, v.path);
                if (num.HasValue)
                {
                    totalSeconds = num.Value;
                }
            }
            // 诊断用：总时长标签曾被裁成裸「总时长」，先确认传进去的 totalSeconds 到底是多少。
            Logger.Info($"剪辑打开：{Path.GetFileName(v.path)} 总时长={totalSeconds:F3}s ffprobe={(ffprobe == null ? "未找到" : "已找到")}");
            using CutForm cutForm = new CutForm(v.path, totalSeconds, ffmpeg);
            if (cutForm.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            string dir = Path.GetDirectoryName(v.path);
            if (string.IsNullOrEmpty(dir)) { dir = "."; }
            string ext = Path.GetExtension(v.path);
            string outPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(v.path) + "_trimmed" + ext);
            if (File.Exists(outPath))
            {
                SetStatus("剪辑输出已存在，未覆盖：" + Path.GetFileName(outPath), Theme.Err);
                return;
            }
            SetRunButtonState(running: true);
            SetStatus($"正在剪辑「{v.name}」…", Theme.Text);
            _ = Task.Run(() =>
            {
                try
                {
                    TrimService.TrimResult r = TrimService.CutAndConcat(v.path, cutForm.Segments, outPath);
                    if (!r.Success)
                    {
                        UiThread.InvokeAsync(this, delegate
                        {
                            SetRunButtonState(running: false);
                            SetStatus("剪辑失败：" + r.Error, Theme.Err);
                        });
                        return;
                    }
                    SyncTrimBookmarks(v.path, outPath, cutForm.Segments);
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        SetStatus("剪辑完成：" + Path.GetFileName(outPath), Theme.Ok);
                    });
                }
                catch (Exception ex)
                {
                    Logger.Warn($"剪辑失败：{ex.Message}");
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        SetStatus("剪辑失败：" + ex.Message, Theme.Err);
                    });
                }
            });
        }

        // 剪辑后把原视频的 .pbf 书签按段平移，写到剪辑产物旁（原名_trimmed.pbf）。
        // 被剪掉区域（首段之前/段间隙/末段之后）的书签由 ShiftForTrim 返回 null 自然剔除；
        // 原视频没有书签则不动。
        private void SyncTrimBookmarks(string videoPath, string outVideoPath, List<Segment> segments)
        {
            try
            {
                string pbf = Bookmark.FindForVideo(videoPath);
                if (pbf == null) { return; }
                List<Bookmark.Entry> entries = Bookmark.Read(pbf);
                if (entries == null || entries.Count == 0) { return; }
                List<Bookmark.Entry> kept = new List<Bookmark.Entry>();
                foreach (Bookmark.Entry e in entries)
                {
                    Bookmark.Entry s = Bookmark.ShiftForTrim(e, segments);
                    if (s != null) { kept.Add(s); }
                }
                if (kept.Count == 0) { return; }
                string dir = Path.GetDirectoryName(outVideoPath);
                if (string.IsNullOrEmpty(dir)) { dir = "."; }
                Bookmark.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(outVideoPath) + ".pbf"), kept);
            }
            catch (Exception ex)
            {
                Logger.Warn($"书签平移失败：{ex.Message}");
            }
        }

        // 多视频合并：另存为「目标名_merged.ext」，书签按累计时长整体后移。
        public void OpenMergeCut(List<string> videoPaths, VideoItem target)
        {
            if (Media.FindTool("ffmpeg.exe") == null)
            {
                MessageBox.Show("视频合并需要 ffmpeg.exe（请放到本程序同目录）", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return;
            }
            // 合并至少要两个不同的视频：去重后不足两个直接提示，不开合并窗。
            // （之前拖拽合并 1 个也照开，就是这个缺口。）
            List<string> unique = videoPaths.Distinct().ToList();
            if (unique.Count < 2)
            {
                SetStatus("请先选中至少两个视频再合并", Theme.Err);
                return;
            }
            using CutForm cutForm = new CutForm(unique);
            if (cutForm.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            List<string> videos = cutForm.Videos;
            if (videos == null || videos.Count < 2)
            {
                SetStatus("合并至少需要两个视频", Theme.Err);
                return;
            }
            string dir = Path.GetDirectoryName(target.path);
            if (string.IsNullOrEmpty(dir)) { dir = "."; }
            string ext = Path.GetExtension(target.path);
            string outPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(target.path) + "_merged" + ext);
            if (File.Exists(outPath))
            {
                SetStatus("合并输出已存在，未覆盖：" + Path.GetFileName(outPath), Theme.Err);
                return;
            }
            SetRunButtonState(running: true);
            SetStatus($"正在合并 {videos.Count} 个视频…", Theme.Text);
            _ = Task.Run(() =>
            {
                try
                {
                    TrimService.TrimResult r = TrimService.MergeVideos(videos, outPath);
                    if (!r.Success)
                    {
                        UiThread.InvokeAsync(this, delegate
                        {
                            SetRunButtonState(running: false);
                            SetStatus("合并失败：" + r.Error, Theme.Err);
                        });
                        return;
                    }
                    SyncMergeBookmarks(videos, outPath);
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        SetStatus("合并完成：" + Path.GetFileName(outPath), Theme.Ok);
                    });
                }
                catch (Exception ex)
                {
                    Logger.Warn($"合并失败：{ex.Message}");
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        SetStatus("合并失败：" + ex.Message, Theme.Err);
                    });
                }
            });
        }

        // 合并后把各源视频的书签按累计时长整体平移，写到合并产物旁（原名_merged.pbf）。
        private void SyncMergeBookmarks(List<string> videos, string outVideoPath)
        {
            try
            {
                string ffprobe = Media.FindTool("ffprobe.exe");
                List<Bookmark.Entry> kept = new List<Bookmark.Entry>();
                double cumulative = 0.0;
                foreach (string vp in videos)
                {
                    string pbf = Bookmark.FindForVideo(vp);
                    if (pbf != null)
                    {
                        List<Bookmark.Entry> entries = Bookmark.Read(pbf);
                        if (entries != null)
                        {
                            foreach (Bookmark.Entry e in entries)
                            {
                                Bookmark.Entry s = Bookmark.ShiftForMerge(e, cumulative);
                                if (s != null) { kept.Add(s); }
                            }
                        }
                    }
                    if (ffprobe != null)
                    {
                        double? d = Media.ReadDurationSeconds(ffprobe, vp);
                        if (d.HasValue) { cumulative += d.Value; }
                    }
                }
                if (kept.Count == 0) { return; }
                string dir = Path.GetDirectoryName(outVideoPath);
                if (string.IsNullOrEmpty(dir)) { dir = "."; }
                Bookmark.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(outVideoPath) + ".pbf"), kept);
            }
            catch (Exception ex)
            {
                Logger.Warn($"合并书签平移失败：{ex.Message}");
            }
        }


        private string ExtractFrame(string video, double sec, out string err)
        {
            err = null;
            string text = Media.FindTool("ffmpeg.exe");
            if (text == null)
            {
                err = "未找到 ffmpeg.exe";
                return null;
            }
            // 临时帧名用 Guid：并行批量时多线程同时抽帧，TickCount 只有约 15ms 粒度，两个线程
            // 很容易撞上同一个名字互相覆盖；Guid 不会撞（SaveTempJpeg 同款做法）。
            string text2 = Path.Combine(Path.GetTempPath(), $"vframe_{Guid.NewGuid():N}.jpg");
            string arg = sec.ToString("0.###", CultureInfo.InvariantCulture);
            string arguments = $"-y -ss {arg} -i \"{video}\" -frames:v 1 -q:v 2 \"{text2}\"";
            try
            {
                MediaProcessResult result = MediaProcessRunner.Run(
                    text,
                    arguments,
                    TimeSpan.FromMinutes(2),
                    captureStandardError: true);
                if (result.TimedOut || result.Canceled || result.ExitCode != 0 || !File.Exists(text2))
                {
                    err = result.TimedOut ? "提取超时" : "提取失败";
                    try
                    {
                        File.Delete(text2);
                    }
                    catch
                    {
                    }
                    return null;
                }
                return text2;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                try
                {
                    File.Delete(text2);
                }
                catch
                {
                }
                return null;
            }
        }


        private static string SaveTempJpeg(byte[] jpeg)
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"vc_cover_{Guid.NewGuid():N}.jpg");
            File.WriteAllBytes(tmp, jpeg);
            return tmp;
        }


        private RenameResult RenameOne(string file, string template)
        {
            // template 是 RunAll 在 UI 线程拍的快照；这里跑在后台，不再回读 tplBox
            RenameResult serviceResult = RenameService.ProcessFile(file, template);
            return new RenameResult
            {
                ok = serviceResult.ok,
                newPath = serviceResult.newPath,
                msg = serviceResult.ok ? "→ 已重命名" : serviceResult.msg,
                // 这两个字段丢了，封面路径和图片卡片就会指向已经不存在的文件
                movedSidecars = serviceResult.movedSidecars,
                sidecarIssues = serviceResult.sidecarIssues
            };
        }
    }
}
