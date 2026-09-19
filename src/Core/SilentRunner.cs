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
                        else if (Media.IMAGE_EXT.Contains(ext)) images.Add(f);
                    }
                }
                else
                {
                    string ext = Path.GetExtension(p).ToLower();
                    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
                    else if (Media.IMAGE_EXT.Contains(ext)) images.Add(p);
                }
            }

            if (videos.Count == 0) return 2;

            string cover = null;
            if (images.Count > 0)
                cover = images[0];
            else if (config.CoverImage.Length > 0 && File.Exists(config.CoverImage))
                cover = config.CoverImage;

            int ok = 0, fail = 0;
            for (int i = 0; i < videos.Count; i++)
            {
                string v = videos[i];
                if (cover != null)
                {
                    if (!Media.SetCover(v, cover)) { fail++; continue; }
                }
                string skip;
                string newName = Media.BuildNewName(v, config.NameTemplate, out skip);
                if (newName == null) { fail++; continue; }

                string newPath = Path.Combine(Path.GetDirectoryName(v), newName);
                if (newPath == v || File.Exists(newPath)) { fail++; continue; }

                try { File.Move(v, newPath); ok++; } catch { fail++; }
            }
            return ok > 0 ? 0 : 1;
        }
    }
}