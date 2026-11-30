using System.Windows;
using System.Windows.Input;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class SearchWindow : Window
{
    private readonly string _root;
    private List<SearchHit> _hits = new();

    /// <summary>双击某条结果时回调：文件相对路径 + 行号。</summary>
    public event Action<string, int>? OpenRequested;

    public SearchWindow(string workspace, string? initialQuery = null)
    {
        InitializeComponent();
        _root = workspace;
        if (!string.IsNullOrEmpty(initialQuery)) QueryBox.Text = initialQuery;
        Loaded += (_, _) => QueryBox.Focus();
    }

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        var query = QueryBox.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            HintText.Text = "请输入要搜索的内容";
            return;
        }

        var req = new SearchRequest
        {
            Query = query,
            Patterns = ExtBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries),
            UseRegex = RegexBox.IsChecked == true,
            CaseSensitive = CaseBox.IsChecked == true,
        };

        var hits = WorkspaceEditor.Search(_root, req, out var error);
        _hits = hits;
        if (error is not null)
        {
            HintText.Text = error;
            ResultList.ItemsSource = null;
            return;
        }

        ResultList.ItemsSource = hits
            .Select(h => $"{h.RelativePath}:{h.LineNumber}    {h.Preview}")
            .ToList();
        HintText.Text = hits.Count == 0 ? "没有命中" : $"命中 {hits.Count} 处";
    }

    private void ResultList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var i = ResultList.SelectedIndex;
        if (i < 0 || i >= _hits.Count) return;
        OpenRequested?.Invoke(_hits[i].RelativePath, _hits[i].LineNumber);
    }
}
