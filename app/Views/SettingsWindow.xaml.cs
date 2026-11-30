using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Fill();
    }

    private void Fill()
    {
        PythonBox.Text = _settings.PythonPath ?? "";
        EdgeBox.Text = _settings.EdgePath ?? "";
        SplitBox.Text = _settings.SplitLevel.ToString();
        TocBox.Text = _settings.TocDepth.ToString();
        MaxBox.Text = _settings.MaxChars.ToString();
        MinBox.Text = _settings.MinChars.ToString();
        WysiwygBox.IsChecked = _settings.WysiwygDefault;
        OpenAfterBox.IsChecked = _settings.OpenAfterBuild;
        ClassicThemeBox.IsChecked = _settings.Theme == ThemeService.Classic;
        FtsBox.IsChecked = _settings.EnableFts;
        HintText.Text = "配置文件：" + AppSettings.SettingsPath;
    }

    /// <summary>把界面上的值写进设置对象（不落盘）。</summary>
    public bool ApplyFromUi(out string error)
    {
        error = "";

        if (!TryParseRange(SplitBox.Text, 1, 8, "切页层级", out var split, out error)) return false;
        if (!TryParseRange(TocBox.Text, 2, 8, "目录深度", out var toc, out error)) return false;
        if (!TryParseRange(MaxBox.Text, 2000, 50000, "单页最多", out var max, out error)) return false;
        if (!TryParseRange(MinBox.Text, 0, 5000, "单页最少", out var min, out error)) return false;

        _settings.PythonPath = string.IsNullOrWhiteSpace(PythonBox.Text) ? null : PythonBox.Text.Trim();
        _settings.EdgePath = string.IsNullOrWhiteSpace(EdgeBox.Text) ? null : EdgeBox.Text.Trim();
        _settings.SplitLevel = split;
        _settings.TocDepth = toc;
        _settings.MaxChars = max;
        _settings.MinChars = min;
        _settings.WysiwygDefault = WysiwygBox.IsChecked == true;
        _settings.OpenAfterBuild = OpenAfterBox.IsChecked == true;
        _settings.Theme = ClassicThemeBox.IsChecked == true ? ThemeService.Classic : ThemeService.Modern;
        _settings.EnableFts = FtsBox.IsChecked == true;
        return true;
    }

    private static bool TryParseRange(string? text, int min, int max, string label,
        out int value, out string error)
    {
        error = "";
        if (!int.TryParse((text ?? "").Trim(), out value))
        {
            error = $"{label}“{text}”不是数字（允许 {min}～{max}）";
            return false;
        }
        if (value < min || value > max)
        {
            error = $"{label} {value} 超出范围（允许 {min}～{max}）";
            return false;
        }
        return true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!ApplyFromUi(out var error))
        {
            HintText.Text = error;
            return;
        }
        _settings.Save();
        DialogResult = true;
    }

    private void BrowsePython_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 python.exe",
            Filter = "python.exe|python.exe|可执行文件 (*.exe)|*.exe",
        };
        if (dlg.ShowDialog(this) == true) PythonBox.Text = dlg.FileName;
    }

    private void BrowseEdge_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 msedge.exe",
            Filter = "msedge.exe|msedge.exe|可执行文件 (*.exe)|*.exe",
        };
        if (dlg.ShowDialog(this) == true) EdgeBox.Text = dlg.FileName;
    }

    private void OpenConfigDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.GetDirectoryName(AppSettings.SettingsPath);
            if (dir is not null) Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>测试用：直接设置控件值</summary>
    public void FillForTest(string? python, string? edge, string? split, string? toc,
        string? max, string? min, bool? wysiwyg, bool? openAfter, bool? classic = null, bool? fts = null)
    {
        if (python is not null) PythonBox.Text = python;
        if (edge is not null) EdgeBox.Text = edge;
        if (split is not null) SplitBox.Text = split;
        if (toc is not null) TocBox.Text = toc;
        if (max is not null) MaxBox.Text = max;
        if (min is not null) MinBox.Text = min;
        if (wysiwyg is not null) WysiwygBox.IsChecked = wysiwyg;
        if (openAfter is not null) OpenAfterBox.IsChecked = openAfter;
        if (classic is not null) ClassicThemeBox.IsChecked = classic;
        if (fts is not null) FtsBox.IsChecked = fts;
    }
}
