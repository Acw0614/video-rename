using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace VideoRename
{
    /// <summary>
    /// 同名附属文件：PotPlayer 书签（.pbf）、字幕、图片。
    ///
    /// 为什么书签必须跟着视频一起改名：实测解析 .pbf（UTF-16 文本 + 内嵌 JPEG 缩略），
    /// 内部不含视频的路径、文件名或任何哈希 —— PotPlayer 纯靠「同目录 + 同主文件名」
    /// 把书签绑到视频上。视频改名而书签不跟，书签就等于没了。
    ///
    /// 白名单不含任何视频扩展名：改 a.mp4 永远不会把 a.mkv 一起带走。
    /// 图片在名单内（用户要求同名封面图也跟着改）；「绝不覆盖」由 MoveAlong 把关。
    /// </summary>
    public static class SidecarFiles
    {
        // 附属文件重试间隔；与 FileOperations.RetryDelayMsOverride 同一思路，
        // 生产不动它，测试设成 1 毫秒，免得"注定失败"的用例白等。
        internal static int? RetryDelayMsOverride { get; set; }

        public static readonly string[] SIDECAR_EXT;

        static SidecarFiles()
        {
            var list = new List<string> { ".pbf", ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt" };
            list.AddRange(Media.IMAGE_EXT); // 图片也跟随（用户要求）；复用 IMAGE_EXT，不立第二份名单
            SIDECAR_EXT = list.ToArray();
        }

        /// <summary>找出与视频同目录、同主文件名（忽略大小写）的附属文件。</summary>
        public static List<string> Find(string videoPath)
        {
            if (string.IsNullOrWhiteSpace(videoPath)) return new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(videoPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return new List<string>();
                return FindIn(Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly),
                    Path.GetFileNameWithoutExtension(videoPath));
            }
            catch (Exception ex)
            {
                Logger.Warn($"附属文件扫描失败：{ex.Message}");
                return new List<string>();
            }
        }

        /// <summary>
        /// 在已枚举出的目录文件里找同主文件名的附属文件。
        /// 批量预检用：同一目录只枚举一次，多个视频共用这一份文件清单（Find 每调一次扫一遍目录）。
        /// </summary>
        internal static List<string> FindIn(IEnumerable<string> files, string stem)
        {
            var result = new List<string>();
            if (files == null || string.IsNullOrWhiteSpace(stem)) return result;
            foreach (string f in files)
            {
                if (!string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (SIDECAR_EXT.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    result.Add(f);
            }
            return result;
        }

        /// <summary>
        /// 并行预检：本批任一视频的附属文件里有没有封面图。
        /// 有 = 该视频改名会把封面图搬走，后续视频的封面路径依赖改名顺序，只能串行；
        /// 没有 = 各视频互不影响，可以并行。只读目录做判断，不动任何文件。
        /// 同一目录只枚举一次，多个视频共用文件清单。
        /// </summary>
        internal static bool AnyCoverIsSidecar(IEnumerable<string> videos, List<string> images)
        {
            if (videos == null || images == null || images.Count == 0) return false;
            var coverSet = new HashSet<string>(images, StringComparer.OrdinalIgnoreCase);
            var dirFiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string video in videos)
            {
                string dir = Path.GetDirectoryName(video);
                if (string.IsNullOrEmpty(dir)) continue;
                if (!dirFiles.TryGetValue(dir, out var files))
                {
                    files = new List<string>();
                    try
                    {
                        if (Directory.Exists(dir)) files.AddRange(Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly));
                    }
                    catch (Exception ex) { Logger.Warn($"附属文件扫描失败：{ex.Message}"); }
                    dirFiles[dir] = files;
                }
                foreach (string sidecar in FindIn(files, Path.GetFileNameWithoutExtension(video)))
                {
                    if (coverSet.Contains(sidecar)) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 把 oldVideoPath 的附属文件搬到 newVideoPath 的主文件名旁边。
        /// 目标名已存在时跳过并计入 Issues（绝不覆盖 —— 覆盖等于静默毁掉另一份书签）；
        /// 单个文件搬失败不影响其余，调用方拿 Issues 提示用户。
        /// 返回的 Moved 是「旧路径→新路径」清单：调用方（界面）必须拿它去同步
        /// 自己记住的封面路径 / 图片卡片路径 —— 附属文件是真被搬走的，引用会失效。
        /// </summary>
        /// <param name="attempts">单个文件的重试次数。后台批量用默认 3 次；
        /// 卡片改名跑在 UI 线程上，必须传 1 —— 重试的等待会把界面冻住，而被 PotPlayer
        /// 占用的书签也不会在这几百毫秒里放开，白等一场还卡界面。</param>
        public static SidecarMoveResult MoveAlong(string oldVideoPath, string newVideoPath, int attempts = 3)
        {
            var result = new SidecarMoveResult();
            List<string> sidecars = Find(oldVideoPath);
            if (sidecars.Count == 0) return result;

            string dir = Path.GetDirectoryName(newVideoPath);
            string newStem = Path.GetFileNameWithoutExtension(newVideoPath);
            int delay = RetryDelayMsOverride ?? 200;

            foreach (string old in sidecars)
            {
                string name = Path.GetFileName(old);
                string target = Path.Combine(dir, newStem + Path.GetExtension(old));
                if (File.Exists(target))
                {
                    result.Issues.Add(name);
                    Logger.Warn($"附属文件未跟随（目标已存在，不覆盖）：{name} -> {Path.GetFileName(target)}");
                    continue;
                }

                bool moved = false;
                Exception last = null;
                for (int attempt = 0; attempt < attempts && !moved; attempt++)
                {
                    try
                    {
                        if (!File.Exists(old))
                        {
                            // 上一次尝试其实已经完成（改动生效但异常抛出）才算成功，
                            // 文件凭空消失不算。
                            moved = File.Exists(target);
                            break;
                        }
                        File.Move(old, target);
                        moved = true;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        if (attempt < attempts - 1) Thread.Sleep(delay);
                    }
                }

                if (moved)
                {
                    result.Moved.Add(new KeyValuePair<string, string>(old, target));
                    Logger.Info($"附属文件已跟随改名：{name} -> {Path.GetFileName(target)}");
                }
                else
                {
                    result.Issues.Add(name);
                    Logger.Warn($"附属文件跟随失败：{name} -> {(last == null ? "文件已不存在" : last.GetType().Name + ": " + last.Message)}");
                }
            }
            return result;
        }

        /// <summary>在"旧路径→新路径"清单里查 path，命中就返回新路径。调用方用它同步自己记住的封面路径。</summary>
        public static string ResolvePath(List<KeyValuePair<string, string>> moved, string path)
        {
            if (moved == null || string.IsNullOrEmpty(path)) return path;
            foreach (KeyValuePair<string, string> kv in moved)
                if (string.Equals(path, kv.Key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            return path;
        }
    }

    public class SidecarMoveResult
    {
        public List<KeyValuePair<string, string>> Moved = new List<KeyValuePair<string, string>>();
        public List<string> Issues = new List<string>(); // 没跟上的文件名（含被跳过的）
    }
}
