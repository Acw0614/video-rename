using System.Collections.Generic;
using System.IO;
using System.Linq;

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
            for (int i = 0; i < videos.Count; i++)
            {
                RenameResult result = RenameService.ProcessFile(videos[i], config.NameTemplate, cover);
                if (result.ok) ok++;
                else fail++;
            }
            Logger.Info($"静默处理完成：成功 {ok}，失败 {fail}");
            return ok > 0 ? 0 : 1;
        }
    }
}
