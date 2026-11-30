using System.IO;
using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class DocPropsWindow : Window
{
    private readonly string _workspace;
    private readonly DocProps _props;

    public DocPropsWindow(string workspace)
    {
        InitializeComponent();
        _workspace = workspace;
        _props = DocPropsService.Load(workspace);

        TitleBox.Text = _props.Title;
        CaptionBox.Text = _props.Caption;
        WidthBox.Text = _props.Width.ToString();
        HeightBox.Text = _props.Height.ToString();

        var files = Directory.Exists(workspace)
            ? Directory.EnumerateFiles(workspace, "*.htm*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(workspace, f).Replace('\\', '/'))
                .Where(r => !r.StartsWith("#") && !r.StartsWith("$"))
                .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : new List<string>();
        DefaultBox.ItemsSource = files;
        if (files.Contains(_props.DefaultTopic)) DefaultBox.SelectedItem = _props.DefaultTopic;
        else if (files.Count > 0) DefaultBox.SelectedIndex = 0;
    }

    /// <summary>当前编辑中的属性（测试用）。</summary>
    public DocProps Current => _props;

    /// <summary>把界面值写回属性对象。</summary>
    public bool ApplyFromUi(out string error)
    {
        error = "";
        _props.Title = TitleBox.Text.Trim();
        _props.Caption = string.IsNullOrWhiteSpace(CaptionBox.Text) ? _props.Title : CaptionBox.Text.Trim();
        _props.DefaultTopic = DefaultBox.SelectedItem as string ?? DefaultBox.Text.Trim();

        if (!int.TryParse(WidthBox.Text.Trim(), out var w) || w < 320 || w > 4000)
        {
            error = "宽度需要是 320～4000 之间的数字";
            return false;
        }
        if (!int.TryParse(HeightBox.Text.Trim(), out var h) || h < 240 || h > 3000)
        {
            error = "高度需要是 240～3000 之间的数字";
            return false;
        }
        _props.Width = w;
        _props.Height = h;
        return true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!ApplyFromUi(out var error))
        {
            MessageBox.Show(this, error, "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            DocPropsService.Save(_workspace, _props);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>测试用：设置控件值</summary>
    public void FillForTest(string? title, string? caption, string? defaultTopic, string? width, string? height)
    {
        if (title is not null) TitleBox.Text = title;
        if (caption is not null) CaptionBox.Text = caption;
        if (defaultTopic is not null) DefaultBox.SelectedItem = defaultTopic;
        if (width is not null) WidthBox.Text = width;
        if (height is not null) HeightBox.Text = height;
    }
}
