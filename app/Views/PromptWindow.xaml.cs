using System.Windows;

namespace ChmYeJiang.Views;

public partial class PromptWindow : Window
{
    public PromptWindow(string title, string label, string initial, string? hint = null)
    {
        InitializeComponent();
        Title = title;
        LabelText.Text = label;
        ValueBox.Text = initial;
        HintText.Text = hint ?? "";
        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    public string Value => ValueBox.Text.Trim();

    /// <summary>弹出输入框；取消返回 null。</summary>
    public static string? Ask(Window? owner, string title, string label, string initial, string? hint = null)
    {
        var win = new PromptWindow(title, label, initial, hint);
        if (owner is not null) win.Owner = owner;
        return win.ShowDialog() == true ? win.Value : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ValueBox.Text))
        {
            HintText.Text = "不能为空。";
            return;
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
