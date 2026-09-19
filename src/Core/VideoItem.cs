using System.Drawing;

namespace VideoRename
{
    public class RenameResult { public bool ok; public string msg; public string newPath; }

    public class VideoItem
    {
        public string path, name, status; public Color statusColor;
        public bool isImage, hasCover;
        public int width, height; public double duration;
        public string resolution, size, durationStr;
    }
}