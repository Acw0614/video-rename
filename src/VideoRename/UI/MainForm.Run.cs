using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using VideoRename;

namespace VideoRename
{
    internal partial class MainForm : Form
    {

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
                for (int i = 0; i < videos.Count; i++)
                {
                    VideoItem v = videos[i];
                    string text = "";
                    if (coverMode)
                    {
                        string text2 = ((images.Count == 1) ? images[0] : ((images.Count == videos.Count) ? images[i] : null));
                        text2 = SidecarFiles.ResolvePath(movedSidecars, text2);
                        if (text2 == null)
                        {
                            UpdateStatus(v, "封面：图片数量需为1或等于视频数", Theme.Err);
                            num2++;
                            continue;
                        }
                        if (!Media.SetCover(v.path, text2))
                        {
                            UpdateStatus(v, "封面替换失败，跳过重命名", Theme.Err);
                            num2++;
                            continue;
                        }
                        text = "封面已更新";
                    }
                    RenameResult renameResult = RenameOne(v.path, template);
                    if (renameResult.ok)
                    {
                        num++;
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
                        num2++;
                        UpdateStatus(v, string.Format("{0} → {1}", (text.Length > 0) ? (text + "，但") : "", renameResult.msg), Theme.Err);
                    }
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
            accumulated?.AddRange(moved);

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
                for (int i = 0; i < videos.Count; i++)
                {
                    VideoItem v = videos[i];
                    try
                    {
                        string frameErr;
                        string tmpFrame = ExtractFrame(v.path, 0.5, out frameErr);

                        if (tmpFrame == null)
                        {
                            fail++;
                            UpdateStatus(v, "提取画面失败: " + frameErr, Theme.Err);
                            continue;
                        }

                    bool success = Media.SetCover(v.path, tmpFrame);

                        try { File.Delete(tmpFrame); } catch { }

                        if (success)
                        {
                            ok++;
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
                            fail++;
                            UpdateStatus(v, "封面写入失败", Theme.Err);
                        }
                    }
                    catch (Exception ex)
                    {
                        fail++;
                        UpdateStatus(v, "失败: " + ex.Message, Theme.Err);
                    }
                }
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


        private string ExtractFrame(string video, double sec, out string err)
        {
            err = null;
            string text = Media.FindTool("ffmpeg.exe");
            if (text == null)
            {
                err = "未找到 ffmpeg.exe";
                return null;
            }
            string text2 = Path.Combine(Path.GetTempPath(), $"vframe_{Process.GetCurrentProcess().Id}_{Environment.TickCount}.jpg");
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
