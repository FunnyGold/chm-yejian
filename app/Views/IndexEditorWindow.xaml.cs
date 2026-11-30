using System.IO;
using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class IndexEditorWindow : Window
{
    private readonly string _workspace;
    private List<IndexItem> _items;
    private List<string> _files = new();
    private int _editing = -1;

    public IndexEditorWindow(string workspace)
    {
        InitializeComponent();
        _workspace = workspace;
        _items = IndexService.Load(workspace);
        LoadFiles();
        Rebind(0);
    }

    private void LoadFiles()
    {
        _files = Directory
            .EnumerateFiles(_workspace, "*.htm*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_workspace, f).Replace('\\', '/'))
            .Where(r => !r.StartsWith("#") && !r.StartsWith("$"))
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToList();
        TargetBox.ItemsSource = _files;
    }

    private void Rebind(int select)
    {
        ItemList.ItemsSource = null;
        ItemList.ItemsSource = _items.Select(i => i.Display).ToList();
        if (_items.Count > 0)
            ItemList.SelectedIndex = Math.Clamp(select, 0, _items.Count - 1);
        SummaryText.Text = _items.Count == 0
            ? "索引为空。可以手工添加，或用「用页面标题生成候选」作为起点。"
            : $"共 {_items.Count} 条关键字索引。选中一条可编辑，改完点「添加 / 更新」。";
    }

    private void ItemList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var i = ItemList.SelectedIndex;
        if (i < 0 || i >= _items.Count) return;
        _editing = i;
        KeywordBox.Text = _items[i].Keyword;
        AnchorBox.Text = _items[i].Anchor;
        if (_files.Contains(_items[i].File)) TargetBox.SelectedItem = _items[i].File;
    }

    private void AddOrUpdate_Click(object sender, RoutedEventArgs e)
    {
        var keyword = KeywordBox.Text.Trim();
        var target = TargetBox.SelectedItem as string ?? TargetBox.Text.Trim();
        var anchor = AnchorBox.Text.Trim().TrimStart('#');

        if (keyword.Length == 0)
        {
            SummaryText.Text = "关键字不能为空。";
            return;
        }
        if (string.IsNullOrEmpty(target))
        {
            SummaryText.Text = "请选择目标页面。";
            return;
        }

        var item = new IndexItem { Keyword = keyword, File = target, Anchor = anchor };
        if (_editing >= 0 && _editing < _items.Count) _items[_editing] = item;
        else _items.Add(item);

        _items = _items.OrderBy(i => i.Keyword, StringComparer.OrdinalIgnoreCase).ToList();
        KeywordBox.Text = "";
        AnchorBox.Text = "";
        _editing = -1;
        Rebind(0);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var i = ItemList.SelectedIndex;
        if (i < 0 || i >= _items.Count) return;
        _items.RemoveAt(i);
        _editing = -1;
        KeywordBox.Text = "";
        AnchorBox.Text = "";
        Rebind(Math.Min(i, Math.Max(0, _items.Count - 1)));
    }

    private void Suggest_Click(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(this,
            "用每个页面的 <title> 生成一批候选关键字，替换当前列表？\n（之后可逐条修改或删除）",
            "生成候选", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        _items = IndexService.SuggestFromTitles(_workspace);
        _editing = -1;
        Rebind(0);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IndexService.Save(_workspace, _items);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
