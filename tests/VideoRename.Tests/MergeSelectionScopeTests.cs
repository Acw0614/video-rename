using System.Collections.Generic;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    // 合并范围：选中视频进拼接，选中图片不进拼接、第一张作封面。
    public class MergeSelectionScopeTests
    {
        [Fact]
        public void VideosAndImage_ImageBecomesCoverNotInConcat()
        {
            var scope = MainForm.MergeSelectionScope(new[]
            {
                ("cover.jpg", true, true),
                ("a.mp4", false, true),
                ("b.mp4", false, true),
            });
            Assert.Equal(new[] { "a.mp4", "b.mp4" }, scope.Videos);
            Assert.Equal("cover.jpg", scope.CoverImage);
        }

        [Fact]
        public void MultipleImages_FirstInListOrderWins()
        {
            var scope = MainForm.MergeSelectionScope(new[]
            {
                ("a.mp4", false, true),
                ("first.png", true, true),
                ("second.png", true, true),
                ("b.mp4", false, true),
            });
            Assert.Equal(new[] { "a.mp4", "b.mp4" }, scope.Videos);
            Assert.Equal("first.png", scope.CoverImage);
        }

        [Fact]
        public void NoImageSelected_CoverIsNull()
        {
            var scope = MainForm.MergeSelectionScope(new[]
            {
                ("cover.jpg", true, false),
                ("a.mp4", false, true),
                ("b.mp4", false, true),
            });
            Assert.Equal(new[] { "a.mp4", "b.mp4" }, scope.Videos);
            Assert.Null(scope.CoverImage);
        }

        [Fact]
        public void UnselectedIgnored_OrderPreserved()
        {
            var scope = MainForm.MergeSelectionScope(new[]
            {
                ("b.mp4", false, true),
                ("skip.mp4", false, false),
                ("a.mp4", false, true),
            });
            Assert.Equal(new[] { "b.mp4", "a.mp4" }, scope.Videos);
            Assert.Null(scope.CoverImage);
        }

        [Fact]
        public void OnlyImageSelected_NoVideos()
        {
            var scope = MainForm.MergeSelectionScope(new[]
            {
                ("cover.jpg", true, true),
                ("a.mp4", false, false),
            });
            Assert.Empty(scope.Videos);
            Assert.Equal("cover.jpg", scope.CoverImage);
        }
    }
}
