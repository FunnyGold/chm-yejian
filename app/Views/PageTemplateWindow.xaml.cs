using System.Windows;
using System.Windows.Controls;
using ChmYeJiang.Services;

namespace ChmYeJiang.Views;

public partial class PageTemplateWindow : Window
{
    private sealed record Option(PageTemplate Template, string Name, string Hint);

    private static readonly Option[] OptionsList =
    {
        new(PageTemplate.Blank, "空白页", "只有一个大标题和一段空正文"),
        new(PageTemplate.TitleAndIntro, "标题 + 说明", "大标题下带一句导语"),
        new(PageTemplate.Sections, "分节结构", "大标题 + 三个小标题，适合规则章节"),
        new(PageTemplate.Table, "表格页", "3 列的表格骨架（项目 / 数值 / 备注）"),
        new(PageTemplate.BulletList, "要点列表", "项目符号列表骨架"),
    };

    public PageTemplate Selected { get; private set; } = PageTemplate.Blank;

    public PageTemplateWindow()
    {
        InitializeComponent();
        var index = 0;
        foreach (var opt in OptionsList)
        {
            var rb = new RadioButton
            {
                GroupName = "tpl",
                IsChecked = index == 0,
                Tag = opt.Template,
                Margin = new Thickness(0, 0, 0, 6),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = opt.Name, FontSize = 13.5 },
                        new TextBlock
                        {
                            Text = opt.Hint,
                            FontSize = 11.5,
                            Margin = new Thickness(0, 2, 0, 0),
                            Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"),
                        },
                    },
                },
            };
            Options.Children.Add(rb);
            index++;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        foreach (var child in Options.Children)
        {
            if (child is RadioButton { IsChecked: true, Tag: PageTemplate tpl })
            {
                Selected = tpl;
                break;
            }
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
