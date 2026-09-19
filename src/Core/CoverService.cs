namespace VideoRename
{
    public static class CoverService
    {
        public delegate string ExtractFrameHandler(string video, out string error);

        public static bool SetCover(string videoPath, string imagePath, string ffprobeOverride = null, string ffmpegOverride = null)
            => Media.SetCover(videoPath, imagePath, ffprobeOverride, ffmpegOverride);

        public static int RestoreAllCovers(System.Collections.Generic.IEnumerable<string> videos, Media.ExtractFrameHandler extractFrame, string ffprobeOverride = null, string ffmpegOverride = null)
            => Media.RestoreAllCovers(videos, extractFrame, ffprobeOverride, ffmpegOverride);
    }
}
