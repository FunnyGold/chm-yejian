using System.IO;
using System.Windows;
using System.Windows.Input;

namespace ChmYeJiang.Views;

public partial class RecentWorkspacesWindow : Window
{
    public sealed class Entry
    {
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
    }

    private readonly List<Entry> _entries;

    public string? SelectedPath { get; private set; }
    public bool BrowseRequested { get; private set; }

    public RecentWorkspacesWindow(IEnumerable<string> recent)
    {
        InitializeComponent();
        _entries = recent
            .Where(Directory.Exists)
            .Select(p => new Entry
            {
                Path = p,
                Name = Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar)),
            })
            .ToList();
        RecentList.ItemsSource = _entries;
        if (_entries.Count > 0) RecentList.SelectedIndex = 0;
        Loaded += (_, _) => RecentList.Focus();
    }

    public int EntryCount => _entries.Count;

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Accept();

    private void Open_Click(object sender, RoutedEventArgs e) => Accept();

    private void Accept()
    {
        if (RecentList.SelectedItem is not Entry entry) return;
        SelectedPath = entry.Path;
        DialogResult = true;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        BrowseRequested = true;
        DialogResult = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
