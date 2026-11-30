using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class ReplaceWindow : Window
{
    private readonly string _root;

    public ReplaceWindow(string workspace, string? initialFind = null)
    {
        InitializeComponent();
        _root = workspace;
        if (!string.IsNullOrEmpty(initialFind)) FindBox.Text = initialFind;
        Loaded += (_, _) => FindBox.Focus();
    }

    private ReplaceRequest BuildRequest() => new()
    {
        Find = FindBox.Text,
        Replace = ReplaceBox.Text,
        Patterns = ExtBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries),
        UseRegex = RegexBox.IsChecked == true,
        CaseSensitive = CaseBox.IsChecked == true,
    };

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        var hits = WorkspaceEditor.Preview(_root, BuildRequest(), out var error);
        ResultList.Items.Clear();
        if (error is not null)
        {
            HintText.Text = error;
            ApplyBtn.IsEnabled = false;
            return;
        }
        foreach (var h in hits)
            ResultList.Items.Add($"{h.Count,4} 处  {h.RelativePath}");

        var total = hits.Sum(h => h.Count);
        ApplyBtn.IsEnabled = total > 0;
        HintText.Text = total > 0
            ? $"命中 {total} 处，分布在 {hits.Count} 个文件。"
            : "没有命中。";
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var (files, total, errors) = WorkspaceEditor.Apply(_root, BuildRequest(), out var error);
        if (error is not null)
        {
            HintText.Text = error;
            return;
        }

        HintText.Text = $"已替换 {total} 处，写入 {files} 个文件。"
                        + (errors.Count > 0 ? $"  {errors.Count} 个文件失败。" : "");
        ApplyBtn.IsEnabled = false;
        foreach (var err in errors.Take(5)) ResultList.Items.Add("✗ " + err);
        DialogResult = files > 0;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
