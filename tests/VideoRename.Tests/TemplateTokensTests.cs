using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    public class TemplateTokensTests
    {
        [Fact]
        public void ToTemplate_KeepsResolutionPAndResolutionLevelDistinct()
        {
            Assert.Equal("{size}-{resolutionP}-{resolution}-{duration}", TemplateTokens.ToTemplate("大小-清晰度P-清晰度等级-时长"));
            Assert.Equal("大小-清晰度P-清晰度等级-时长", TemplateTokens.ToDisplay("{size}-{resolutionP}-{resolution}-{duration}"));
        }

        [Fact]
        public void NormalizeTemplate_UsesResolutionPForDefaultShortForm()
        {
            Assert.Equal("{size}-{resolutionP}-{duration}", TemplateTokens.NormalizeTemplate("{size}-{resolution}-{duration}"));
        }

        [Fact]
        public void NormalizeTemplate_UsesResolutionPForLegacyBracketedDefault()
        {
            Assert.Equal("{size}-{resolutionP}-{duration}", TemplateTokens.NormalizeTemplate("[{size}-{resolution}-{duration}]"));
        }

        [Fact]
        public void ToDisplay_MapsFramesToken_AndMenuShowsIt()
        {
            Assert.Equal("帧数", TemplateTokens.ToDisplay("{frames}"));
            Assert.Contains("帧数", TemplateTokens.GetFieldLabels());
            Assert.Equal("帧率", TemplateTokens.ToDisplay("{fps}"));
            Assert.Contains("帧率", TemplateTokens.GetFieldLabels());
        }
    }
}
