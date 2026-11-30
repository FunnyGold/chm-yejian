using System.IO;
using System.Text;
using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class TocEditorWindow : Window
{
    private readonly string _workspace;
    private List<TocItem> _items;
    private string _source = "";

    public TocEditorWindow(string workspace)
    {
        InitializeComponent();
        _workspace = workspace;
        var (items, source) = TocService.LoadWithSource(workspace);
        _items = items;
        _source = source;
        TocService.Normalize(_items);
        Rebind(0);
    }

    private void Rebind(int select)
    {
        ItemList.ItemsSource = null;
        ItemList.ItemsSource = _items.Select(i => i.Display).ToList();
        if (_items.Count > 0)
            ItemList.SelectedIndex = Math.Clamp(select, 0, _items.Count - 1);
        SummaryText.Text = $"共 {_items.Count} 项，最深 {(_items.Count == 0 ? 0 : _items.Max(i => i.Level))} 层"
                           + $"　·　来源：{_source}"
                           + "　·　选中一项后用右侧按钮调整。";
    }

    private int Index => ItemList.SelectedIndex;

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i <= 0) return;
        (_items[i - 1], _items[i]) = (_items[i], _items[i - 1]);
        TocService.Normalize(_items);
        Rebind(i - 1);
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i < 0 || i >= _items.Count - 1) return;
        (_items[i + 1], _items[i]) = (_items[i], _items[i + 1]);
        TocService.Normalize(_items);
        Rebind(i + 1);
    }

    private void Promote_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i < 0) return;
        if (_items[i].Level > 1) _items[i].Level--;
        TocService.Normalize(_items);
        Rebind(i);
    }

    private void Demote_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i <= 0) return;
        var max = _items[i - 1].Level + 1;
        if (_items[i].Level < max) _items[i].Level++;
        TocService.Normalize(_items);
        Rebind(i);
    }

    /// <summary>删除目录项 + 对应的页面文件（会先检查有多少页面链接到它）。</summary>
    private void DeletePageFile_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i < 0 || i >= _items.Count) return;
        var rel = _items[i].File;
        if (string.IsNullOrWhiteSpace(rel))
        {
            MessageBox.Show(this, "这一项没有关联页面文件。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var root = Path.GetFullPath(_workspace);
        var full = Path.GetFullPath(Path.Combine(_workspace, rel.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "路径不在工作区内，已拒绝。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var refs = CountReferences(rel);
        var msg = "将删除页面文件：\n" + rel + "\n\n并从目录移除「" + _items[i].Text + "」。";
        if (!File.Exists(full)) msg = "页面文件已不存在，只从目录移除「" + _items[i].Text + "」。";
        if (refs > 0) msg += "\n\n⚠ 另有 " + refs + " 个页面链接到它，删掉后会变成死链。";
        msg += "\n\n此操作不可恢复，确定继续吗？";
        if (MessageBox.Show(this, msg, "删除页面文件",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            if (File.Exists(full)) File.Delete(full);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "删除失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _items.RemoveAt(i);
        Services.TocService.Normalize(_items);
        Rebind(Math.Min(i, Math.Max(0, _items.Count - 1)));
        SummaryText.Text = "已删除页面文件：" + rel + "（记得点「保存」）";
    }

    private int CountReferences(string rel)
    {
        var count = 0;
        try
        {
            var root = Path.GetFullPath(_workspace);
            foreach (var f in Directory.EnumerateFiles(root, "*.htm*", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFileName(f), Path.GetFileName(rel), StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    var text = File.ReadAllText(f, Encoding.UTF8);
                    if (text.IndexOf(rel, StringComparison.OrdinalIgnoreCase) >= 0) count++;
                }
                catch { }
            }
        }
        catch { }
        return count;
    }

    /// <summary>供测试：直接删页面文件与目录项（跳过弹窗）。</summary>
    public bool DeletePageFileForTest(string rel)
    {
        var idx = _items.FindIndex(it => string.Equals(it.File, rel, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        var full = Path.Combine(_workspace, rel.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            if (File.Exists(full)) File.Delete(full);
        }
        catch { return false; }
        _items.RemoveAt(idx);
        Services.TocService.Normalize(_items);
        Rebind(Math.Min(idx, Math.Max(0, _items.Count - 1)));
        return !File.Exists(full);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var i = Index;
        if (i < 0) return;
        if (MessageBox.Show(this, $"确定从目录里删除「{_items[i].Text}」吗？\n（只删目录项，不删页面文件）",
                "确认", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _items.RemoveAt(i);
        TocService.Normalize(_items);
        Rebind(i);
    }

    private void InsertPage_Click(object sender, RoutedEventArgs e)
    {
        var name = Views.PromptWindow.Ask(this, "插入空白页面",
            "文件名（放在当前项同目录，自动补 .html）：", "new-page.html",
            "会在当前选中项之后插入一个目录条目，并新建一个带 style.css 的空白页。");
        if (name is null) return;

        var title = Path.GetFileNameWithoutExtension(name);
        var tplWin = new Views.PageTemplateWindow { Owner = this };
        var tpl = tplWin.ShowDialog() == true ? tplWin.Selected : Services.PageTemplate.Blank;
        if (!InsertPage(name, title, tpl)) return;
        MessageBox.Show(this, "已创建页面：" + name + "\n（记得点「保存」写回目录）",
            "完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>测试用占位（保留签名一致性）。</summary>
    public void FillInsertForTest(string fileName, string title) { }

    /// <summary>在当前选中项之后插入一个页面 + 目录条目。</summary>
    public bool InsertPageForTest(string fileName, string title, Services.PageTemplate template = Services.PageTemplate.Blank) => InsertPage(fileName, title, template);

    private bool InsertPage(string fileName, string title, Services.PageTemplate template = Services.PageTemplate.Blank)
    {
        var idx = ItemList.SelectedIndex;
        var dirRel = "";
        if (idx >= 0 && idx < _items.Count && !string.IsNullOrWhiteSpace(_items[idx].File))
        {
            var dir = Path.GetDirectoryName(_items[idx].File.Replace('/', Path.DirectorySeparatorChar));
            dirRel = dir ?? "";
        }

        var displayTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName) : title;
        string rel;
        try
        {
            rel = Services.BlankPage.Create(_workspace, dirRel, fileName, displayTitle, template);
        }
        catch (Exception ex)
        {
            SummaryText.Text = "插入失败：" + ex.Message;
            return false;
        }

        var level = idx >= 0 && idx < _items.Count ? _items[idx].Level : 1;
        var item = new Services.TocItem { Level = level, Text = displayTitle, File = rel, Anchor = "" };
        if (idx >= 0 && idx < _items.Count) _items.Insert(idx + 1, item);
        else _items.Add(item);

        Services.TocService.Normalize(_items);
        Rebind(idx >= 0 ? idx + 1 : _items.Count - 1);
        SummaryText.Text += "　·　已新建 " + rel;
        return true;
    }

    /// <summary>供测试：保存到 toc.json。</summary>
    public void SaveForTest() => Services.TocService.Save(_workspace, _items);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            TocService.Save(_workspace, _items);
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
