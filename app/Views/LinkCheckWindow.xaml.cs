using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class LinkCheckWindow : Window
{
    private readonly string _root;

    public LinkCheckWindow(string workspace)
    {
        InitializeComponent();
        _root = workspace;
        Run();
    }

    private void Run()
    {
        IssueList.Items.Clear();
        var issues = WorkspaceLinks.Check(_root);
        foreach (var i in issues) IssueList.Items.Add(i.ToString());

        if (issues.Count == 0)
        {
            SummaryText.Text = $"共扫描 {WorkspaceLinks.Files(_root).Count()} 个文件，没有发现死链。";
            SummaryText.Foreground = System.Windows.Media.Brushes.SeaGreen;
        }
        else
        {
            var files = issues.Select(i => i.Source).Distinct().Count();
            SummaryText.Text = $"发现 {issues.Count} 处问题，分布在 {files} 个文件；"
                               + "外部链接（http/https/mailto 等）不检查。";
            SummaryText.Foreground = System.Windows.Media.Brushes.IndianRed;
        }
    }

    private void Recheck_Click(object sender, RoutedEventArgs e) => Run();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var lines = IssueList.Items.Cast<object>().Select(o => o.ToString());
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            SummaryText.Text += "  （已复制到剪贴板）";
        }
        catch { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
