using System;
using System.IO;
using System.Text.Json;
using VideoRename;
using Xunit;

namespace VideoRename.Tests
{
    public class AppConfigTests : IDisposable
    {
        private readonly string _dir;

        public AppConfigTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "VideoRename.ConfigTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [Fact]
        public void Load_PrefersConfigNextToExecutable()
        {
            string primary = Path.Combine(_dir, "app", "config.json");
            string legacy = Path.Combine(_dir, "legacy", "config.json");
            WriteConfig(primary, "primary-template");
            WriteConfig(legacy, "legacy-template");

            AppConfig config = AppConfig.Load(primary, legacy);

            Assert.Equal("primary-template", config.NameTemplate);
        }

        [Fact]
        public void Load_WhenPrimaryMissing_MigratesLegacyConfig()
        {
            string primary = Path.Combine(_dir, "app", "config.json");
            string legacy = Path.Combine(_dir, "legacy", "config.json");
            WriteConfig(legacy, "legacy-template");

            AppConfig config = AppConfig.Load(primary, legacy);

            Assert.Equal("legacy-template", config.NameTemplate);
            Assert.True(File.Exists(primary));
            Assert.Equal("legacy-template", JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(primary)).NameTemplate);
        }

        [Fact]
        public void Save_WritesConfigToRequestedPath()
        {
            string path = Path.Combine(_dir, "custom", "config.json");
            var config = new AppConfig { NameTemplate = "saved-template" };

            config.Save(path);

            Assert.True(File.Exists(path));
            Assert.Equal("saved-template", JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path)).NameTemplate);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private static void WriteConfig(string path, string template)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(new AppConfig { NameTemplate = template }));
        }
    }
}
