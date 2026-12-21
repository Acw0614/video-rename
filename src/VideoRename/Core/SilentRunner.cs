using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VideoRename
{
    static class SilentRunner
    {
        public static int Process(List<string> paths)
        {
            var config = AppConfig.Load();
            var videos = new List<string>();
            var images = new List<string>();

            foreach (string p in paths)
            {
                if (Directory.Exists(p))
                {
                    foreach (string f in Directory.EnumerateFiles(p, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        string ext = Path.GetExtension(f).ToLower();
                        if (Media.VIDEO_EXT.Contains(ext)) videos.Add(f);
                        // 不自动拾取文件夹内的图片，只使用显式传入的图片参数
                    }
                }
                else
                {
                    string ext = Path.GetExtension(p).ToLower();
                    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
                    else if (Media.IMAGE_EXT.Contains(ext)) images.Add(p);
                }
            }

            if (videos.Count == 0)
            {
                Logger.Info("静默处理：未发现视频文件");
                return 2;
            }

            string cover = null;
            if (images.Count > 0)
                cover = images[0];
            else if (config.CoverImage.Length > 0 && File.Exists(config.CoverImage))
                cover = config.CoverImage;

            Logger.Info($"静默处理：视频 {videos.Count} 个，图片 {images.Count} 个，封面={cover ?? "无"}，模板={config.NameTemplate}");

            int ok = 0, fail = 0;
            // 封面图如果正好是某个视频的同名附属文件，会在改名时被搬走；
            // 后面的视频拿旧路径 SetCover 就会失败，所以每次都要先按"旧→新"清单解析一次。
            // 预检确认封面不是附属文件时各视频互不依赖，与界面批量一样 4 并行；
            // 是附属文件则保持串行，保住改名顺序依赖。
            var movedSidecars = new List<KeyValuePair<string, string>>();
            var movedLock = new object();
            void ProcessOne(int i)
            {
                string effectiveCover;
                lock (movedLock) { effectiveCover = SidecarFiles.ResolvePath(movedSidecars, cover); }
                RenameResult result = RenameService.ProcessFile(videos[i], config.NameTemplate, effectiveCover);
                if (result.movedSidecars != null)
                {
                    lock (movedLock) { movedSidecars.AddRange(result.movedSidecars); }
                }
                if (result.ok) Interlocked.Increment(ref ok);
                else Interlocked.Increment(ref fail);
            }
            if (cover == null || !SidecarFiles.AnyCoverIsSidecar(videos, new List<string> { cover }))
            {
                Parallel.For(0, videos.Count,
                    new ParallelOptions { MaxDegreeOfParallelism = 4 }, ProcessOne);
            }
            else
            {
                for (int i = 0; i < videos.Count; i++) ProcessOne(i);
            }
            // 默认封面路径可能被搬走了，同步回配置，否则下次启动设置里的封面会失效
            string resolvedDefault = SidecarFiles.ResolvePath(movedSidecars, config.CoverImage);
            if (!string.Equals(resolvedDefault, config.CoverImage, System.StringComparison.OrdinalIgnoreCase))
            {
                config.CoverImage = resolvedDefault;
                config.Save();
                Logger.Info($"静默处理：默认封面路径已随附属文件改名 -> {resolvedDefault}");
            }
            Logger.Info($"静默处理完成：成功 {ok}，失败 {fail}");
            return ok > 0 ? 0 : 1;
        }
    }
}
