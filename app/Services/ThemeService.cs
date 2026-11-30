using System.Windows;
using System.Windows.Media;

namespace ChmYeJiang.Services;

/// <summary>
/// 外观主题：modern（现在这套浅色）/ classic（WinCHM 那种经典灰）。
/// 做法是改写 App.xaml 里那几个共享画刷的 Color —— 因为 StaticResource 拿到的是同一个对象，
/// 改颜色会立刻反映到所有引用处，不用重建控件。
/// </summary>
public static class ThemeService
{
    public static string? LastError { get; set; }

    public const string Modern = "modern";
    public const string Classic = "classic";

    public static void Apply(Window? window, string? theme)
    {
        var classic = string.Equals(theme, Classic, StringComparison.OrdinalIgnoreCase);

        SetBrush("AccentBrush", classic ? "#316AC5" : "#2B6CB0");
        SetBrush("AccentHover", classic ? "#1E4C8E" : "#2C5282");
        SetBrush("BorderBrushSoft", classic ? "#9C9C9C" : "#E2E8F0");
        SetBrush("MutedBrush", classic ? "#4A4A4A" : "#718096");
        SetBrush("PanelBrush", classic ? "#F0F0F0" : "#F7FAFC");

        if (window is not null)
        {
            window.Background = classic
                ? new SolidColorBrush(Color.FromRgb(0xEC, 0xE9, 0xD8))
                : Brushes.White;
        }
    }


    /// <summary>合并 / 移除「经典」控件模板字典（需在窗口创建前调用才能作用于已有控件）。</summary>
    public static void ApplyControlTheme(string? theme)
    {
        try
        {
            var app = Application.Current;
            if (app is null) return;

            var classic = string.Equals(theme, Classic, StringComparison.OrdinalIgnoreCase);
            ResourceDictionary? existing = null;
            foreach (var d in app.Resources.MergedDictionaries)
            {
                if (d.Source is not null && d.Source.OriginalString.Contains("Classic.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    existing = d;
                    break;
                }
            }

            if (classic && existing is null)
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("Themes/Classic.xaml", UriKind.Relative),
                });
            }
            else if (!classic && existing is not null)
            {
                app.Resources.MergedDictionaries.Remove(existing);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
    private static void SetBrush(string key, string hex)
    {
        try
        {
            if (Application.Current?.Resources?[key] is SolidColorBrush brush)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                if (brush.IsFrozen)
                {
                    Application.Current.Resources[key] = new SolidColorBrush(color);
                }
                else
                {
                    brush.Color = color;
                }
            }
        }
        catch
        {
            // 主题只是外观，失败不影响功能
        }
    }
}
