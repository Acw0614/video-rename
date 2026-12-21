using System;
using System.IO;

namespace VideoRename
{
    public static class RenameService
    {
        public static RenameResult ProcessFile(string videoPath, string template, string coverPath = null, string ffprobeOverride = null, string ffmpegOverride = null)
        {
            if (string.IsNullOrWhiteSpace(videoPath))
            {
                Logger.Warn("重命名失败：视频路径为空");
                return new RenameResult { ok = false, msg = "视频路径为空" };
            }

            Logger.Info($"开始重命名：{Path.GetFileName(videoPath)} 模板={template} 封面={coverPath ?? "无"}");

            // 非 MKV 封面写入要 ffprobe 流映射，改名模板要元数据时两者共用一次探测；
            // 模板不需要元数据则不预探，SetCover 自己探流信息即可。
            (int Width, int Height, double? Duration, long? Frames, double? Fps, bool MetaOk)? precomputedMeta = null;
            if (coverPath != null)
            {
                bool coverOk;
                bool isMkv = string.Equals(Path.GetExtension(videoPath), ".mkv", StringComparison.OrdinalIgnoreCase);
                if (!isMkv && MediaNaming.TemplateNeedsMetadata(template))
                {
                    string ffprobe = ffprobeOverride ?? Media.FindTool("ffprobe.exe");
                    MediaMetadata.ProbeInfo probe = ffprobe == null
                        ? null
                        : MediaMetadata.ReadProbeInfo(ffprobe, videoPath);
                    if (probe != null)
                    {
                        string mapArgs = MediaMetadata.GetStreamMappingArgs(probe.Streams, out int coverIndex);
                        precomputedMeta = probe.NameMetadata;
                        coverOk = Media.SetCover(videoPath, coverPath, ffprobeOverride, ffmpegOverride,
                            mapArgs, coverIndex, hasPrecomputedMap: true);
                    }
                    else
                    {
                        coverOk = Media.SetCover(videoPath, coverPath, ffprobeOverride, ffmpegOverride);
                    }
                }
                else
                {
                    coverOk = Media.SetCover(videoPath, coverPath, ffprobeOverride, ffmpegOverride);
                }
                if (!coverOk)
                {
                    Logger.Warn($"封面替换失败：{Path.GetFileName(videoPath)} -> {ErrorMessages.Friendly(Media.LastError)}");
                    return new RenameResult { ok = false, msg = "封面替换失败: " + ErrorMessages.Friendly(Media.LastError) };
                }
            }

            string newName = MediaNaming.BuildNewName(videoPath, template, out string skipMsg, ffprobeOverride, precomputedMeta);
            if (string.IsNullOrWhiteSpace(newName))
            {
                Logger.Warn($"重命名跳过：{Path.GetFileName(videoPath)} -> {skipMsg ?? "无法生成文件名"}");
                return new RenameResult { ok = false, msg = skipMsg ?? "无法生成文件名" };
            }

            Logger.Info($"生成新名称：{Path.GetFileName(videoPath)} -> {newName}");

            string directory = Path.GetDirectoryName(videoPath);
            string newPath = Path.Combine(directory, newName);
            if (newPath == videoPath)
            {
                Logger.Info($"文件名未变化，跳过：{videoPath}");
                return new RenameResult { ok = false, msg = "文件名未变化" };
            }
            if (File.Exists(newPath))
            {
                Logger.Warn($"重命名失败：目标文件已存在 -> {newPath}");
                return new RenameResult { ok = false, msg = "目标文件已存在" };
            }

            try
            {
                // 用"不覆盖"的移动：批量改名是多线程并行，"先判断存在 → 再移动"不是原子的，
                // 两个源文件算出同一个目标名时会双双通过检查、后一个把前一个静默覆盖（丢数据）。
                // MoveWithoutOverwrite 由操作系统保证不覆盖，撞名时后一个干净地失败。
                if (!FileOperations.MoveWithoutOverwrite(videoPath, newPath, out string moveErr, attempts: 3, delayMs: 200))
                {
                    string friendly = moveErr == "目标文件已存在" ? "目标文件已存在" : "重命名失败: " + ErrorMessages.Friendly(moveErr);
                    Logger.Error($"重命名失败：{videoPath} -> {friendly}");
                    return new RenameResult { ok = false, msg = friendly };
                }
                Logger.Info($"重命名成功：{videoPath} -> {newPath}");

                // 主文件改名成功后才搬同名附属文件（书签/字幕/图片）：
                // 顺序反过来会出现"书签跟了名、视频没跟"的半截状态。
                // 附属文件失败不回滚主改名 —— 视频已按模板命名，只为书签退回去更让用户困惑。
                var result = new RenameResult { ok = true, newPath = newPath };
                try
                {
                    SidecarMoveResult side = SidecarFiles.MoveAlong(videoPath, newPath);
                    result.movedSidecars = side.Moved;
                    result.sidecarIssues = side.Issues;
                }
                catch (Exception sideEx)
                {
                    Logger.Warn($"附属文件处理异常：{sideEx.Message}");
                }
                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"重命名异常：{videoPath} -> {ex.Message}");
                return new RenameResult { ok = false, msg = "重命名失败: " + ex.Message };
            }
        }
    }
}