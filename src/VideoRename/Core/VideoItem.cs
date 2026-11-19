using System.Collections.Generic;
using System.Drawing;

namespace VideoRename
{
    public class RenameResult
    {
        public bool ok;
        public string msg;
        public string newPath;
        // 跟随主文件一起改名的附属文件（书签/字幕/图片）：旧路径 -> 新路径。
        // 调用方（界面）用它同步自己记住的封面路径与图片卡片路径，防止指向已消失的文件。
        public List<KeyValuePair<string, string>> movedSidecars;
        // 没跟上的附属文件名（目标已存在、被占用等）；界面据此提示，不静默。
        public List<string> sidecarIssues;
    }

    public class VideoItem
    {
        public string path, name, status; public Color statusColor;
        public bool isImage;
    }
}