using System.IO;
using System.Text.Json;

namespace ChmYeJiang.Services;

/// <summary>应用设置，存 %LOCALAPPDATA%\ChmYeJiang\settings.json，失败时回退到 exe 目录。</summary>
public sealed class AppSettings
{
    public string? LastDocxPath { get; set; }
    public string? LastOutputDir { get; set; }
    public int SplitLevel { get; set; } = 8;
    public int TocDepth { get; set; } = 8;
    public int MaxChars { get; set; } = 1100;
    public int MinChars { get; set; } = 400;
    public string? Title { get; set; }
    public string? PythonPath { get; set; }
    public string? EdgePath { get; set; }
    public bool OpenAfterBuild { get; set; } = true;

    /// <summary>最近打开过的工作区（最新在前）</summary>
    public List<string> Recent { get; set; } = new();

    /// <summary>外观：modern / classic</summary>
    public string Theme { get; set; } = ThemeService.Modern;

    /// <summary>一次性迁移标记：目录深度旧默认 4 → 新默认 6</summary>
    public bool MigratedTocDepth { get; set; }

    /// <summary>窗口位置与大小（0 表示未记录）</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>源码编辑器字号</summary>
    public double EditorFontSize { get; set; } = 13;

    /// <summary>是否启用 CHM 全文检索（实验）</summary>
    public bool EnableFts { get; set; } = true;
    public bool KeepWordSpacing { get; set; } = true;
    public bool GbkPages { get; set; } = true;

    /// <summary>启动时检查更新</summary>
    public bool AutoCheckUpdate { get; set; } = true;

    /// <summary>用户选择「跳过此版本」时记录的版本号</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>选中 HTML 页时默认进入改字模式</summary>
    public bool WysiwygDefault { get; set; } = false;

    public static string SettingsPath => ResolvePath();

    /// <summary>旧名字「NewChmEditor」的配置目录存在时，把设置搬过来（只搬 settings.json）。</summary>
    private static void MigrateOldFolder(string newDir)
    {
        try
        {
            var target = Path.Combine(newDir, "settings.json");
            if (File.Exists(target)) return;
            var oldDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NewChmEditor");
            var oldFile = Path.Combine(oldDir, "settings.json");
            if (!File.Exists(oldFile)) return;
            Directory.CreateDirectory(newDir);
            File.Copy(oldFile, target, false);
        }
        catch { }
    }

    private static string ResolvePath()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ChmYeJiang");
            Directory.CreateDirectory(dir);
            MigrateOldFolder(dir);
            return Path.Combine(dir, "settings.json");
        }
        catch
        {
            return Path.Combine(AppContext.BaseDirectory, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            var p = SettingsPath;
            if (File.Exists(p))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(p)) ?? new AppSettings();
        }
        catch { /* 配置损坏就忽略 */ }
        return new AppSettings();
    }

    /// <summary>脚本/自测模式下关掉，避免把测试工作区写进用户的最近列表。</summary>
    public static bool PersistenceEnabled { get; set; } = true;

    public void Save()
    {
        if (!PersistenceEnabled) return;
        try
        {
            File.WriteAllText(SettingsPath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 存不下不影响功能 */ }
    }
}
