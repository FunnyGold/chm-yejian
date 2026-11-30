using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using ChmYeJiang.Services;
using ChmYeJiang.Views;

namespace ChmYeJiang;

public partial class MainWindow : Window
{
    private const string TextPatterns = "*.html;*.htm;*.css;*.js;*.txt;*.xml;*.hhc;*.hhp";
    private const string ImagePatterns = "*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.ico";
    private const string PreviewHostName = "workspace.local";

    private AppSettings _settings = new();
    private string? _lastChm;
    private string? _workspace;
    private string? _currentFile;
    private string? _currentRel;
    private TextFile.Loaded? _currentDoc;
    private bool _suppressDirty;
    private bool _webViewReady;
    private bool _previewEnabled = true;
    /// <summary>测试模式：不弹模态对话框（否则自动化会被卡住）。</summary>
    public static bool Quiet { get; set; }

    private bool _wysiwyg;
    private string? _previewedRel;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        EditorBox.PreviewMouseWheel += EditorBox_PreviewMouseWheel;
        HookEditorScrolling();
        HookToolOverflow();
        Closed += (_, _) => { SaveWindowGeometry(); CleanupPreviewTemps(); };
        Browser.NavigationStarting += (_, e) =>
        {
            // 改字期间不让预览跳走，避免丢改动
            if (_wysiwyg) e.Cancel = true;
        };
    }

    private bool IsDirty => _currentDoc is not null && _currentFile is not null
                            && EditorBox.Text != _currentDoc.Text;

    private static bool IsImage(string rel)
        => ImagePatterns.Split(';').Any(p => rel.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase));

    private static bool IsHtml(string rel)
        => rel.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
           || rel.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- 启动
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 「编辑」作为主页：把它的 TabItem 移到最前面并默认选中
        var tabs = Tabs.Items.Cast<object>().ToList();
        var editIndex = tabs.FindIndex(t => t is System.Windows.Controls.TabItem ti
                                            && ti.Header?.ToString()?.Contains("编辑") == true);
        if (editIndex > 0)
        {
            var item = tabs[editIndex];
            Tabs.Items.RemoveAt(editIndex);
            Tabs.Items.Insert(0, item);
        }
        Tabs.SelectedIndex = 0;

        _settings = AppSettings.Load();
        ThemeService.Apply(this, _settings.Theme);
        RestoreWindowGeometry();
        BuildService.FtsEnabled = _settings.EnableFts;
        RefreshRecent();
        SplitBox.Text = _settings.SplitLevel.ToString();
        TocBox.Text = _settings.TocDepth.ToString();
        MaxBox.Text = _settings.MaxChars.ToString();
        MinBox.Text = _settings.MinChars.ToString();
        WysiwygBox.IsChecked = _settings.WysiwygDefault;
        FtsCheck.IsChecked = _settings.EnableFts;
        SpacingCheck.IsChecked = _settings.KeepWordSpacing;
        GbkCheck.IsChecked = _settings.GbkPages;
        AutoUpdateCheck.IsChecked = _settings.AutoCheckUpdate;
        if (!string.IsNullOrEmpty(_settings.LastDocxPath))
        {
            DocxBox.Text = _settings.LastDocxPath;
            TitleBox.Text = _settings.Title ?? Path.GetFileNameWithoutExtension(_settings.LastDocxPath);
            OutBox.Text = _settings.LastOutputDir ?? DefaultOutDir(_settings.LastDocxPath);
        }
        if (!string.IsNullOrEmpty(_settings.LastOutputDir) && Directory.Exists(_settings.LastOutputDir)
            && (File.Exists(Path.Combine(_settings.LastOutputDir, "import.json"))
                || File.Exists(Path.Combine(_settings.LastOutputDir, "toc.json"))))
        {
            // 恢复上次打开的工作区，并默认选中首页
            var last = _settings.LastOutputDir;
            LoadWorkspace(last, selectFirst: false);
            var first = Directory.EnumerateFiles(last, "*.htm*")
                .Select(f => Path.GetFileName(f))
                .FirstOrDefault(n => n.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                ?? Directory.EnumerateFiles(last, "*.htm*")
                    .Select(f => Path.GetFileName(f)).OrderBy(n => n).FirstOrDefault();
            if (first is not null) SelectFile(first);
            Log("↻ 已恢复上次的工作区：" + last);
            AddRecent(last);
        }
        Log("就绪。选 docx 构建，或导入 CHM 后到「编辑」页改内容。");

        AutoUpdateCheck.IsChecked = _settings.AutoCheckUpdate;
        if (!Quiet && _settings.AutoCheckUpdate)
            Dispatcher.BeginInvoke(new Action(() => _ = CheckUpdateAfterStartupAsync()));

        // 启动时列出最近的工作区，供选择进入（命令行/自测模式不弹）
        if (!Quiet && _settings.Recent.Count > 0)
            Dispatcher.BeginInvoke(new Action(ShowRecentDialog));
        _ = CheckEnvSilentlyAsync();

        // 编辑页在没工作区时也要能点「导入 CHM…」，其余控件按状态单独禁用
        EditorRoot.IsEnabled = true;
    }

    private async Task CheckEnvSilentlyAsync()
    {
        try
        {
            var (ok, msg) = await BuildService.CheckEnvironmentAsync(_settings.PythonPath, _ => { });
            StatusText.Text = ok ? "环境就绪" : msg;
            if (!ok) Log("⚠ " + msg);
        }
        catch (Exception ex)
        {
            StatusText.Text = "环境检查失败";
            Log("⚠ " + ex.Message);
        }
    }

    private static string DefaultOutDir(string docx)
    {
        var dir = Path.GetDirectoryName(docx) ?? AppContext.BaseDirectory;
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(docx) + "_chm");
    }

    /// <summary>写日志：子进程的 stdout 回调在线程池线程上，必须封送到 UI 线程。</summary>
    private void Log(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            try { Dispatcher.BeginInvoke(new Action(() => Log(line))); } catch { }
            return;
        }
        try
        {
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        }
        catch { }
    }

    /// <summary>供 UI 回归测试用：走与「导入 CHM…」完全相同的代码路径（含后台线程写日志）。</summary>
    public async Task<bool> RunImportForTestAsync(string chm, string workspace)
    {
        var (ok, msg) = await BuildService.ImportChmAsync(chm, workspace, l => Log("  " + l));
        Log(ok ? "✓ " + msg : "✗ " + msg);
        if (ok)
        {
            LoadWorkspace(workspace);
            Tabs.SelectedIndex = 0;
            AddRecent(workspace);
        }
        return ok;
    }

    /// <summary>供回归测试：加载页面 → 追加文本 → 撤销 → 校验回到原文。</summary>
    public async Task<bool> RunUndoTestAsync(string workspace, string rel)
    {
        LoadWorkspace(workspace);
        SelectFile(rel);
        await Task.Delay(600);

        var original = EditorBox.Text;
        EditorBox.Focus();
        EditorBox.IsUndoEnabled = true;
        EditorBox.AppendText("ABC");
        var afterAppend = EditorBox.Text;
        var canUndo = EditorBox.CanUndo;
        if (canUndo) EditorBox.Undo();
        var afterUndo = EditorBox.Text;

        Console.WriteLine($"[undo] original={original.Length} appended={afterAppend.Length} "
                          + $"afterUndo={afterUndo.Length} canUndo={canUndo}");
        return afterAppend.EndsWith("ABC", StringComparison.Ordinal) && afterUndo == original;
    }

    /// <summary>供测试：输出列表项的徽标 / 路径 / 未保存标记。</summary>
    public string FileListSnapshot
    {
        get
        {
            var head = string.Join(" ; ", _fileItems.Take(6)
                .Select(i => i.Badge + "|" + i.Rel + "|" + (i.Dirty ? "dirty" : "clean")));
            var sel = FileList.SelectedItem as FileItem;
            var tail = sel is null
                ? "selected=-"
                : "selected=" + sel.Badge + "|" + sel.Rel + "|" + (sel.Dirty ? "dirty" : "clean");
            return head + " ;;" + tail;
        }
    }

    /// <summary>供测试：标记当前文件为已修改。</summary>
    public void MarkDirtyForTest()
    {
        if (EditorBox.IsEnabled)
        {
            _suppressDirty = false;
            EditorBox.AppendText(" ");
            UpdateEditorInfo();
        }
    }

    /// <summary>供测试：打开工作区。</summary>
    public void OpenWorkspaceForTest(string ws) => LoadWorkspace(ws);

    /// <summary>供测试：选中指定文件。</summary>
    public bool SelectFileForTest(string rel) => SelectFile(rel);
    /// <summary>供测试读取状态。</summary></summary>
    public string StatusSnapshot => StatusText.Text;
    public string? WorkspaceSnapshot => _workspace;
    public string? SelectedSnapshot => SelectedRel;
    public string TocSnapshot => TocSourceText.Text;
    public int TocCount => _tocAll.Count;

    /// <summary>供 UI 回归测试：打开页面 → 进改字模式 → 用脚本改正文 → 保存 → 回读校验。</summary>
    public async Task<bool> RunWysiwygTestAsync(string workspace, string rel, string marker)
    {
        LoadWorkspace(workspace);
        SelectFile(rel);
        await Task.Delay(120);          // 故意不等预览加载完，模拟用户立刻勾选

        WysiwygBox.IsChecked = true;
        var enabled = await EnableWysiwygAsync();
        TraceStep("enable=" + enabled);
        if (!enabled) return false;
        await Task.Delay(300);

        await RunJsSafeAsync(
            $"(document.getElementById('main')||document.body).insertAdjacentHTML('beforeend','<p>{marker}</p>'); window.__dirty = 1;");
        var ok = await SavePageAsync();

        var saved = File.ReadAllText(Path.Combine(workspace, rel));
        return ok && saved.Contains(marker);
    }

    // ---------------------------------------------------------------- 窗口几何 / 字号
    private void RestoreWindowGeometry()
    {
        var s = _settings;
        if (s.WindowWidth >= 800 && s.WindowHeight >= 600)
        {
            Width = s.WindowWidth;
            Height = s.WindowHeight;
        }
        if (s.WindowLeft > -10000 && s.WindowTop > -10000 && (s.WindowLeft != 0 || s.WindowTop != 0))
        {
            Left = s.WindowLeft;
            Top = s.WindowTop;
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
        if (s.EditorFontSize >= 9 && s.EditorFontSize <= 28)
            EditorBox.FontSize = s.EditorFontSize;
    }

    private void SaveWindowGeometry()
    {
        try
        {
            _settings.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _settings.WindowWidth = ActualWidth;
                _settings.WindowHeight = ActualHeight;
                _settings.WindowLeft = Left;
                _settings.WindowTop = Top;
            }
            _settings.EditorFontSize = EditorBox.FontSize;
            _settings.Save();
        }
        catch { }
    }

    private void EditorBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        var size = EditorBox.FontSize + (e.Delta > 0 ? 1 : -1);
        EditorBox.FontSize = Math.Clamp(size, 9, 28);
        StatusText.Text = "编辑器字号：" + EditorBox.FontSize.ToString("F0");
        e.Handled = true;
    }

    /// <summary>供回归测试：模拟点击目录第 index 项，检查是否跳到对应页面。</summary>
    public async Task<bool> RunTocJumpTestAsync(string workspace, int index)
    {
        LoadWorkspace(workspace);
        await Task.Delay(400);
        if (index < 0 || index >= _tocRows.Count) return false;
        var expected = _tocRows[index].File;

        TocList.SelectedIndex = index;   // 等价于单击
        await Task.Delay(400);
        return string.Equals(SelectedRel, expected, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- 最近工作区
    private static string ShortWorkspace(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        var parent = Path.GetDirectoryName(trimmed);
        var parentName = parent is null ? "" : Path.GetFileName(parent);
        return string.IsNullOrEmpty(parentName) ? name : name + "    (" + parentName + ")";
    }

    private void RefreshRecent()
    {
        RecentBtn.IsEnabled = _settings.Recent.Any(Directory.Exists);
    }

    private System.Windows.Controls.ContextMenu BuildRecentMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var list = _settings.Recent.Where(Directory.Exists).Take(8).ToList();
        if (list.Count == 0)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "（还没有历史）", IsEnabled = false });
            return menu;
        }
        foreach (var path in list)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = ShortWorkspace(path),
                ToolTip = path,
                Tag = path,
            };
            var captured = path;
            item.Click += (_, _) => OpenRecent(captured);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        var menu = BuildRecentMenu();
        menu.PlacementTarget = RecentBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OpenRecent(string path)
    {
        if (!Directory.Exists(path))
        {
            StatusText.Text = "这个工作区已不存在：" + path;
            _settings.Recent.Remove(path);
            _settings.Save();
            RefreshRecent();
            return;
        }
        if (_workspace is not null
            && string.Equals(_workspace.TrimEnd(Path.DirectorySeparatorChar), path,
                StringComparison.OrdinalIgnoreCase))
            return;

        if (_wysiwyg)
        {
            WysiwygBox.IsChecked = false;
            _ = ExitWysiwygAsync();
        }
        LoadWorkspace(path);
        Tabs.SelectedIndex = 0;
        StatusText.Text = "已切换工作区：" + path;
    }

    private void AddRecent(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            _settings.Recent.RemoveAll(x => string.Equals(
                x.TrimEnd(Path.DirectorySeparatorChar), full, StringComparison.OrdinalIgnoreCase));
            _settings.Recent.Insert(0, full);
            if (_settings.Recent.Count > 8) _settings.Recent.RemoveRange(8, _settings.Recent.Count - 8);
            _settings.LastOutputDir = full;
            _settings.Save();
        }
        catch { }
        RefreshRecent();
    }

    // ---------------------------------------------------------------- 目录面板（支持层级折叠）
    private List<FileItem> _fileItems = new();
    private List<TocItem> _tocAll = new();
    private List<TocRow> _tocRows = new();
    private readonly HashSet<int> _collapsed = new();
    private bool _suppressToc;

    private void RefreshTocPanel()
    {
        _tocAll = new List<TocItem>();
        _tocRows = new List<TocRow>();
        _collapsed.Clear();
        TocList.ItemsSource = null;

        if (_workspace is null)
        {
            TocSourceText.Text = "（没有目录）";
            TocEditBtn.IsEnabled = false;
            return;
        }

        var (items, source) = TocService.LoadWithSource(_workspace);
        TocService.Normalize(items);
        _tocAll = items;

        TocSourceText.Text = source + " · " + items.Count + " 项";
        TocSourceText.ToolTip = source;
        TocEditBtn.IsEnabled = items.Count > 0;

        RebindToc();
    }

    /// <summary>某个目录项后面是否跟着更深的层级（即它有子项）。</summary>
    private bool HasTocChildren(int index)
    {
        if (index < 0 || index >= _tocAll.Count) return false;
        var lvl = _tocAll[index].Level;
        for (var j = index + 1; j < _tocAll.Count; j++)
            return _tocAll[j].Level > lvl;
        return false;
    }

    /// <summary>按折叠状态 + 过滤词重建可见行。</summary>
    private void RebindToc()
    {
        var filter = (TocFilterBox?.Text ?? "").Trim();
        var rows = new List<TocRow>();
        var hideLevels = new Stack<int>();

        for (var i = 0; i < _tocAll.Count; i++)
        {
            var it = _tocAll[i];
            while (hideLevels.Count > 0 && it.Level <= hideLevels.Peek()) hideLevels.Pop();
            if (hideLevels.Count > 0) continue;

            if (filter.Length > 0 && !it.Display.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;

            var hasKids = HasTocChildren(i);
            var expanded = !_collapsed.Contains(i);
            rows.Add(new TocRow
            {
                Index = i,
                Level = it.Level,
                Text = it.Text,
                File = it.File,
                Anchor = it.Anchor,
                HasChildren = hasKids,
                Expanded = expanded,
            });
            if (hasKids && !expanded) hideLevels.Push(it.Level);
        }

        _tocRows = rows;
        _suppressToc = true;
        try
        {
            TocList.ItemsSource = rows;
        }
        finally
        {
            _suppressToc = false;
        }
        HighlightTocForFile(_currentRel);
    }

    private void TocFilter_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RebindToc();
    }

    /// <summary>点箭头：收起 / 展开该节点的子项。</summary>
    private void TocArrow_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.FrameworkElement fe) return;
        if (fe.Tag is not int idx) return;

        if (!_collapsed.Remove(idx)) _collapsed.Add(idx);
        RebindToc();
    }

    private void HighlightTocForFile(string? rel)
    {
        if (rel is null || _tocRows.Count == 0) return;
        _suppressToc = true;
        try
        {
            for (var i = 0; i < _tocRows.Count; i++)
            {
                if (!string.Equals(_tocRows[i].File, rel, StringComparison.OrdinalIgnoreCase)) continue;
                TocList.SelectedIndex = i;
                TocList.ScrollIntoView(TocList.Items[i]);
                return;
            }
        }
        finally
        {
            _suppressToc = false;
        }
    }

    // 单击即跳转（WinCHM 手感）；双击也走同一条路径
    private void TocList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_suppressToc) return;
        JumpToTocSelection();
    }

    private void TocList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => JumpToTocSelection();

    private void JumpToTocSelection()
    {
        var i = TocList.SelectedIndex;
        if (i < 0 || i >= _tocRows.Count) return;
        var item = _tocRows[i];
        if (string.IsNullOrEmpty(item.File)) return;

        if (!HasFileItem(item.File))
        {
            FileFilterBox.Text = "";
            RefreshFileList();
        }
        if (SelectedRel != item.File) SelectFile(item.File);
        StatusText.Text = "已跳到：" + item.Text;
    }

    /// <summary>供测试：当前可见目录行数。</summary>
    public int TocVisibleCount => _tocRows.Count;

    /// <summary>供测试：收起第一个有子项的节点。</summary>
    public bool CollapseFirstParentForTest()
    {
        for (var i = 0; i < _tocRows.Count; i++)
        {
            if (!_tocRows[i].HasChildren || !_tocRows[i].Expanded) continue;
            _collapsed.Add(_tocRows[i].Index);
            RebindToc();
            return true;
        }
        return false;
    }

    /// <summary>供测试：全部展开。</summary>
    public bool ExpandAllForTest()
    {
        if (_collapsed.Count == 0) return false;
        _collapsed.Clear();
        RebindToc();
        return true;
    }
    // ---------------------------------------------------------------- 构建页
    private void BrowseDocx_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 Word 文档",
            Filter = "Word 文档 (*.docx)|*.docx|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        DocxBox.Text = dlg.FileName;
        TitleBox.Text = string.IsNullOrWhiteSpace(TitleBox.Text)
            ? Path.GetFileNameWithoutExtension(dlg.FileName)
            : TitleBox.Text;
        OutBox.Text = DefaultOutDir(dlg.FileName);
        _lastChm = null;
        OpenChmBtn.IsEnabled = false;
        OpenOutBtn.IsEnabled = false;
    }

    private void BrowseOut_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择输出目录" };
        if (dlg.ShowDialog(this) == true) OutBox.Text = dlg.FolderName;
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        SplitBox.Text = _settings.SplitLevel.ToString();
        TocBox.Text = _settings.TocDepth.ToString();
        MaxBox.Text = _settings.MaxChars.ToString();
        MinBox.Text = _settings.MinChars.ToString();
        WysiwygBox.IsChecked = _settings.WysiwygDefault;
        ThemeService.Apply(this, _settings.Theme);
        FtsCheck.IsChecked = _settings.EnableFts;
        SpacingCheck.IsChecked = _settings.KeepWordSpacing;
        GbkCheck.IsChecked = _settings.GbkPages;
        RestoreWindowGeometry();
        BuildService.FtsEnabled = _settings.EnableFts;
        StatusText.Text = "设置已保存";
        Log("设置已保存：" + AppSettings.SettingsPath);
    }

    private async void Env_Click(object sender, RoutedEventArgs e)    {
        EnvBtn.IsEnabled = false;
        StatusText.Text = "检查中…";
        try
        {
            var (ok, msg) = await BuildService.CheckEnvironmentAsync(
                _settings.PythonPath, line => Log("  " + line));
            StatusText.Text = ok ? "环境就绪" : "环境不完整";
            Log(ok ? "✓ 环境就绪" : "✗ " + msg);
        }
        catch (Exception ex)
        {
            StatusText.Text = "检查失败";
            Log("✗ " + ex.Message);
        }
        finally { EnvBtn.IsEnabled = true; }
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        var docx = DocxBox.Text;
        if (string.IsNullOrWhiteSpace(docx) || !File.Exists(docx))
        {
            MessageBox.Show(this, "请先选择一个存在的 .docx 文件。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var outDir = OutBox.Text;
        if (string.IsNullOrWhiteSpace(outDir)) outDir = DefaultOutDir(docx);
        OutBox.Text = outDir;

        _settings.EnableFts = FtsCheck.IsChecked == true;
        _settings.KeepWordSpacing = SpacingCheck.IsChecked == true;
        _settings.GbkPages = GbkCheck.IsChecked == true;
        _settings.AutoCheckUpdate = AutoUpdateCheck.IsChecked == true;
        BuildService.FtsEnabled = _settings.EnableFts;
        _settings.Save();

        var opt = new BuildOptions
        {
            DocxPath = docx,
            OutputDir = outDir,
            Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? Path.GetFileNameWithoutExtension(docx) : TitleBox.Text.Trim(),
            SplitLevel = ParseInt(SplitBox.Text, 3, 1, 8),
            TocDepth = ParseInt(TocBox.Text, 4, 2, 8),
            MaxChars = ParseInt(MaxBox.Text, 1100, 200, 20000),
            MinChars = ParseInt(MinBox.Text, 400, 0, 5000),
            KeepWordSpacing = _settings.KeepWordSpacing,
            GbkPages = _settings.GbkPages,
            PythonPath = _settings.PythonPath,
        };

        SetBusy(true);
        _lastChm = null;
        OpenChmBtn.IsEnabled = false;
        try
        {
            Log("");
            Log($"=== 开始构建 {DateTime.Now:HH:mm:ss} ===");
            var (ok, envMsg) = await BuildService.CheckEnvironmentAsync(opt.PythonPath, l => Log("  " + l));
            Log(ok ? "✓ " + envMsg : "✗ " + envMsg);
            if (!ok) { StatusText.Text = "环境不完整"; return; }

            _buildWatch = System.Diagnostics.Stopwatch.StartNew();
            _pagesSeen = 0;
            SetProgress(3, "开始转换…");
            var result = await BuildService.BuildAsync(opt, ProgressLog);
            if (result.Success && result.ChmPath is not null)
            {
                _lastChm = result.ChmPath;
                OpenChmBtn.IsEnabled = true;
                OpenOutBtn.IsEnabled = true;
                SetProgress(100, "完成");
                StatusText.Text = "构建完成 · " + result.Message;
                Log("✓ " + result.Message);
                SaveSettings(opt);
                LoadWorkspace(outDir, selectFirst: false);
                Tabs.SelectedIndex = 0;
                AddRecent(outDir);
                await RunVerifyAsync(outDir, result.ChmPath);
                if (_settings.OpenAfterBuild) OpenPath(result.ChmPath);
            }
            else
            {
                StatusText.Text = "构建失败";
                Log("✗ " + result.Message);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "构建异常";
            Log("✗ 异常: " + ex.Message);
        }
        finally { SetBusy(false); }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要导入的 CHM",
            Filter = "CHM 文件 (*.chm)|*.chm|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        await ImportChmAsync(dlg.FileName);
    }

    /// <summary>导入一个 CHM（菜单按钮与拖拽共用）。</summary>
    private async Task<bool> ImportChmAsync(string chmPath)
    {
        var ws = Path.Combine(Path.GetDirectoryName(chmPath)!,
            Path.GetFileNameWithoutExtension(chmPath) + "_work");
        if (Directory.Exists(ws) && Directory.GetFileSystemEntries(ws).Length > 0)
        {
            var r = MessageBox.Show(this,
                $"工作区已存在且非空：\n{ws}\n\n覆盖后原工作区内容会被替换，继续吗？",
                "确认", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return false;
        }

        SetBusy(true);
        _lastChm = null;
        OpenChmBtn.IsEnabled = false;
        try
        {
            Log("");
            Log($"=== 导入 {Path.GetFileName(chmPath)} ===");
            var (ok, msg) = await BuildService.ImportChmAsync(chmPath, ws, l => Log("  " + l));
            if (ok)
            {
                OutBox.Text = ws;
                OpenOutBtn.IsEnabled = true;
                Log("✓ " + msg);
                LoadWorkspace(ws);
                Tabs.SelectedIndex = 0;
                AddRecent(ws);
                StatusText.Text = "已导入 · 可直接在「编辑」页修改";
                return true;
            }

            StatusText.Text = "导入失败";
            Log("✗ " + msg);
            return false;
        }
        catch (Exception ex)
        {
            StatusText.Text = "导入异常";
            Log("✗ 异常: " + ex.Message);
            return false;
        }
        finally { SetBusy(false); }
    }

    // ---------------------------------------------------------------- 拖拽导入
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var files = e.Data.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
        if (files.Any(IsImportable))
            e.Effects = DragDropEffects.Copy;
        else
            StatusText.Text = "只支持拖入 .chm（导入）或 .docx（构建）";
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
        var first = files.FirstOrDefault(IsImportable);
        if (first is null) return;

        e.Handled = true;
        await HandleDroppedFileAsync(first);
    }

    private static bool IsImportable(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".chm", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".docx", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>处理拖入的文件；返回 chm / docx / ignored（也供自动化测试调用）。</summary>
    public async Task<string> HandleDroppedFileAsync(string path)
    {
        if (path.EndsWith(".chm", StringComparison.OrdinalIgnoreCase))
        {
            var ok = await ImportChmAsync(path);
            StatusText.Text = ok ? "已导入（拖入）· 可直接修改" : "拖入导入失败";
            return ok ? "chm" : "chm-failed";
        }

        if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
        {
            FillFromDocx(path);
            Tabs.SelectedIndex = 1;
            StatusText.Text = "已载入 Word 文档（拖入）· 点「Word → CHM」开始构建";
            Log("📄 拖入 Word 文档：" + path);
            return "docx";
        }

        StatusText.Text = "不支持的文件类型：" + Path.GetExtension(path);
        return "ignored";
    }

    private void FillFromDocx(string docx)
    {
        DocxBox.Text = docx;
        TitleBox.Text = Path.GetFileNameWithoutExtension(docx);
        OutBox.Text = DefaultOutDir(docx);
        _lastChm = null;
        OpenChmBtn.IsEnabled = false;
        OpenOutBtn.IsEnabled = false;
    }

    /// <summary>供回归测试：进改字模式后模拟点侧栏目录，检查是否切到目标页。</summary>
    public async Task<bool> RunPreviewNavTestAsync(string workspace, string href)
    {
        LoadWorkspace(workspace);
        await Task.Delay(500);
        if (_currentRel is null) return false;

        WysiwygBox.IsChecked = true;
        var enabled = await EnableWysiwygAsync();
        TraceStep("enable=" + enabled);
        await Task.Delay(300);

        var switched = await HandlePreviewNavAsync(href);
        await Task.Delay(400);
        var current = _currentRel ?? "";
        var expected0 = href.IndexOf('#') >= 0 ? href.Substring(0, href.IndexOf('#')) : href;
        var expected = expected0;
        Console.WriteLine($"[navtest] enabled={enabled} switched={switched} current={current} expected={expected0}");
        return (enabled || switched) && current.EndsWith(expected, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- 预览内导航
    /// <summary>预览里的侧栏目录点击：先存盘退出改字模式，再跳到目标页。</summary>
    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var json = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(json)) return;
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("type", out var typeEl)) return;
            if (typeEl.GetString() != "nav") return;
            var href = doc.RootElement.TryGetProperty("href", out var h) ? h.GetString() ?? "" : "";
            if (href.Length == 0) return;
            Dispatcher.BeginInvoke(new Action(() => _ = HandlePreviewNavAsync(href)));
        }
        catch { }
    }

    /// <summary>按 href（相对当前页 + 可选 #锚点）跳转；返回是否发生了切换。</summary>
    public async Task<bool> HandlePreviewNavAsync(string href)
    {
        if (_workspace is null || _currentFile is null) return false;

        if (_wysiwyg)
        {
            await SavePageAsync();
            WysiwygBox.IsChecked = false;
            await ExitWysiwygAsync();
        }

        var hash = href.IndexOf('#');
        var path = hash >= 0 ? href.Substring(0, hash) : href;
        var anchor = hash >= 0 ? href.Substring(hash + 1) : "";

        string targetRel;
        if (path.Length == 0)
        {
            targetRel = _currentRel ?? "";
        }
        else
        {
            try
            {
                var baseDir = _currentFile is not null && IsHtml(_currentRel ?? "")
                    ? Path.GetDirectoryName(_currentFile)!
                    : _workspace;
                var abs = Path.GetFullPath(Path.Combine(baseDir, path));
                targetRel = Path.GetRelativePath(_workspace, abs).Replace('\\', '/');
            }
            catch
            {
                return false;
            }
        }
        if (targetRel.Length == 0) return false;

        if (!HasFileItem(targetRel))
        {
            FileFilterBox.Text = "";
            RefreshFileList();
        }

        var switched = false;
        if (HasFileItem(targetRel) && SelectedRel != targetRel)
        {
            switched = SelectFile(targetRel);
        }

        if (anchor.Length > 0 && Browser.CoreWebView2 is not null)
        {
            await Task.Delay(400);
            var safe = anchor.Replace("'", "").Replace("\"", "");
            try
            {
                await Browser.ExecuteScriptAsync(
                    "var el=document.getElementById('" + safe + "'); if(el) el.scrollIntoView({block:'start'});");
            }
            catch { }
        }
        return switched;
    }

    // ---------------------------------------------------------------- 撤销 / 重做
    private void Undo_Click(object sender, RoutedEventArgs e) => DoUndo();

    private void Redo_Click(object sender, RoutedEventArgs e) => DoRedo();

    private async void DoUndo()
    {
        if (EditorBox.IsKeyboardFocusWithin)
        {
            if (EditorBox.CanUndo) EditorBox.Undo();
            return;
        }
        if (_wysiwyg && Browser.CoreWebView2 is not null)
        {
            await Browser.ExecuteScriptAsync("document.execCommand('undo')");
            return;
        }
        if (EditorBox.CanUndo) EditorBox.Undo();
    }

    private async void DoRedo()
    {
        if (EditorBox.IsKeyboardFocusWithin)
        {
            if (EditorBox.CanRedo) EditorBox.Redo();
            return;
        }
        if (_wysiwyg && Browser.CoreWebView2 is not null)
        {
            await Browser.ExecuteScriptAsync("document.execCommand('redo')");
            return;
        }
        if (EditorBox.CanRedo) EditorBox.Redo();
    }

    /// <summary>设置编辑器文本并清空撤销栈（避免撤销回到上一个文件）。</summary>
    private void SetEditorText(string text)
    {
        _suppressDirty = true;
        var wasUndo = EditorBox.IsUndoEnabled;
        EditorBox.IsUndoEnabled = false;
        EditorBox.Text = text;
        EditorBox.IsUndoEnabled = wasUndo;
        EditorBox.CaretIndex = 0;
        _suppressDirty = false;
        UpdateUndoButtons();
    }

    private void UpdateUndoButtons()
    {
        UndoBtn.IsEnabled = EditorBox.CanUndo || _wysiwyg;
        RedoBtn.IsEnabled = EditorBox.CanRedo || _wysiwyg;
    }

    // ---------------------------------------------------------------- 构建后校验
    private async Task RunVerifyAsync(string workspace, string chmPath)
    {
        Log("=== 构建后校验 ===");
        var v = await BuildService.VerifyAsync(workspace, chmPath, Log);
        if (v is null)
        {
            Log("  校验跳过");
            return;
        }

        Log($"  工作区 {v.Expected} 个文件，CHM 内 {v.InChm} 个，一致 {v.Matched} 个");
        Log($"  目录 {v.TocEntries} 条，索引 {v.IndexEntries} 条，CHM 大小 {v.ChmBytes / 1024.0:F0} KB");

        if (v.Ok)
        {
            Log("  ✓ 校验通过");
            StatusText.Text = "构建完成 · 校验通过";
            return;
        }

        Log($"  ✗ 缺失 {v.Missing.Count} 个，内容不一致 {v.Mismatch.Count} 个");
        foreach (var m in v.Missing.Take(10)) Log("    缺失 " + m);
        foreach (var m in v.Mismatch.Take(10)) Log("    不一致 " + m);
        StatusText.Text = "构建完成，但校验未通过";
        MessageBox.Show(this,
            $"校验发现差异：缺失 {v.Missing.Count} 个、内容不一致 {v.Mismatch.Count} 个。\n"
            + "详情见构建日志和 build-report.json。",
            "校验未通过", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void Repack_Click(object sender, RoutedEventArgs e) => await RepackWorkspaceAsync();

    private async void EditorRepack_Click(object sender, RoutedEventArgs e) => await RepackWorkspaceAsync();

    private async Task RepackWorkspaceAsync()
    {
        if (_workspace is null || !Directory.Exists(_workspace))
        {
            MessageBox.Show(this, "请先导入一个 CHM 或构建一次。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (IsDirty && !SaveCurrentFile()) return;

        SetBusy(true);
        try
        {
            Log($"=== 重新打包 {_workspace} ===");
            var result = await BuildService.RepackAsync(_workspace, l => Log("  " + l));
            if (result.Success && result.ChmPath is not null)
            {
                _lastChm = result.ChmPath;
                OpenChmBtn.IsEnabled = true;
                StatusText.Text = "打包完成 · " + result.Message;
                Log("✓ " + result.Message);
                await RunVerifyAsync(_workspace!, result.ChmPath);
                if (_settings.OpenAfterBuild) OpenPath(result.ChmPath);
            }
            else
            {
                StatusText.Text = "打包失败";
                Log("✗ " + result.Message);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "打包异常";
            Log("✗ 异常: " + ex.Message);
        }
        finally { SetBusy(false); }
    }

    private void SaveSettings(BuildOptions opt)
    {
        _settings.LastDocxPath = opt.DocxPath;
        _settings.LastOutputDir = opt.OutputDir;
        _settings.Title = opt.Title;
        _settings.SplitLevel = opt.SplitLevel;
        _settings.TocDepth = opt.TocDepth;
        _settings.MaxChars = opt.MaxChars;
        _settings.MinChars = opt.MinChars;
        _settings.Save();
    }

    private static int ParseInt(string? s, int fallback, int min, int max)
        => int.TryParse(s, out var v) ? Math.Clamp(v, min, max) : fallback;

    private void SetBusy(bool busy)
    {
        BuildBtn.IsEnabled = !busy;
        EnvBtn.IsEnabled = !busy;
        ImportBtn.IsEnabled = !busy;
        ImportHereBtn.IsEnabled = !busy;
        RepackBtn.IsEnabled = !busy && _workspace is not null;
        EditorRepackBtn.IsEnabled = !busy && _workspace is not null;
        ReplaceBtn.IsEnabled = !busy && _workspace is not null;
        LinkCheckBtn.IsEnabled = !busy && _workspace is not null;
        PdfBtn.IsEnabled = !busy && _workspace is not null;
        TocBtn.IsEnabled = !busy && _workspace is not null;
        IndexBtn.IsEnabled = !busy && _workspace is not null;
        PropsBtn.IsEnabled = !busy && _workspace is not null;
        SearchBtn.IsEnabled = !busy && _workspace is not null;
        NewPageBtn.IsEnabled = !busy && _workspace is not null;
        InsertImgBtn.IsEnabled = !busy && _currentDoc is not null;
        Bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) StatusText.Text = "处理中…";
    }

    private void OpenOut_Click(object sender, RoutedEventArgs e)
    {
        var dir = OutBox.Text;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) OpenPath(dir);
    }

    private void OpenChm_Click(object sender, RoutedEventArgs e)
    {
        if (_lastChm is not null && File.Exists(_lastChm)) OpenPath(_lastChm);
    }

    private static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("打不开：" + ex.Message); }
    }

    // ---------------------------------------------------------------- 编辑页
    private void LoadWorkspace(string workspace, bool selectFirst = true)
    {
        _workspace = workspace;
        PatchStyleCss(workspace);
        EditorRoot.IsEnabled = true;
        WorkspaceText.Text = workspace;
        WorkspaceText.ToolTip = workspace;
        EmptyHint.Visibility = Visibility.Collapsed;
        RepackBtn.IsEnabled = true;
        ReplaceBtn.IsEnabled = true;
        EditorRepackBtn.IsEnabled = true;
        LinkCheckBtn.IsEnabled = true;
        PdfBtn.IsEnabled = true;
        TocBtn.IsEnabled = true;
        IndexBtn.IsEnabled = true;
        PropsBtn.IsEnabled = true;
        SearchBtn.IsEnabled = true;
        NewPageBtn.IsEnabled = true;
        RefreshFileList();
        if (selectFirst && _fileItems.Count > 0)
        {
            var pick = _fileItems.FirstOrDefault(i => i.Rel.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                       ?? _fileItems.FirstOrDefault(i => i.Rel.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                                                        || i.Rel.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                       ?? _fileItems[0];
            FileList.SelectedItem = pick;
        }
        RefreshTocPanel();
        UpdateInfoText();
        _ = EnsureBrowserAsync();
    }

    private string? SelectedRel => (FileList.SelectedItem as FileItem)?.Rel;

    private bool HasFileItem(string rel) => _fileItems.Any(
        i => string.Equals(i.Rel, rel, StringComparison.OrdinalIgnoreCase));

    private bool SelectFile(string rel)
    {
        var item = _fileItems.FirstOrDefault(
            i => string.Equals(i.Rel, rel, StringComparison.OrdinalIgnoreCase));
        if (item is null) return false;
        FileList.SelectedItem = item;
        return true;
    }

    /// <summary>老工作区的 style.css 里有侧栏留白，打开时自动补一条覆盖规则。</summary>
    private void PatchStyleCss(string workspace)
    {
        try
        {
            var cssPath = Path.Combine(workspace, "style.css");
            if (!File.Exists(cssPath)) return;
            var css = File.ReadAllText(cssPath);
            if (css.Contains("body.noside")) return;
            File.AppendAllText(cssPath,
                "\nbody.noside #main{margin-left:0;padding:14px 22px;max-width:none}\n",
                new System.Text.UTF8Encoding(false));
        }
        catch { }
    }

    private void RefreshFileList()
    {
        if (_workspace is null) return;
        var keep = SelectedRel;

        var tokens = (FileFilterBox?.Text ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var files = new List<string>();
        foreach (var pattern in (TextPatterns + ";" + ImagePatterns).Split(';'))
        {
            foreach (var f in Directory.EnumerateFiles(_workspace, pattern, SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(_workspace, f).Replace('\\', '/');
                if (rel.StartsWith("#") || rel.StartsWith("$")) continue;
                if (rel.Equals("book.hhp", StringComparison.OrdinalIgnoreCase)
                    || rel.Equals("book.chm", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileName(rel);
                if (name.StartsWith("_preview", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("_print", StringComparison.OrdinalIgnoreCase)) continue;
                if (tokens.Length > 0 && !tokens.All(t => rel.Contains(t, StringComparison.OrdinalIgnoreCase)))
                    continue;
                files.Add(rel);
            }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        _fileItems = files.Select(FileItem.From).ToList();
        FileList.ItemsSource = _fileItems;

        if (keep is not null) SelectFile(keep);
    }

    private void FileFilter_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshFileList();
    }

    private async void FileList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (FileList.SelectedItem is not FileItem fi || _workspace is null) return;
        var rel = fi.Rel;
        if (_wysiwyg)
        {
            WysiwygBox.IsChecked = false;
            await ExitWysiwygAsync();
        }
        if (IsDirty && !ConfirmDiscard()) return;

        var path = Path.Combine(_workspace, rel);
        _currentRel = rel;

        if (IsImage(rel))
        {
            _currentFile = path;
            _currentDoc = null;
            EditorBox.IsEnabled = false;
            EditorBox.Text = "";
            SaveBtn.IsEnabled = false;
            ReloadBtn.IsEnabled = false;
            InsertImgBtn.IsEnabled = false;
            ReplaceImageBtn.Visibility = Visibility.Visible;
            EditorInfo.Text = $"图片 · {new FileInfo(path).Length / 1024.0:F0} KB";
            ShowImage(path);
            return;
        }

        ReplaceImageBtn.Visibility = Visibility.Collapsed;
        try
        {
            _currentDoc = TextFile.Read(path);
            _currentFile = path;
            _suppressDirty = true;
            SetEditorText(_currentDoc.Text);
            EditorBox.IsEnabled = true;
            SaveBtn.IsEnabled = true;
            ReloadBtn.IsEnabled = true;
            InsertImgBtn.IsEnabled = true;
            _suppressDirty = false;
            UpdateEditorInfo();
            ShowPreviewFor(rel);
            HighlightTocForFile(rel);

            // 默认进改字模式（WinCHM 式：所见即所得优先）
            if (_settings.WysiwygDefault && _previewEnabled && IsHtml(rel) && !_wysiwyg)
            {
                WysiwygBox.IsChecked = true;
                if (!await EnableWysiwygAsync()) WysiwygBox.IsChecked = false;
            }
        }
        catch (Exception ex)
        {
            Log("✗ 打不开 " + rel + "：" + ex.Message);
        }
    }

    /// <summary>启动时的「最近工作区」选择窗口。</summary>
    private void ShowRecentDialog()
    {
        try
        {
            var dlg = new RecentWorkspacesWindow(_settings.Recent) { Owner = this };
            var result = dlg.ShowDialog();
            if (result == true && dlg.SelectedPath is string path) OpenRecent(path);
            else if (dlg.BrowseRequested) Import_Click(this, new RoutedEventArgs());
        }
        catch { }
    }

    private void UpdateInfoText()
    {
        try
        {
            var parts = new List<string>();
            if (_workspace is not null) parts.Add("工作区：" + Path.GetFileName(_workspace.TrimEnd(Path.DirectorySeparatorChar)));
            if (_currentRel is not null) parts.Add(_currentRel);
            if (_currentDoc is not null) parts.Add(_currentDoc.EncodingName);
            InfoText.Text = string.Join("　·　", parts);
        }
        catch { }
    }

    // ---------------------------------------------------------------- 行号
    private static void TraceStep(string s)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "newchm-trace.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine); } catch { }
    }

    /// <summary>供测试：走与用户点击「改字模式」完全相同的入口，并等待异步流程结束。</summary>
    public async Task<(bool enabled, string status)> ToggleWysiwygForTestAsync()
    {
        WysiwygBox.IsChecked = true;
        Wysiwyg_Click(WysiwygBox, new RoutedEventArgs());
        for (var i = 0; i < 60 && !_wysiwyg; i++) await Task.Delay(100);
        return (_wysiwyg, StatusText.Text);
    }

    /// <summary>供测试：WebView2 初始化状态。</summary>
    public string BrowserState => "core=" + (Browser.CoreWebView2 is null ? "null" : "ok")
        + " src=" + (Browser.CoreWebView2?.Source ?? "-")
        + " wysi=" + _wysiwyg + " previewedRel=" + (_previewedRel ?? "-");

    /// <summary>供测试：勾选框自身状态。</summary>
    public string WysiwygBoxState => "enabled=" + WysiwygBox.IsEnabled
        + " checked=" + WysiwygBox.IsChecked
        + " visible=" + WysiwygBox.IsVisible
        + " actualW=" + WysiwygBox.ActualWidth.ToString("F0")
        + " actualH=" + WysiwygBox.ActualHeight.ToString("F0")
        + " editBar=" + (EditBar.Visibility == Visibility.Visible);

    // ---------------------------------------------------------------- 工具栏溢出
    private readonly List<Button> _overflowButtons = new();
    private readonly HashSet<Button> _initiallyHidden = new();

    /// <summary>供测试：改变窗口宽度（触发布局以验证溢出）。</summary>
    public void SetWidthForTest(double w)
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Width = w;
    }

    /// <summary>供测试：三栏布局的列索引与宽度（应为 预览=0 / 分隔=1 / 代码=2，且预览更宽）。</summary>
    public string LayoutSnapshot =>
        "preview=" + System.Windows.Controls.Grid.GetColumn(PreviewHost)
        + " editor=" + System.Windows.Controls.Grid.GetColumn(EditorHost)
        + " previewW=" + PreviewHost.ActualWidth.ToString("F0")
        + " editorW=" + EditorHost.ActualWidth.ToString("F0")
        + " ratio=" + (EditorHost.ActualWidth > 1
            ? (PreviewHost.ActualWidth / EditorHost.ActualWidth).ToString("F2")
            : "-");

    /// <summary>供测试：当前可见 / 被收进「更多」的按钮数。</summary>
    public int ToolVisibleCount => ToolBarPanel.Children.OfType<Button>()
        .Count(b => !ReferenceEquals(b, MoreBtn) && b.Visibility == Visibility.Visible);

    public int ToolOverflowCount => _overflowButtons.Count;
    public double ToolBarWidth => ToolBarPanel.ActualWidth;

    private static string ButtonLabel(Button b)
    {
        if (b.Content is System.Windows.Controls.StackPanel sp)
        {
            var tb = sp.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault();
            if (tb is not null) return tb.Text;
        }
        return b.Content?.ToString() ?? "";
    }

    // ---------------------------------------------------------------- 构建进度
    private System.Diagnostics.Stopwatch? _buildWatch;
    private int _pagesSeen;

    /// <summary>供测试：格式栏里所有按钮的标签（Tag 或文字）。</summary>
    /// <summary>供测试：窗口标题栏/顶栏文字（应为「CHM 页匠」）。</summary>
    public string HeaderTextSnapshot => AppNameText.Text + " / " + Title;

    public string FormatBarSnapshot => string.Join(" | ", FormatBar.Children.OfType<Button>()
        .Select(b => b.Tag as string ?? (b.Content as string ?? "? ")));

    public int MoreMenuCount => MoreBtn.ContextMenu?.Items.Count ?? 0;

    /// <summary>供测试：点「更多」应当弹出菜单。</summary>
    public bool OpenMoreForTest()
    {
        More_Click(this, new RoutedEventArgs());
        return MoreBtn.ContextMenu?.IsOpen == true;
    }

    /// <summary>供测试：走真实构建入口并等待进度到 100%。</summary>
    public async Task<(bool ok, string progress, double seconds)> RunBuildForTestAsync(string docx, string outDir, string title)
    {
        DocxBox.Text = docx;
        OutBox.Text = outDir;
        TitleBox.Text = title;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Build_Click(this, new RoutedEventArgs());
        while (sw.Elapsed < TimeSpan.FromSeconds(180))
        {
            await Task.Delay(200);
            if (Bar.Value >= 100) break;
        }
        return (Bar.Value >= 100, ProgressText.Text, sw.Elapsed.TotalSeconds);
    }

    private void SetProgress(double value, string text)
    {
        try
        {
            Bar.IsIndeterminate = false;
            Bar.Value = Math.Clamp(value, 0, 100);
            var el = _buildWatch?.Elapsed ?? TimeSpan.Zero;
            ProgressText.Text = text + "　·　已用 " + el.TotalSeconds.ToString("F1") + " 秒";
        }
        catch { }
    }

    /// <summary>构建日志回调：同时推进进度条。</summary>
    private void ProgressLog(string line)
    {
        Log(line);
        try
        {
            var s = line.Trim();
            if (s.Contains("chmcmd")) SetProgress(78, "正在压缩成 CHM…");
            else if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^s\d+\.html"))
            {
                _pagesSeen++;
                SetProgress(Math.Min(72, 12 + _pagesSeen * 0.9), "已生成 " + _pagesSeen + " 页");
            }
            else if (s.Contains("产出")) SetProgress(96, "正在收尾…");
        }
        catch { }
    }

    private void HookToolOverflow()
    {
        foreach (var b in ToolBarPanel.Children.OfType<Button>())
            if (!ReferenceEquals(b, MoreBtn) && b.Visibility == Visibility.Collapsed)
                _initiallyHidden.Add(b);

        // 这些按钮不常用，固定收进「更多 ▾」，让主栏只留高频操作
        var staticMore = new[]
        {
            "ReloadBtn", "NewPageBtn", "InsertImgBtn", "ReplaceImageBtn",
            "TocBtn", "IndexBtn", "PropsBtn", "LinkCheckBtn", "PdfBtn",
        };
        foreach (var b in ToolBarPanel.Children.OfType<Button>())
            if (staticMore.Contains(b.Name)) _initiallyHidden.Add(b);
        foreach (var b in _initiallyHidden) b.Visibility = Visibility.Collapsed;

        ToolBarPanel.SizeChanged += (_, _) => UpdateToolOverflow();
        Loaded += (_, _) => UpdateToolOverflow();
    }

    /// <summary>点「更多 ▾」：打开收纳菜单（Button 不会自动弹 ContextMenu）。</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (MoreBtn.ContextMenu is null) return;
        MoreBtn.ContextMenu.PlacementTarget = MoreBtn;
        MoreBtn.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        MoreBtn.ContextMenu.IsOpen = true;
    }

    /// <summary>固定收起的 + 因宽度不够收起的，都进「更多 ▾」菜单。</summary>
    private void UpdateToolOverflow()
    {
        try
        {
            if (ToolBarPanel is null || MoreBtn is null) return;
            var children = ToolBarPanel.Children.Cast<UIElement>()
                .Where(c => !ReferenceEquals(c, MoreBtn))
                .Where(c => !(c is Button b0 && _initiallyHidden.Contains(b0)))
                .ToList();

            foreach (var c in children) c.Visibility = Visibility.Visible;
            MoreBtn.Visibility = Visibility.Collapsed;
            ToolBarPanel.Measure(new Size(double.PositiveInfinity,
                ToolBarPanel.ActualHeight > 0 ? ToolBarPanel.ActualHeight : 40));

            var widths = children.Select(c => c.DesiredSize.Width).ToList();
            var total = widths.Sum();
            var avail = ToolBarPanel.ActualWidth > 0 ? ToolBarPanel.ActualWidth : ActualWidth - 420;

            _overflowButtons.Clear();
            if (avail >= 200 && total > avail - 4)
            {
                MoreBtn.Visibility = Visibility.Visible;
                MoreBtn.Measure(new Size(double.PositiveInfinity, 40));
                var reserve = MoreBtn.DesiredSize.Width + 12;

                var acc = 0.0;
                var hiding = false;
                for (var i = 0; i < children.Count; i++)
                {
                    var w = widths[i];
                    if (!hiding && acc + w + reserve <= avail)
                    {
                        acc += w;
                        continue;
                    }
                    hiding = true;
                    children[i].Visibility = Visibility.Collapsed;
                    if (children[i] is Button b) _overflowButtons.Add(b);
                }
            }

            // 菜单项：固定收起的（保持工具栏顺序）+ 因宽度收起的
            var menuButtons = ToolBarPanel.Children.OfType<Button>()
                .Where(b => !ReferenceEquals(b, MoreBtn)
                            && (_initiallyHidden.Contains(b) || _overflowButtons.Contains(b)))
                .ToList();

            if (menuButtons.Count == 0)
            {
                MoreBtn.Visibility = Visibility.Collapsed;
                MoreBtn.ContextMenu = null;
                return;
            }

            MoreBtn.Visibility = Visibility.Visible;
            var menu = new System.Windows.Controls.ContextMenu();
            foreach (var b in menuButtons)
            {
                var mi = new System.Windows.Controls.MenuItem { Header = ButtonLabel(b), Tag = b };
                var captured = b;
                mi.Click += (_, _) => captured.RaiseEvent(
                    new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                menu.Items.Add(mi);
            }
            MoreBtn.ContextMenu = menu;
        }
        catch { }
    }

    // ---------------------------------------------------------------- 富文本（改字模式下）
    private void FontBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        foreach (var font in new[] { "等线", "微软雅黑", "宋体", "黑体", "楷体", "仿宋", "Calibri", "Arial", "Consolas" })
        {
            var mi = new System.Windows.Controls.MenuItem { Header = font, Tag = "font#" + font };
            mi.Click += (_, _) => Format_Click(mi, new RoutedEventArgs());
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = FontBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async void ExitEdit_Click(object sender, RoutedEventArgs e)
    {
        if (!_wysiwyg) return;
        WysiwygBox.IsChecked = false;
        await ExitWysiwygAsync();
    }

    private async void WysiwygUndo_Click(object sender, RoutedEventArgs e)
    {
        if (!_wysiwyg) return;
        await RunJsSafeAsync("document.execCommand('undo');", 3000);
        StatusText.Text = "已撤销上一步（预览内）";
    }

    /// <summary>字号命令：选中文字就包 span，光标处就作用于所在段落（Word 习惯）。</summary>
    private static string SizeJs(string pt)
    {
        return "(function(){var pt='" + pt + "';"
            + "var sel=window.getSelection();if(!sel||sel.rangeCount===0)return;"
            + "var r=sel.getRangeAt(0);"
            + "if(r.collapsed){var n=r.startContainer;"
            + "n=n.nodeType===3?n.parentNode:n;"
            + "while(n&&!/^(P|DIV|LI|TD|TH|H1|H2|H3|H4|H5|H6|BLOCKQUOTE)$/.test(n.nodeName))n=n.parentNode;"
            + "if(n)n.style.fontSize=pt;return;}"
            + "var sp=document.createElement('span');sp.style.fontSize=pt;"
            + "try{r.surroundContents(sp);}catch(e){var f=r.extractContents();sp.appendChild(f);r.insertNode(sp);}"
            + "sel.removeAllRanges();})();";
    }

    private async void Format_Click(object sender, RoutedEventArgs e)
    {
        if (!_wysiwyg || Browser.CoreWebView2 is null) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;

        var js = tag switch
        {
            "bold" => "document.execCommand('bold')",
            "italic" => "document.execCommand('italic')",
            "underline" => "document.execCommand('underline')",
            "ul" => "document.execCommand('insertUnorderedList')",
            "ol" => "document.execCommand('insertOrderedList')",
            "hr" => "document.execCommand('insertHorizontalRule')",
            "table" => "document.execCommand('insertHTML', false, "
                       + "'<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\">"
                       + "<tr><td>&nbsp;</td><td>&nbsp;</td><td>&nbsp;</td></tr>"
                       + "<tr><td>&nbsp;</td><td>&nbsp;</td><td>&nbsp;</td></tr>"
                       + "<tr><td>&nbsp;</td><td>&nbsp;</td><td>&nbsp;</td></tr></table>')",
            _ when tag.StartsWith("font#") =>
                "document.execCommand('fontName', false, '" + tag.Substring(5) + "')",
            _ when tag.StartsWith("color#") =>
                "document.execCommand('foreColor', false, '" + tag.Substring(6) + "')",
            // 字号：直接写内联 pt，和这台机器上的页面（Word 导出的 10pt/11pt）一致
            _ when tag.StartsWith("pt#") => SizeJs(tag.Substring(3)),
            // 背景高亮：transparent 表示清除
            _ when tag.StartsWith("hl#") => (tag.Substring(3) == "transparent"
                ? "document.execCommand('hiliteColor', false, 'rgba(0,0,0,0)');"
                  + "document.execCommand('backColor', false, 'rgba(0,0,0,0)');"
                : "document.execCommand('hiliteColor', false, '" + tag.Substring(3) + "');"),
            _ when tag.StartsWith("align#") => tag.Substring(6) switch
            {
                "center" => "document.execCommand('justifyCenter')",
                "right" => "document.execCommand('justifyRight')",
                "justify" => "document.execCommand('justifyFull')",
                _ => "document.execCommand('justifyLeft')",
            },
            _ => "",
        };
        if (js.Length == 0) return;

        // 先把光标放进可编辑区域，否则 execCommand 无处生效
        var prelude = "(function(){var t=document.getElementById('main')||document.body;if(!t)return;"
            + "var sel=window.getSelection();"
            + "var inside=sel&&sel.rangeCount>0&&t.contains(sel.anchorNode);"
            + "if(!inside){t.focus();var r=document.createRange();r.selectNodeContents(t);"
            + "r.collapse(false);sel.removeAllRanges();sel.addRange(r);}})();";
        await RunJsSafeAsync("try{document.execCommand('styleWithCSS', false, true);}catch(e){}"
            + prelude + "window.__dirty = 1;" + js + ";", 3000);
        StatusText.Text = "已应用格式（记得点「保存页面改动」）";
    }

    /// <summary>供测试：应用「项目符号列表」并保存，返回是否出现 &lt;ul。</summary>
    public async Task<(bool ran, bool hasUl)> FormatListForTestAsync()
    {
        var b = new System.Windows.Controls.Button { Tag = "ul" };
        Format_Click(b, new RoutedEventArgs());
        await Task.Delay(500);
        var ok = await SavePageAsync();
        var text = _currentFile is not null && File.Exists(_currentFile) ? File.ReadAllText(_currentFile) : "";
        return (ok, text.Contains("<ul"));
    }

    /// <summary>供测试：应用「插入横线」并保存，返回文件内容是否含 hr。</summary>
    public async Task<(bool ran, bool hasHr, bool hasAlign)> FormatHrForTestAsync()
    {
        var b = new System.Windows.Controls.Button { Tag = "hr" };
        Format_Click(b, new RoutedEventArgs());
        await Task.Delay(400);

        var c = new System.Windows.Controls.Button { Tag = "align#center" };
        Format_Click(c, new RoutedEventArgs());
        await Task.Delay(400);

        var ok = await SavePageAsync();
        var text = _currentFile is not null && File.Exists(_currentFile) ? File.ReadAllText(_currentFile) : "";
        return (ok, text.Contains("<hr"), text.Contains("text-align"));
    }

    private void HookEditorScrolling()
    {
        EditorBox.AddHandler(System.Windows.Controls.ScrollViewer.ScrollChangedEvent,
            new System.Windows.Controls.ScrollChangedEventHandler((_, _) => UpdateLineNumbers()), true);
        EditorBox.SizeChanged += (_, _) => UpdateLineNumbers();
        EditorBox.SelectionChanged += (_, _) => UpdateLineNumbers();
    }

    /// <summary>按可见行重画行号（只画屏幕上能看到的那几十行，开销很小）。</summary>
    private void UpdateLineNumbers()
    {
        try
        {
            if (LineNumbersCanvas is null) return;
            LineNumbersCanvas.Children.Clear();
            if (!EditorBox.IsEnabled || EditorBox.Text.Length == 0) return;

            var first = EditorBox.GetFirstVisibleLineIndex();
            var last = EditorBox.GetLastVisibleLineIndex();
            if (first < 0 || last < first) return;

            var brush = (System.Windows.Media.Brush)FindResource("MutedBrush");
            for (var i = first; i <= last && i - first < 300; i++)
            {
                var idx = EditorBox.GetCharacterIndexFromLineIndex(i);
                if (idx < 0) continue;
                var rect = EditorBox.GetRectFromCharacterIndex(idx, false);
                if (rect.Height <= 0) continue;

                var tb = new System.Windows.Controls.TextBlock
                {
                    Text = (i + 1).ToString(),
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    FontSize = Math.Max(9, EditorBox.FontSize - 2),
                    Foreground = brush,
                    Width = 38,
                    TextAlignment = System.Windows.TextAlignment.Right,
                };
                System.Windows.Controls.Canvas.SetTop(tb, rect.Top);
                System.Windows.Controls.Canvas.SetLeft(tb, 1);
                LineNumbersCanvas.Children.Add(tb);
            }
        }
        catch { }
    }

    private System.Windows.Controls.ScrollViewer? FindEditorScroll()
    {
        try
        {
            return EditorBox.Template?.FindName("PART_ContentHost", EditorBox)
                   as System.Windows.Controls.ScrollViewer;
        }
        catch { return null; }
    }

    /// <summary>供测试：行号渲染结果（数量 + 第一行文本 + 第一行的纵坐标）。</summary>
    public string LineNumbersSnapshot
    {
        get
        {
            var n = LineNumbersCanvas?.Children.Count ?? 0;
            if (n == 0) return "count=0";
            var first = LineNumbersCanvas.Children[0] as System.Windows.Controls.TextBlock;
            var top = System.Windows.Controls.Canvas.GetTop(first);
            var rect0 = EditorBox.GetRectFromCharacterIndex(0, false);
            return "count=" + n + " first=" + first?.Text + " top=" + top.ToString("F1")
                   + " last=" + ((System.Windows.Controls.TextBlock)LineNumbersCanvas.Children[n - 1]).Text
                   + " h=" + EditorBox.ActualHeight.ToString("F0")
                   + " lines=" + EditorBox.LineCount
                   + " vis=" + EditorBox.GetFirstVisibleLineIndex() + ".." + EditorBox.GetLastVisibleLineIndex()
                   + " rect0top=" + rect0.Top.ToString("F1")
                   + " scroll=" + FindEditorScroll().VerticalOffset.ToString("F1");
        }
    }

    private void UpdateEditorInfo()
    {
        UpdateInfoText();
        if (_currentFile is null) { EditorInfo.Text = ""; return; }
        var size = EditorBox.Text.Length;
        var dirtyItem = _fileItems.FirstOrDefault(i => string.Equals(i.Rel, _currentRel, StringComparison.OrdinalIgnoreCase));
        if (dirtyItem is not null) dirtyItem.Dirty = IsDirty;
        EditorInfo.Text = $"{(_currentDoc?.EncodingName ?? "")} · {size:N0} 字符"
                          + (IsDirty ? " · ● 未保存" : "");
    }

    private void EditorBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_suppressDirty) return;
        UpdateEditorInfo();
        UpdateUndoButtons();
    }

    private bool ConfirmDiscard()
    {
        var r = MessageBox.Show(this, "当前文件有未保存的修改，保存吗？", "提示",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return true;
        if (r == MessageBoxResult.Yes) return !SaveCurrentFile();
        return false;
    }

    private void SaveFile_Click(object sender, RoutedEventArgs e) => SaveCurrentFile();

    private bool SaveCurrentFile()
    {
        if (_currentFile is null || _currentDoc is null) return false;
        try
        {
            TextFile.Write(_currentFile, EditorBox.Text, _currentDoc.Kind);
            _currentDoc = new TextFile.Loaded(EditorBox.Text, _currentDoc.Kind, _currentDoc.EncodingName);
            UpdateEditorInfo();
            StatusText.Text = "已保存 · " + Path.GetFileName(_currentFile);
            if (_currentRel is not null) ShowPreviewFor(_currentRel);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ReloadFile_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFile is null || _currentDoc is null) return;
        if (IsDirty && MessageBox.Show(this, "重新载入会丢弃未保存的修改，继续吗？", "确认",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            _currentDoc = TextFile.Read(_currentFile);
            _suppressDirty = true;
            SetEditorText(_currentDoc.Text);
            _suppressDirty = false;
            UpdateEditorInfo();
            if (_currentRel is not null) ShowPreviewFor(_currentRel);
        }
        catch (Exception ex) { Log("✗ 重新载入失败：" + ex.Message); }
    }

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        if (IsDirty && !SaveCurrentFile()) return;

        var dlg = new ReplaceWindow(_workspace) { Owner = this };
        dlg.ShowDialog();
        if (_currentFile is not null && _currentDoc is not null && File.Exists(_currentFile))
        {
            try
            {
                _currentDoc = TextFile.Read(_currentFile);
                _suppressDirty = true;
                SetEditorText(_currentDoc.Text);
                _suppressDirty = false;
                UpdateEditorInfo();
                if (_currentRel is not null) ShowPreviewFor(_currentRel);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- 图片替换
    private void ReplaceImage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFile is null || _workspace is null) return;
        var ext = Path.GetExtension(_currentFile);

        var dlg = new OpenFileDialog
        {
            Title = "选择替换用的图片",
            Filter = $"同格式优先 (*{ext})|*{ext}|图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|"
                     + "*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;

        if (!dlg.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
        {
            var r = MessageBox.Show(this,
                $"所选文件扩展名是 {Path.GetExtension(dlg.FileName)}，而目标文件是 {ext}。\n"
                + "内容会原样写入、文件名不变，但浏览器可能按原扩展名解析而显示异常。继续吗？",
                "扩展名不一致", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
        }

        try
        {
            File.Copy(dlg.FileName, _currentFile, overwrite: true);
            ShowImage(_currentFile);
            if (_currentRel is not null) ShowPreviewFor(_currentRel);
            StatusText.Text = "已替换图片 · " + Path.GetFileName(_currentFile) + "（文件名不变，链接无需修改）";
            Log($"🔁 替换图片 {_currentRel} ← {Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "替换失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------------------------------------------------------------- 预览
    private async Task EnsureBrowserAsync()
    {
        if (_webViewReady || Browser.CoreWebView2 is not null) return;
        try
        {
            // 显式指定用户数据目录，避免在 exe 旁边生成 xxx.exe.WebView2（便携包会被污染）
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ChmYeJiang", "WebView2");
            CoreWebView2Environment? env = null;
            try
            {
                Directory.CreateDirectory(dataDir);
                env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            }
            catch
            {
                env = null;   // 没权限就退回默认位置
            }

            if (env is null) await Browser.EnsureCoreWebView2Async();
            else await Browser.EnsureCoreWebView2Async(env);

            _webViewReady = true;
            MapWorkspace();
        }
        catch (Exception ex)
        {
            PreviewHint.Text = "WebView2 初始化失败（可能需要安装 WebView2 运行时）：" + ex.Message;
        }
    }

    private void MapWorkspace()
    {
        if (_workspace is null || Browser.CoreWebView2 is null) return;
        try
        {
            Browser.CoreWebView2.SetVirtualHostNameToFolderMapping(
                PreviewHostName, _workspace, CoreWebView2HostResourceAccessKind.Allow);
        }
        catch { }
    }

    private void ShowPreviewFor(string rel)
    {
        if (!_previewEnabled) return;

        if (IsImage(rel))
        {
            if (_workspace is not null) ShowImage(Path.Combine(_workspace, rel));
            return;
        }
        if (!IsHtml(rel))
        {
            Browser.Visibility = Visibility.Collapsed;
            ImageView.Visibility = Visibility.Collapsed;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = "这个文件没有内嵌预览（CSS / 文本）。保存后重新打包，在 CHM 或浏览器里看效果。";
            return;
        }

        ImageView.Visibility = Visibility.Collapsed;
        PreviewHint.Visibility = Visibility.Collapsed;
        Browser.Visibility = Visibility.Visible;

        // 非 UTF-8 页面（很多中文 CHM 是 GBK 且没有 meta charset）会乱码：
        // 在同目录生成一份转成 UTF-8 并补上 charset 的临时副本，相对路径仍然有效。
        var fullPath = _workspace is null ? rel : Path.Combine(_workspace, rel);
        var target = PreparePreviewTarget(rel, fullPath);
        _previewedRel = null;   // 等 NavigationCompleted 才算加载完成

        _ = EnsureBrowserAsync().ContinueWith(_ =>
        {
            try
            {
                Dispatcher.Invoke(() =>
                {
                    if (!IsLoaded) return;
                    MapWorkspace();
                    var url = $"https://{PreviewHostName}/{target}?t={DateTime.Now.Ticks}";
                    Browser.CoreWebView2?.Navigate(url);
                });
            }
            catch
            {
                // 窗口已关闭或 WebView 未就绪：忽略
            }
        });
    }

    private readonly List<string> _previewTemps = new();

    /// <summary>把非 UTF-8 页面复制成同目录的 UTF-8 临时副本（补 meta charset），返回可预览的相对路径。</summary>
    private string PreparePreviewTarget(string rel, string fullPath)
    {
        foreach (var f in _previewTemps) { try { File.Delete(f); } catch { } }
        _previewTemps.Clear();

        if (_workspace is null || !File.Exists(fullPath)) return rel;

        TextFile.Loaded loaded;
        try { loaded = TextFile.Read(fullPath); } catch { return rel; }
        if (loaded.Kind is TextFile.TextEncodingKind.Utf8 or TextFile.TextEncodingKind.Utf8Bom)
            return rel;

        try
        {
            var dir = Path.GetDirectoryName(fullPath)!;
            var tmp = Path.Combine(dir, "_preview_" + Path.GetFileName(fullPath));
            var html = System.Text.RegularExpressions.Regex.Replace(loaded.Text,
                @"<meta[^>]*charset[^>]*>", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            const string meta = "<meta charset=\"utf-8\">";
            html = System.Text.RegularExpressions.Regex.IsMatch(html, @"<head[^>]*>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                ? System.Text.RegularExpressions.Regex.Replace(html, @"(<head[^>]*>)", "$1" + meta,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                : meta + html;
            File.WriteAllText(tmp, html, new System.Text.UTF8Encoding(false));
            _previewTemps.Add(tmp);
            return Path.GetRelativePath(_workspace, tmp).Replace('\\', '/');
        }
        catch
        {
            return rel;
        }
    }

    private void CleanupPreviewTemps()
    {
        foreach (var f in _previewTemps) { try { File.Delete(f); } catch { } }
        _previewTemps.Clear();
    }

    private void ShowImage(string path)
    {
        _previewedRel = null;
        Browser.Visibility = Visibility.Collapsed;
        PreviewHint.Visibility = Visibility.Collapsed;
        ImageView.Visibility = Visibility.Visible;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            ImageView.Source = bmp;
        }
        catch (Exception ex)
        {
            ImageView.Visibility = Visibility.Collapsed;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = "图片无法显示：" + ex.Message;
        }
    }

    private void PreviewToggle_Click(object sender, RoutedEventArgs e)
    {
        _previewEnabled = !_previewEnabled;
        if (_previewEnabled)
        {
            PreviewColumn.Width = new GridLength(1, GridUnitType.Star);
            PreviewHost.Visibility = Visibility.Visible;
            PreviewToggle.Content = "隐藏预览";
            if (_currentRel is not null) ShowPreviewFor(_currentRel);
        }
        else
        {
            if (_wysiwyg)
            {
                WysiwygBox.IsChecked = false;
                _ = ExitWysiwygAsync();
            }
            PreviewColumn.Width = new GridLength(0);
            PreviewHost.Visibility = Visibility.Collapsed;
            PreviewToggle.Content = "显示预览";
        }
    }

    // ---------------------------------------------------------------- 搜索 / 新建 / 插图
    private void SearchContent_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        if (IsDirty && !SaveCurrentFile()) return;

        var win = new SearchWindow(_workspace) { Owner = this };
        win.OpenRequested += (rel, line) => OpenHitAt(rel, line);
        win.ShowDialog();
    }

    private void OpenHitAt(string rel, int line)
    {
        if (_workspace is null) return;
        if (IsDirty && !SaveCurrentFile()) return;

        if (!FileList.Items.Contains(rel))
        {
            FileFilterBox.Text = "";
            RefreshFileList();
        }
        SelectFile(rel);
        JumpToLine(line);
    }

    private void JumpToLine(int line)
    {
        if (line < 1) return;
        var text = EditorBox.Text;
        var idx = 0;
        for (var cur = 1; cur < line; cur++)
        {
            var n = text.IndexOf('\n', idx);
            if (n < 0) break;
            idx = n + 1;
        }
        var end = text.IndexOf('\n', idx);
        if (end < 0) end = text.Length;
        EditorBox.Select(idx, Math.Max(0, end - idx));
        EditorBox.ScrollToLine(Math.Max(0, line - 1));
        EditorBox.Focus();
    }

    private void NewPage_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        var name = PromptWindow.Ask(this, "新建页面", "文件名（自动补 .html）：", "new1.html",
            "会创建工作区根目录下的新页面，并把它追加到目录末尾。");
        if (name is null) return;

        if (!name.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) name += ".html";
        var path = Path.Combine(_workspace, name);
        if (File.Exists(path))
        {
            MessageBox.Show(this, "同名文件已存在：" + name, "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var title = Path.GetFileNameWithoutExtension(name);
        var html = "<!DOCTYPE html>\n<html lang=\"zh-CN\"><head><meta charset=\"utf-8\">\n"
                   + $"<title>{title}</title>\n"
                   + "<link rel=\"stylesheet\" href=\"style.css\"></head>\n<body>\n"
                   + $"<h1>{title}</h1>\n<p></p>\n</body></html>\n";
        try
        {
            File.WriteAllText(path, html, new System.Text.UTF8Encoding(false));

            var items = TocService.Load(_workspace);
            items.Add(new TocItem { Level = 1, Text = title, File = name, Anchor = "" });
            TocService.Save(_workspace, items);

            RefreshFileList();
            SelectFile(name);
            RefreshTocPanel();
            StatusText.Text = "已新建页面并加入目录";
            Log("➕ 新建页面 " + name + "（已追加到目录）");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "创建失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void InsertImage_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null || _currentFile is null || _currentDoc is null) return;

        var dlg = new OpenFileDialog
        {
            Title = "选择要插入的图片",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp",
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var assets = Path.Combine(_workspace, "assets");
            Directory.CreateDirectory(assets);
            var dest = Path.Combine(assets, Path.GetFileName(dlg.FileName));
            if (File.Exists(dest) && MessageBox.Show(this,
                    $"assets 里已有同名图片：\n{Path.GetFileName(dest)}\n\n覆盖吗？", "确认",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            File.Copy(dlg.FileName, dest, overwrite: true);

            var rel = Path.GetRelativePath(Path.GetDirectoryName(_currentFile)!, dest).Replace('\\', '/')
                .Replace(" ", "%20");
            var snippet = $"<img src=\"{rel}\" alt=\"\">";
            var caret = EditorBox.CaretIndex;
            EditorBox.SelectedText = snippet;
            EditorBox.CaretIndex = caret + snippet.Length;
            UpdateEditorInfo();
            StatusText.Text = "已插入图片 · 记得保存";
            Log("🖼 插入图片 " + rel);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "插入失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------------------------------------------------------------- 目录
    private void EditProps_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        var dlg = new DocPropsWindow(_workspace) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        StatusText.Text = "文档属性已保存 · 重新打包生效";
        Log("文档属性已保存（book.hhp 的 Title / 窗口标题 / 默认页 / 初始大小）");
    }

    private void EditIndex_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        var dlg = new IndexEditorWindow(_workspace) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            StatusText.Text = "关键字索引已保存 · 重新打包后生效";
            Log("🔖 关键字索引已保存（下次打包生成 k.hhk + Binary Index）");
        }
    }

    private void EditToc_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        var dlg = new TocEditorWindow(_workspace) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            StatusText.Text = "目录已更新 · 重新打包后生效";
            Log("📑 目录已更新（写入 toc.json，下次打包重新生成 .hhc）");
            RefreshTocPanel();
        }
    }

    // ---------------------------------------------------------------- PDF
    /// <summary>构建页的「导出 PDF…」：用当前输出目录（没有则用已打开的工作区）。</summary>
    private async void PdfFromBuild_Click(object sender, RoutedEventArgs e)
    {
        var ws = PickWorkspaceForPdf();
        if (ws is null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PDF 文件|*.pdf",
            FileName = (string.IsNullOrWhiteSpace(TitleBox.Text) ? "book" : TitleBox.Text.Trim()) + ".pdf",
            InitialDirectory = ws,
        };
        if (dlg.ShowDialog() != true) return;

        PdfBuildBtn.IsEnabled = false;
        try
        {
            SetProgress(50, "正在生成 PDF…");
            await ExportPdfToAsync(ws, dlg.FileName);
            SetProgress(100, "PDF 完成");
        }
        finally
        {
            PdfBuildBtn.IsEnabled = true;
        }
    }

    private string? PickWorkspaceForPdf()
    {
        var outDir = OutBox.Text;
        if (!string.IsNullOrWhiteSpace(outDir) && Directory.Exists(outDir)
            && Directory.EnumerateFiles(outDir, "*.html").Any())
            return outDir;
        if (_workspace is not null && Directory.Exists(_workspace)) return _workspace;

        MessageBox.Show(this, "先构建一次，或到「编辑」页打开一个工作区。", "提示",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return null;
    }

    private async Task<bool> ExportPdfToAsync(string workspace, string outPdf)
    {
        _buildWatch ??= System.Diagnostics.Stopwatch.StartNew();
        var r = await BuildService.ExportPdfAsync(workspace, outPdf, l => Log("  " + l), default, _settings.EdgePath);
        if (r.Success || File.Exists(outPdf))
        {
            StatusText.Text = "PDF 已导出：" + System.IO.Path.GetFileName(outPdf);
            Log("PDF 完成：" + outPdf);
            return true;
        }
        StatusText.Text = "PDF 导出失败：" + r.Message;
        Log("✗ PDF 导出失败：" + r.Message);
        return false;
    }

    /// <summary>供测试：走构建页同样的 PDF 导出路径（不弹对话框）。</summary>
    public async Task<bool> ExportPdfFromBuildForTestAsync(string workspace, string outPdf)
    {
        OutBox.Text = workspace;
        return await ExportPdfToAsync(workspace, outPdf);
    }

    private async Task CheckUpdateAfterStartupAsync()
    {
        try
        {
            await Task.Delay(3000);
            await CheckUpdateAsync(false);
        }
        catch { }
    }

    // ---------------------------------------------------------------- 自动更新
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync(true);

    private async Task CheckUpdateAsync(bool manual)
    {
        try
        {
            if (manual)
            {
                StatusText.Text = "正在检查更新…";
                SetProgress(15, "检查更新…");
            }

            var (info, err) = await UpdateService.CheckAsync();
            if (info is null)
            {
                if (manual)
                {
                    var msg = err is null
                        ? "已是最新版本（" + UpdateService.CurrentVersionText + "）。"
                        : "检查失败：" + err;
                    MessageBox.Show(this, msg, "检查更新", MessageBoxButton.OK, MessageBoxImage.Information);
                    StatusText.Text = msg;
                }
                return;
            }

            if (!manual && string.Equals(_settings.SkippedVersion, info.Version, StringComparison.OrdinalIgnoreCase))
                return;

            var text = "发现新版本 " + info.Version + "（当前 " + UpdateService.CurrentVersionText + "）\n\n"
                       + "现在下载并更新吗？更新包会自动下载、替换并重启程序。\n\n"
                       + "「是」= 立即更新　「否」= 稍后　「取消」= 跳过此版本";
            var r = MessageBox.Show(this, text, "发现新版本",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Information);

            if (r == MessageBoxResult.No) { StatusText.Text = "已发现新版本 " + info.Version + "，稍后再更新"; return; }
            if (r == MessageBoxResult.Cancel)
            {
                _settings.SkippedVersion = info.Version;
                _settings.Save();
                StatusText.Text = "已跳过版本 " + info.Version;
                return;
            }

            await ApplyUpdateAsync(info);
        }
        catch (Exception ex)
        {
            Log("✗ 检查更新失败：" + ex.Message);
            if (manual) MessageBox.Show(this, "检查更新失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task ApplyUpdateAsync(UpdateInfo info)
    {
        SetProgress(25, "下载更新 " + info.Version + "…");
        var zip = await UpdateService.DownloadAsync(info, (p, done, total) =>
        {
            Dispatcher.Invoke(() => SetProgress(25 + p * 60,
                $"下载 {done / 1048576.0:F1} / {Math.Max(total, info.AssetSize) / 1048576.0:F1} MB"));
        });

        SetProgress(92, "准备替换…");
        var (script, _) = UpdateService.PrepareApply(zip);
        UpdateService.RunUpdater(script);
        SetProgress(100, "即将重启…");
        MessageBox.Show(this,
            "更新已下载完成。\n\n程序会立即退出，几秒后自动重启为新版本。",
            "更新", MessageBoxButton.OK, MessageBoxImage.Information);
        Application.Current.Shutdown();
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        if (IsDirty && !SaveCurrentFile()) return;

        var dlg = new SaveFileDialog
        {
            Title = "导出 PDF",
            Filter = "PDF 文件 (*.pdf)|*.pdf",
            FileName = "book.pdf",
            InitialDirectory = _workspace,
        };
        if (dlg.ShowDialog(this) != true) return;

        SetBusy(true);
        try
        {
            Log($"=== 导出 PDF {dlg.FileName} ===");
            var r = await BuildService.ExportPdfAsync(_workspace, dlg.FileName, l => Log("  " + l), default, _settings.EdgePath);
            if (r.Success)
            {
                StatusText.Text = "PDF 已导出 · " + r.Message;
                Log("✓ " + r.Message);
                OpenPath(dlg.FileName);
            }
            else
            {
                StatusText.Text = "导出失败";
                Log("✗ " + r.Message);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "导出异常";
            Log("✗ 异常: " + ex.Message);
        }
        finally { SetBusy(false); }
    }

    // ---------------------------------------------------------------- 链接
    private void CheckLinks_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null) return;
        if (IsDirty && !SaveCurrentFile()) return;
        new LinkCheckWindow(_workspace) { Owner = this }.ShowDialog();
    }

    private void RenameFile_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null || FileList.SelectedItem is not FileItem selFi) return;
        var rel = selFi.Rel;
        if (IsDirty && !SaveCurrentFile()) return;

        var dir = Path.GetDirectoryName(rel.Replace('/', Path.DirectorySeparatorChar)) ?? "";
        var input = PromptWindow.Ask(this, "重命名文件",
            "新的文件名（可以带子目录，例如 sub/name.html）：",
            Path.GetFileName(rel),
            "重命名后会自动更新所有 href / src 引用，避免产生死链。");
        if (input is null) return;

        var newRel = string.IsNullOrEmpty(dir)
            ? input.Replace('\\', '/')
            : Path.Combine(dir, input).Replace('\\', '/');

        if (string.Equals(newRel, rel, StringComparison.OrdinalIgnoreCase)) return;

        var (files, refs, error) = WorkspaceLinks.Rename(_workspace, rel, newRel);
        if (error is not null)
        {
            MessageBox.Show(this, error, "重命名失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        Log($"🔀 重命名 {rel} → {newRel}，更新了 {refs} 处引用（{files} 个文件）");
        StatusText.Text = $"已重命名 · 更新 {refs} 处引用";

        if (string.Equals(_currentRel, rel, StringComparison.OrdinalIgnoreCase))
        {
            _currentFile = Path.Combine(_workspace, newRel);
            _currentRel = newRel;
            _currentDoc = null;
            EditorBox.Text = "";
            EditorBox.IsEnabled = false;
            SaveBtn.IsEnabled = false;
            ReloadBtn.IsEnabled = false;
        }
        RefreshFileList();
        SelectFile(newRel);
        RefreshTocPanel();
    }

    private void RevealFile_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null || FileList.SelectedItem is not FileItem selFi) return;
        var rel = selFi.Rel;
        var path = Path.Combine(_workspace, rel);
        if (!File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            { UseShellExecute = true });
        }
        catch { }
    }

    // ---------------------------------------------------------------- 改字模式（预览内编辑）
    private const string EditOnJs = """
        (function () {
          var m = document.getElementById('main');
          if (!m) m = document.body;
          if (!m) return 'no-main';
          window.__editTarget = (m.id === 'main') ? 'main' : 'body';
          window.__dirty = 0;
          m.setAttribute('contenteditable', 'true');
          m.style.outline = 'none';
          m.style.cursor = 'text';
          if (!m.__hooked) {
            m.addEventListener('input', function () { window.__dirty = 1; }, true);
            m.__hooked = true;
          }
          if (!window.__navHooked) {
            document.addEventListener('click', function (e) {
              if (!window.__blockNav) return;
              var a = e.target.closest ? e.target.closest('a') : null;
              if (!a) return;
              var main = document.getElementById('main');
              if (main && main.contains(a)) { e.preventDefault(); return; }   // 正文里的链接保持不跳
              e.preventDefault();
              var href = a.getAttribute('href') || '';
              try { window.chrome.webview.postMessage(JSON.stringify({ type: 'nav', href: href })); } catch (err) {}
            }, true);
            window.__navHooked = true;
          }
          window.__blockNav = true;
          return 'ok';
        })()
        """;

    private const string EditOffJs = """
        (function () {
          var m = document.getElementById('main');
          if (m) { m.removeAttribute('contenteditable'); m.style.outline = ''; }
          if (document.body && document.body !== m) { document.body.removeAttribute('contenteditable'); document.body.style.outline = ''; }
          window.__blockNav = false;
          return 'ok';
        })()
        """;

    private async void Wysiwyg_Click(object sender, RoutedEventArgs e)
    {
        var on = WysiwygBox.IsChecked == true;
        _settings.WysiwygDefault = on;   // 记住用户的偏好
        _settings.Save();

        if (on) await EnableWysiwygAsync();
        else await ExitWysiwygAsync();
    }

    /// <summary>进入改字模式；返回是否成功（失败时状态栏会给原因）。</summary>
    private async Task<bool> EnableWysiwygAsync()
    {
        var target = _currentRel;   // 记下请求时的页面，避免快速切换时改错文件
        if (_workspace is null || target is null || !IsHtml(target))
        {
            WysiwygBox.IsChecked = false;
            StatusText.Text = "改字模式：请先在左侧选中一个 HTML 页面";
            return false;
        }

        if (!_previewEnabled) PreviewToggle_Click(this, new RoutedEventArgs());

        await EnsureBrowserAsync();
        if (Browser.CoreWebView2 is null)
        {
            WysiwygBox.IsChecked = false;
            StatusText.Text = "改字模式：预览组件未就绪（可能缺少 WebView2 运行时）";
            return false;
        }

        StatusText.Text = "改字模式：正在准备预览…";
        if (!await EnsurePageLoadedAsync(target))
        {
            if (!string.Equals(_currentRel, target, StringComparison.OrdinalIgnoreCase)) return false;
            WysiwygBox.IsChecked = false;
            PreviewModeText.Text = "预览";
        FormatBar.Visibility = Visibility.Collapsed;
        EditBar.Visibility = Visibility.Collapsed;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = "改字模式没进得去：预览加载失败。可点「隐藏预览」再点「显示预览」重试。";
            StatusText.Text = "改字模式：预览加载失败，请稍后重试";
            return false;
        }

        // 期间用户已经切到别的页面：放弃这次进入
        if (!string.Equals(_currentRel, target, StringComparison.OrdinalIgnoreCase)) return false;

        var r = await RunJsSafeAsync(EditOnJs, 5000) ?? "";
        if (r.Contains("no-main"))
        {
            WysiwygBox.IsChecked = false;
            StatusText.Text = "改字模式：这个页面没有 <main> 正文区域，无法直接改字";
            return false;
        }

        _wysiwyg = true;
        SavePageBtn.Visibility = Visibility.Visible;
        PreviewModeText.Text = "改字模式：直接改文字";
        FormatBar.Visibility = Visibility.Visible;
        EditBar.Visibility = Visibility.Visible;
        StatusText.Text = "改字模式：在中间预览里直接编辑正文，改完点「保存页面改动」";
        return true;
    }

    /// <summary>确保预览当前显示的就是这一页：必要时导航，然后轮询到 DOM 就绪。</summary>
    private async Task<bool> EnsurePageLoadedAsync(string rel)
    {
        if (Browser.CoreWebView2 is null || _workspace is null) return false;

        if (!string.Equals(_previewedRel, rel, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                MapWorkspace();
                var target = PreparePreviewTarget(rel, Path.Combine(_workspace, rel));
                Browser.CoreWebView2.Navigate($"https://{PreviewHostName}/{target}?t={DateTime.Now.Ticks}");
            }
            catch
            {
                return false;
            }
        }

        // 轮询而不是等 NavigationCompleted：避免和 ShowPreviewFor 的导航抢事件（会收到取消的那一次）
        for (var i = 0; i < 100; i++)
        {
            try
            {
                var ready = await RunJsSafeAsync("document.readyState", 1500) ?? "";
                if (ready.Contains("complete"))
                {
                    var hasBody = await RunJsSafeAsync("document.body ? 1 : 0", 1500) ?? "";
                    if (hasBody.Contains("1"))
                    {
                        _previewedRel = rel;
                        return true;
                    }
                }
            }
            catch
            {
                // 页面还没建立文档上下文，继续等
            }
            await Task.Delay(100);
        }
        return false;
    }

    private async Task ExitWysiwygAsync()
    {
        if (!_wysiwyg) return;
        if (Browser.CoreWebView2 is not null)
        {
            var dirty = await RunJsSafeAsync("window.__dirty ? '1' : '0'", 2000) ?? "0";
            _ = await RunJsSafeAsync(EditOffJs, 2000);
            _wysiwyg = false;
            SavePageBtn.Visibility = Visibility.Collapsed;

            if (dirty.Contains("1"))
            {
                if (Quiet)
                {
                    await SavePageAsync();
                }
                else
                {
                    var r = MessageBox.Show(this, "预览里有未保存的改动，保存到文件吗？", "提示",
                        MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (r == MessageBoxResult.Yes) await SavePageAsync();
                }
            }
        }
        else
        {
            _wysiwyg = false;
            SavePageBtn.Visibility = Visibility.Collapsed;
        }
        PreviewModeText.Text = "预览";
        FormatBar.Visibility = Visibility.Collapsed;
        EditBar.Visibility = Visibility.Collapsed;
        StatusText.Text = "已退出改字模式";
    }

    private async void SavePage_Click(object sender, RoutedEventArgs e) => await SavePageAsync();

    /// <summary>执行脚本并限时：个别页面会让 ExecuteScriptAsync 卡住，超时就放弃。</summary>
    private async Task<string?> RunJsSafeAsync(string js, int timeoutMs = 3000)
    {
        if (Browser.CoreWebView2 is null) return null;
        try
        {
            var task = Browser.ExecuteScriptAsync(js);
            var done = await Task.WhenAny(task, Task.Delay(timeoutMs));
            return done == task ? await task : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<bool> SavePageAsync()
    {
        if (_currentFile is null || _currentDoc is null || Browser.CoreWebView2 is null) return false;

        string? pageHtml = null;
        try
        {
            var raw = await Browser.ExecuteScriptAsync(
                "(function(){var m=document.getElementById('main');"
                + " if (m) return m.outerHTML;"
                + " return document.body ? document.body.outerHTML : '';})()");
            pageHtml = System.Text.Json.JsonSerializer.Deserialize<string>(raw);
        }
        catch (Exception ex)
        {
            Log("✗ 取回页面内容失败：" + ex.Message);
        }
        if (string.IsNullOrEmpty(pageHtml)) return false;

        // 有 <main> 就只回写正文；第三方页面没有 <main>，整段 <body> 回写
        var isMain = System.Text.RegularExpressions.Regex.IsMatch(
            _currentDoc.Text, @"<main[\s>]",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var pattern = isMain ? @"<main[^>]*>.*?</main>" : @"<body[^>]*>.*?</body>";
        if (!System.Text.RegularExpressions.Regex.IsMatch(_currentDoc.Text, pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
                | System.Text.RegularExpressions.RegexOptions.Singleline))
        {
            Log("✗ 这个页面没有可回写的 <main> 或 <body> 区块，已取消保存");
            return false;
        }

        var updated = System.Text.RegularExpressions.Regex.Replace(
            _currentDoc.Text, pattern, _ => pageHtml,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
            | System.Text.RegularExpressions.RegexOptions.Singleline);

        if (updated == _currentDoc.Text)
        {
            StatusText.Text = "内容没有变化";
            return true;
        }

        try
        {
            TextFile.Write(_currentFile, updated, _currentDoc.Kind);
            _currentDoc = new TextFile.Loaded(updated, _currentDoc.Kind, _currentDoc.EncodingName);
            _suppressDirty = true;
            SetEditorText(updated);
            _suppressDirty = false;
            UpdateEditorInfo();
            _ = RunJsSafeAsync("window.__dirty = 0");
            StatusText.Text = "页面改动已保存 · " + Path.GetFileName(_currentFile);
            Log("✏ 预览内改字已写回 " + _currentRel);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SaveCurrentFile();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DoUndo();
            e.Handled = true;
        }
        else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DoRedo();
            e.Handled = true;
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Import_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _ = RepackWorkspaceAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Replace_Click(sender, e);
            e.Handled = true;
        }
    }
}
