using System;
using System.IO;
using System.Text.Json;

namespace VideoRename
{
    public class AppConfig
    {
        public string NameTemplate { get; set; } = TemplateTokens.DEFAULT_TEMPLATE;
        public string CoverImage { get; set; } = "";
        public bool DarkMode { get; set; } = false;

        // 主窗口上次关闭时的位置（null = 没记过，本次居中显示）。
        public int? WindowX { get; set; }
        public int? WindowY { get; set; }
        public bool WindowMaximized { get; set; }

        private const string CONFIG_FILE = "config.json";

        internal static string ConfigPath => Path.Combine(AppContext.BaseDirectory, CONFIG_FILE);

        internal static string LegacyConfigPath => Path.Combine(Directory.GetCurrentDirectory(), CONFIG_FILE);

        public static AppConfig Load()
            => Load(ConfigPath, LegacyConfigPath);

        internal static AppConfig Load(string configPath, string legacyConfigPath)
        {
            AppConfig config = TryLoad(configPath);
            if (config != null)
                return config;

            config = TryLoad(legacyConfigPath);
            if (config != null)
            {
                config.Save(configPath);
                return config;
            }

            return new AppConfig();
        }

        public void Save()
            => Save(ConfigPath);

        internal void Save(string configPath)
        {
            try
            {
                string directory = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(configPath, JsonSerializer.Serialize(this));
            }
            catch (Exception ex)
            {
                Logger.Warn($"配置保存失败：{configPath} -> {ex.Message}");
            }
        }

        private static AppConfig TryLoad(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                return null;

            try
            {
                var json = File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize<AppConfig>(json);
                if (config == null)
                    return null;

                if (string.IsNullOrWhiteSpace(config.NameTemplate) ||
                    config.NameTemplate == "[{size}-{resolution}-{duration}]" ||
                    config.NameTemplate == "{size}-{resolution}-{duration}")
                {
                    config.NameTemplate = TemplateTokens.DEFAULT_TEMPLATE;
                }
                config.NameTemplate = TemplateTokens.NormalizeTemplate(config.NameTemplate);
                return config;
            }
            catch
            {
                Logger.Warn($"配置读取失败：{configPath}");
                return null;
            }
        }
    }
}
