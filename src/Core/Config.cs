using System.IO;
using System.Text.Json;

namespace VideoRename
{
    public class AppConfig
    {
        public string NameTemplate { get; set; } = "[{size}-{resolution}-{duration}]";
        public string CoverImage { get; set; } = "";
        public bool DarkMode { get; set; } = false;

        const string CONFIG_FILE = "config.json";

        public static AppConfig Load()
        {
            if (File.Exists(CONFIG_FILE))
            {
                try
                {
                    var json = File.ReadAllText(CONFIG_FILE);
                    return JsonSerializer.Deserialize<AppConfig>(json);
                }
                catch { }
            }

            return new AppConfig();
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(CONFIG_FILE, JsonSerializer.Serialize(this));
            }
            catch { }
        }
    }
}
