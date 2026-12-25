using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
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

        private void RunAll()
        {
            // 作用范围与导出 GIF 一致：有选中视频只处理选中的，无选中处理全部。
            List<VideoItem> allVideos = items.Where((VideoItem it) => !it.isImage).ToList();
            List<VideoItem> videos = GetBatchScopeVideos();
            bool scopedToSelection = videos.Count != allVideos.Count;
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
            string scopeNote = scopedToSelection ? $"选中的 {videos.Count} 个视频" : $"{videos.Count} 个视频";
            SetStatus(coverMode ? $"正在替换封面并重命名{scopeNote}…" : $"正在重命名{scopeNote}…", Theme.Text);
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
                        // 封面配对：一张图给全部；图数等于全部视频数时按原列表位置一一对应
                        // （只处理选中子集时也不能错位）；图数等于本批视频数时按本批顺序对应。
                        string text2 = images.Count == 1 ? images[0]
                            : images.Count == allVideos.Count ? images[allVideos.IndexOf(v)]
                            : images.Count == videos.Count ? images[i]
                            : null;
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
                        v.path = renameResult.newPath;
                        v.name = Path.GetFileName(renameResult.newPath);
                        SyncSidecarReferences(renameResult.movedSidecars, movedSidecars);
                        // 状态刷新与缩略图重抽同一趟 UI 投递（原来两次，还多做一次 RefreshMeta）。
                        // 注意顺序：先更新 v.path 再投递，RefreshMeta/StartThumb 读到的才是新路径。
                        UpdateStatus(v, msg, (renameResult.sidecarIssues != null && renameResult.sidecarIssues.Count > 0) ? Theme.Gold : Theme.Ok, refreshThumb: coverMode);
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
                if (!coverMode || !SidecarFiles.AnyCoverIsSidecar(videos.Select(v => v.path), images))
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
        /// 按书签标记批量导出 GIF。范围：有选中卡片只处理选中的，没选中处理全部；
        /// 只算带同名 .pbf 的视频。弹窗填筛选词与标记点前后秒数（记住上次输入），
        /// 全部 GIF 落同一个输出文件夹（默认第一个视频同目录 gif 子文件夹，
        /// 弹窗可改、只对本次有效），2MB 内尽量大。
        /// </summary>
        private void ExportGifs()
        {
            if (batchRunning) return;
            List<CardControl> scope = cards.Any(c => c.Selected)
                ? cards.Where(c => c.Selected).ToList()
                : cards.ToList();
            List<string> videos = scope
                .Select(c => c.Item)
                .Where(it => it != null && !it.isImage)
                .Select(it => it.path)
                .Where(p => Bookmark.FindForVideo(p) != null)
                .ToList();
            if (videos.Count == 0)
            {
                SetStatus(scope.Count == 0 ? "没有视频文件" : "所选视频没有书签文件（.pbf），无法按标记导出", Theme.Err);
                return;
            }

            using (var form = new GifExportForm(videos, config.GifFilter, config.GifBeforeSeconds, config.GifAfterSeconds))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                config.GifFilter = form.Filter;
                config.GifBeforeSeconds = form.BeforeSeconds;
                config.GifAfterSeconds = form.AfterSeconds;
                config.Save();

                string outputDir = form.OutputDir;
                GifExportService.GifPlan plan = GifExportService.PlanJobs(videos, form.Filter, outputDir);
                List<GifExportService.GifJob> jobs = plan.Jobs;
                if (jobs.Count == 0)
                {
                    if (plan.SkippedExistingCount > 0)
                        SetStatus($"筛选到的 {plan.SkippedExistingCount} 个 GIF 已存在，已全部跳过", Theme.Ok);
                    else
                        SetStatus("筛选后没有标记，未生成 GIF", Theme.Err);
                    return;
                }

                double before = form.BeforeSeconds;
                double after = form.AfterSeconds;
                SetRunButtonState(running: true);
                SetStatus($"正在导出 GIF… 0/{jobs.Count}", Theme.Text);
                _ = Task.Run(() =>
                {
                    int ok = 0, oversizeSkipped = 0, failed = 0, done = 0;
                    int existingSkipped = plan.SkippedExistingCount;
                    // GIF 是 CPU 重编码 + 解码吃内存，不像流复制/I/O 批量那样能开 4 并行；
                    // 2 并行保机器不卡，批量速度靠单条编码本身快。
                    Parallel.ForEach(jobs,
                        new ParallelOptions { MaxDegreeOfParallelism = 2 },
                        job =>
                        {
                            GifExportService.GifResult r = GifExportService.ExportOne(job, before, after);
                            if (r.Success) Interlocked.Increment(ref ok);
                            else if (r.ExistingSkipped) Interlocked.Increment(ref existingSkipped);
                            else if (r.OversizeSkipped) Interlocked.Increment(ref oversizeSkipped);
                            else
                            {
                                Interlocked.Increment(ref failed);
                                Logger.Warn($"GIF 导出失败：{job.VideoPath} 标记「{job.MarkName}」@{job.MarkSeconds:F1}s {r.Error}");
                            }
                            int d = Interlocked.Increment(ref done);
                            SetStatus($"正在导出 GIF… {d}/{jobs.Count}", Theme.Text);
                        });

                    SetRunButtonState(running: false);
                    string summary = $"GIF 导出完成：成功 {ok}";
                    if (existingSkipped > 0) summary += $"，跳过已存在 {existingSkipped}";
                    if (oversizeSkipped > 0) summary += $"，超 2MB 跳过 {oversizeSkipped}";
                    if (failed > 0) summary += $"，失败 {failed}（详见日志）";
                    summary += $"，在 {outputDir}";
                    SetStatus(summary, failed == 0 ? Theme.Ok : Theme.Err);
                });
            }
        }


        /// <summary>
        /// 附属文件（书签/字幕/图片）跟着视频改名之后，把所有"记住了旧路径"的地方同步过去：
        /// 累积表（后续视频的封面路径靠它解析）、默认封面配置、图片卡片。
        /// 漏掉哪一处，哪一处就指向一个已经不存在的文件。
        /// 线程约定：累积表在调用线程同步更新（批量循环的下一轮立刻要用）；
        /// 其余全部投递到 UI 线程执行，避免与 AddFiles / 移除卡片 并发增删 items 打架。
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

            // 其余状态（items / cards / config）的读写方都在 UI 线程（AddFiles、移除卡片、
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
            // 作用范围与开始处理/导出 GIF 一致：有选中只重置选中，无选中全部。
            List<VideoItem> videos = GetBatchScopeVideos();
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
            SetStatus(HasSelectedVideos() ? $"正在重置选中的 {videos.Count} 个视频封面…" : "正在重置所有视频封面…", Theme.Text);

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
                            UpdateStatus(v, "封面已重置", Theme.Ok, refreshThumb: true);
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


        // 选帧/剪辑入口共用：取 ffmpeg（缺失弹框）+ 视频时长。OpenFramePicker 原来还多调一次 FindTool。
        private bool TryGetFfmpegAndDuration(VideoItem v, string featureName, out string ffmpeg, out double totalSeconds)
        {
            ffmpeg = Media.FindTool("ffmpeg.exe");
            totalSeconds = 0.0;
            if (ffmpeg == null)
            {
                MessageBox.Show(featureName + "需要 ffmpeg.exe（请放到本程序同目录）", "淮 · Video Rename", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return false;
            }
            string ffprobe = Media.FindTool("ffprobe.exe");
            if (ffprobe != null)
            {
                double? num = MediaMetadata.ReadDurationSeconds(ffprobe, v.path);
                if (num.HasValue) totalSeconds = num.Value;
            }
            return true;
        }

        // 剪辑/合并输出路径：原名 + 后缀；目标已存在时返回 false，绝不覆盖。
        // 产物路径：超长时 OutputPath 会截短主名（PotPlayer 读不了 >259 字符的
        // 同名 .pbf），shortened 供状态栏说明，免得用户找不到产物。
        private static bool TryBuildOutputPath(string sourcePath, string suffix, out string outPath, out bool shortened)
        {
            outPath = OutputPath.Build(sourcePath, suffix, out shortened);
            return !File.Exists(outPath);
        }


        public void OpenFramePicker(VideoItem v)
        {
            if (!TryGetFfmpegAndDuration(v, "选帧封面", out string ffmpeg, out double totalSeconds)) return;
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
                        UpdateStatus(v, "帧封面已更新", Theme.Ok, refreshThumb: true);
                        SetRunButtonState(running: false);
                        SetStatus("帧封面已更新", Theme.Ok);
                        return;
                    }
                    SetRunButtonState(running: false);
                    SetStatus("帧封面写入失败: " + Media.LastError, Theme.Err);
                }
            });
        }


        // 无损剪辑：多段另存为「原名_trimmed.ext」，书签随内容平移后写到产物旁。
        public void OpenCut(VideoItem v)
        {
            if (!TryGetFfmpegAndDuration(v, "无损剪辑", out string ffmpeg, out double totalSeconds)) return;
            // 诊断用：总时长标签曾被裁成裸「总时长」，先确认传进去的 totalSeconds 到底是多少。
            Logger.Info($"剪辑打开：{Path.GetFileName(v.path)} 总时长={totalSeconds:F3}s");
            using CutForm cutForm = new CutForm(v.path, totalSeconds, ffmpeg);
            if (cutForm.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            if (!TryBuildOutputPath(v.path, "_trimmed", out string outPath, out bool nameShortened))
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
                    // 书签按实际切点平移（起点已吸附关键帧），不用请求段。
                    SyncTrimBookmarks(v.path, outPath, r.ActualSegments ?? cutForm.Segments);
                    // 剪切/concat 不带封面：把源视频封面补回产物（选帧封面别剪没了）。
                    int coverCopy = Media.CopyCoverTo(v.path, outPath);
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        string shortNote = nameShortened ? "（文件名过长已缩短，书签才能绑定）" : "";
                        if (coverCopy < 0)
                            SetStatus("剪辑完成：" + Path.GetFileName(outPath) + shortNote + "，但封面复制失败", Theme.Gold);
                        else
                            SetStatus("剪辑完成：" + Path.GetFileName(outPath) + shortNote + (coverCopy > 0 ? "（封面已保留）" : ""), Theme.Ok);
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
        // 选中含图片时 coverImagePath 非空：图片不进拼接，合并成功后
        // 用现有 SetCover 把它嵌入为合并后视频的封面。
        public void OpenMergeCut(List<string> videoPaths, VideoItem target, string coverImagePath = null)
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
            if (!TryBuildOutputPath(target.path, "_merged", out string outPath, out bool nameShortened))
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
                    // 选中含图片：把图片嵌入为合并后视频的封面（复用开始处理
                    // 写封面同一套 SetCover）。封面失败不推翻合并结果，
                    // 状态栏单独报封面失败，合并产物保留。
                    bool coverOk = true;
                    string coverError = null;
                    if (!string.IsNullOrEmpty(coverImagePath))
                    {
                        coverOk = Media.SetCover(outPath, coverImagePath);
                        if (!coverOk)
                        {
                            coverError = Media.LastError;
                            Logger.Warn($"合并封面嵌入失败：{coverError}");
                        }
                    }
                    else if (videos.Count > 0)
                    {
                        // 没带图片时保留第一个视频的封面（拼接同样不带封面）。
                        int coverCopy = Media.CopyCoverTo(videos[0], outPath);
                        if (coverCopy < 0)
                        {
                            coverOk = false;
                            coverError = Media.LastError;
                            Logger.Warn($"合并封面复制失败：{coverError}");
                        }
                        else if (coverCopy > 0)
                        {
                            coverImagePath = videos[0]; // 复用下方「封面已嵌入」文案
                        }
                    }
                    UiThread.InvokeAsync(this, delegate
                    {
                        SetRunButtonState(running: false);
                        // 参数不一致走了重编码：说清楚「合并完成但重新编码过」，
                        // 别让用户以为还是无损拼接。
                        string note = r.ReEncoded && !string.IsNullOrEmpty(r.Note)
                            ? "（" + r.Note + "，已重新编码）"
                            : string.Empty;
                        if (nameShortened) note += "（文件名过长已缩短，书签才能绑定）";
                        if (string.IsNullOrEmpty(coverImagePath))
                            SetStatus("合并完成：" + Path.GetFileName(outPath) + note, Theme.Ok);
                        else if (coverOk)
                            SetStatus("合并完成：" + Path.GetFileName(outPath) + note + "（封面已嵌入）", Theme.Ok);
                        else
                            SetStatus("合并完成：" + Path.GetFileName(outPath) + note +
                                "，但封面嵌入失败" +
                                (string.IsNullOrEmpty(coverError) ? "" : "：" + coverError),
                                Theme.Gold);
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
                // 先只找书签：没有任何视频带书签时直接返回——不用给每个视频发一次时长探针
                // （累计偏移只有在有书签要平移时才需要；原来无书签也要白探 N 次）。
                var bookmarked = new Dictionary<string, List<Bookmark.Entry>>();
                foreach (string vp in videos)
                {
                    string pbf = Bookmark.FindForVideo(vp);
                    if (pbf == null) continue;
                    List<Bookmark.Entry> entries = Bookmark.Read(pbf);
                    if (entries != null && entries.Count > 0) bookmarked[vp] = entries;
                }
                if (bookmarked.Count == 0) return;
                List<Bookmark.Entry> kept = new List<Bookmark.Entry>();
                double cumulative = 0.0;
                foreach (string vp in videos)
                {
                    if (bookmarked.TryGetValue(vp, out var entries))
                    {
                        foreach (Bookmark.Entry e in entries)
                        {
                            Bookmark.Entry s = Bookmark.ShiftForMerge(e, cumulative);
                            if (s != null) { kept.Add(s); }
                        }
                    }
                    if (ffprobe != null)
                    {
                        double? d = MediaMetadata.ReadDurationSeconds(ffprobe, vp);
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
            string arguments = $"-hide_banner -loglevel error -y -threads 1 -ss {arg} -i \"{video}\" -frames:v 1 -q:v 2 \"{text2}\"";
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
