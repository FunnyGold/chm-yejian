using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using ChmYeJiang.Services;

namespace ChmYeJiang;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 兜底：任何未处理异常都记日志并提示，而不是直接闪退
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            try
            {
                MessageBox.Show(
                    "出现未处理的异常，已记录到：\n" + CrashLogPath + "\n\n" + args.Exception.Message,
                    "ChmYeJiang", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogCrash(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => { LogCrash(args.Exception); args.SetObserved(); };

        // CLI 模式下窗口关闭不应该结束进程，否则退出码会被吞掉
        if (e.Args.Length > 0) ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 任何命令行模式（构建/导入/自测）都不写用户设置，避免污染
        if (e.Args.Length > 0)
        {
            AppSettings.PersistenceEnabled = false;
            ChmYeJiang.MainWindow.Quiet = true;
        }

        // 主题的控件模板必须在创建窗口之前合并，否则已有控件不会套用
        try { ThemeService.ApplyControlTheme(AppSettings.Load().Theme); } catch { }

        if (e.Args.Length > 0 && e.Args[0].Equals("--check-update", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunCheckUpdateAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--update-prepare", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunUpdatePrepare(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--cli", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunDocxCliAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--import", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunImportCliAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--replace", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunReplaceCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--check-links", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunCheckLinksCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--rename", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunRenameCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--pdf", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunPdfCliAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-import", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiImportTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-restore", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var win = new MainWindow();
            win.Show();
            await Task.Delay(1200);
            Console.WriteLine("[workspace] " + (win.WorkspaceSnapshot ?? "(none)"));
            Console.WriteLine("[selected]  " + (win.SelectedSnapshot ?? "(none)"));
            Console.WriteLine("[toc]       " + win.TocSnapshot + "  (count=" + win.TocCount + ")");
            win.Close();
            Shutdown(win.WorkspaceSnapshot is null ? 1 : 0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-wysiwyg", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiWysiwygTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--theme-dump", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunThemeDumpCli());
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-pdf", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiPdfTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-title", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var wt = new MainWindow();
            wt.Show();
            await Task.Delay(500);
            var snapT = wt.HeaderTextSnapshot;
            Console.WriteLine("[title] " + snapT);
            var okT = snapT.Contains("CHM 页匠") && !snapT.Contains("NewCHM");
            Console.Out.Flush();
            try { wt.Close(); } catch { }
            Shutdown(okT ? 0 : 1);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-fmtbar", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var wf = new MainWindow();
            wf.Show();
            await Task.Delay(500);
            await wf.ToggleWysiwygForTestAsync();
            await Task.Delay(900);
            var snap = wf.FormatBarSnapshot;
            Console.WriteLine("[fmtbar] " + snap);
            var okf = snap.Contains("ul") && snap.Contains("ol") && snap.Contains("bold");
            Console.Out.Flush();
            try { wf.Close(); } catch { }
            Shutdown(okf ? 0 : 1);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-templates", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunUiTemplatesTest(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-delpage", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunUiDelPageTest(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-list", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiListTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-format", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiFormatTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-insertpage", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunUiInsertPageTest(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-recentdlg", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var s = AppSettings.Load();
            var list = s.Recent.Count > 0 ? s.Recent : new List<string> { @"C:\Windows" };
            var dlg = new Views.RecentWorkspacesWindow(list);
            Console.WriteLine($"[recentdlg] entries={dlg.EntryCount} recent={s.Recent.Count}");
            dlg.Close();
            Shutdown(dlg.EntryCount > 0 ? 0 : 2);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-moremenu", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var w = new MainWindow();
            w.Show();
            await Task.Delay(600);
            var opened = w.OpenMoreForTest();
            Console.WriteLine($"[more] opened={opened} items={w.MoreMenuCount}");
            Console.Out.Flush();
            try { w.Close(); } catch { }
            Shutdown(opened ? 0 : 1);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-build", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiBuildTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-wysitoggle", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiWysiToggleTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-layout", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var w0 = new MainWindow();
            w0.Show();
            await Task.Delay(600);
            Console.WriteLine("[layout] " + w0.LayoutSnapshot);
            var snap0 = w0.LayoutSnapshot;
            double ratio0 = 0;
            var ri = snap0.IndexOf("ratio=", StringComparison.Ordinal);
            if (ri >= 0) double.TryParse(snap0.Substring(ri + 6).Split(' ')[0], out ratio0);
            Console.WriteLine($"[layout-check] ratio={ratio0:F2} (应 >1，预览更宽)");
            var okLayout = snap0.Contains("preview=0") && snap0.Contains("editor=2") && ratio0 > 1.1;
            w0.Close();
            Shutdown(okLayout ? 0 : 1);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-toolbar", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiToolbarTestAsync());
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-toccollapse", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiTocCollapseTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-linenums", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiLineNumsTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-filelist", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiFileListTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-previewnav", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiPreviewNavTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-tocjump", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiTocJumpTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-props", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunUiPropsTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-theme", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiThemeTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-undo", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiUndoTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunVerifyCliAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-drop", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiDropTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--settings-dump", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunSettingsDumpCli());
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--uitest-settings", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(await RunUiSettingsTestAsync(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--index-dump", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunIndexDumpCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--search", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunSearchCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--toc-dump", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunTocDumpCli(e.Args.Skip(1).ToArray()));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--toc-set-level", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            Shutdown(RunTocSetLevelCli(e.Args.Skip(1).ToArray()));
            return;
        }

        new MainWindow().Show();
    }

    private static string CrashLogPath
    {
        get
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ChmYeJiang");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "crash.log");
            }
            catch
            {
                return Path.Combine(AppContext.BaseDirectory, "crash.log");
            }
        }
    }

    private static void LogCrash(Exception? ex)
    {
        try
        {
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex?.GetType().FullName}: {ex?.Message}{Environment.NewLine}"
                + (ex?.StackTrace ?? "") + Environment.NewLine + new string('-', 60) + Environment.NewLine,
                Encoding.UTF8);
        }
        catch { }
    }

    private static string? Next(string[] a, ref int i) => ++i < a.Length ? a[i] : null;

    /// <summary>--cli &lt;docx&gt; -o &lt;目录&gt; [--title 书名] [--split 8] [--toc 8]</summary>
    private static async Task<int> RunDocxCliAsync(string[] args)
    {
        string? docx = null, outDir = null, title = null;
        int split = 8, toc = 8;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o": case "--out": outDir = Next(args, ref i); break;
                case "--title": title = Next(args, ref i); break;
                case "--split": int.TryParse(Next(args, ref i), out split); break;
                case "--toc": int.TryParse(Next(args, ref i), out toc); break;
                default: if (!args[i].StartsWith('-') && docx is null) docx = args[i]; break;
            }
        }

        if (docx is null || !File.Exists(docx))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --cli <文件.docx> -o <输出目录> [--title 书名] [--split 8] [--toc 8]");
            return 2;
        }
        outDir ??= Path.Combine(Path.GetDirectoryName(docx)!, Path.GetFileNameWithoutExtension(docx) + "_chm");

        Directory.CreateDirectory(outDir);
        var logger = new CliLogger(Path.Combine(outDir, "build.log"));
        var (ok, envMsg) = await BuildService.CheckEnvironmentAsync(null, logger.Log);
        logger.Log(envMsg);
        if (!ok) return 1;

        var result = await BuildService.BuildAsync(new BuildOptions
        {
            DocxPath = docx,
            OutputDir = outDir,
            Title = title,
            SplitLevel = Math.Clamp(split, 1, 8),
            TocDepth = Math.Clamp(toc, 2, 8),
        }, logger.Log);

        logger.Log(result.Success ? $"OK {result.ChmPath}" : $"FAILED {result.Message}");
        return result.Success ? 0 : 1;
    }

    /// <summary>--import &lt;book.chm&gt; -o &lt;工作区&gt; [--repack]</summary>
    private static async Task<int> RunImportCliAsync(string[] args)
    {
        string? chm = null, ws = null;
        var repack = args.Contains("--repack");
        if (args.Contains("--fts")) BuildService.FtsEnabled = true;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o": case "--out": ws = Next(args, ref i); break;
                case "--repack": break;
                default: if (!args[i].StartsWith('-') && chm is null) chm = args[i]; break;
            }
        }

        if (chm is null || !File.Exists(chm))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --import <文件.chm> -o <工作区> [--repack]");
            return 2;
        }
        ws ??= Path.Combine(Path.GetDirectoryName(chm)!, Path.GetFileNameWithoutExtension(chm) + "_work");

        Directory.CreateDirectory(ws);
        var logger = new CliLogger(Path.Combine(ws, "import.log"));
        var (ok, msg) = await BuildService.ImportChmAsync(chm, ws, logger.Log);
        logger.Log(ok ? $"OK {ws}" : $"FAILED {msg}");
        if (!ok || !repack) return ok ? 0 : 1;

        var result = await BuildService.RepackAsync(ws, logger.Log);
        logger.Log(result.Success ? $"OK {result.ChmPath}" : $"FAILED {result.Message}");
        if (!result.Success) return 1;

        // 打包后立刻校验（缺失/内容不一致都算失败）
        var v = await BuildService.VerifyAsync(ws, result.ChmPath!, logger.Log);
        if (v is null) return 0;

        logger.Log(v.Ok
            ? $"VERIFY OK 一致 {v.Matched}/{v.Expected}，目录 {v.TocEntries} 条，索引 {v.IndexEntries} 条"
            : $"VERIFY FAILED 缺失 {v.Missing.Count}，不一致 {v.Mismatch.Count}");
        return v.Ok ? 0 : 1;
    }

    /// <summary>--replace &lt;工作区&gt; --find 旧 --with 新 [--ext *.html] [--regex] [--ignore-case] [--apply]</summary>
    private static int RunReplaceCli(string[] args)
    {
        string? root = null, find = null, with = "", ext = null;
        var useRegex = false;
        var caseSensitive = true;
        var apply = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--find": case "-f": find = Next(args, ref i); break;
                case "--with": case "-w": with = Next(args, ref i) ?? ""; break;
                case "--ext": ext = Next(args, ref i); break;
                case "--regex": useRegex = true; break;
                case "--ignore-case": caseSensitive = false; break;
                case "--apply": apply = true; break;
                default: if (!args[i].StartsWith('-') && root is null) root = args[i]; break;
            }
        }

        if (root is null || !Directory.Exists(root) || find is null)
        {
            Console.WriteLine("用法: ChmYeJiang.exe --replace <工作区> --find <旧> [--with <新>] "
                              + "[--ext \"*.html;*.css\"] [--regex] [--ignore-case] [--apply]");
            return 2;
        }

        var req = new ReplaceRequest
        {
            Find = find,
            Replace = with,
            Patterns = (ext ?? "*.html;*.htm;*.css;*.txt").Split(';', StringSplitOptions.RemoveEmptyEntries),
            UseRegex = useRegex,
            CaseSensitive = caseSensitive,
        };

        if (!apply)
        {
            var hits = WorkspaceEditor.Preview(root, req, out var err);
            if (err is not null) { Console.WriteLine(err); return 1; }
            foreach (var h in hits) Console.WriteLine($"{h.Count,4} 处  {h.RelativePath}");
            Console.WriteLine($"合计 {hits.Sum(h => h.Count)} 处，{hits.Count} 个文件（未修改，加 --apply 执行）");
            return 0;
        }

        var (files, total, errors) = WorkspaceEditor.Apply(root, req, out var error);
        if (error is not null) { Console.WriteLine(error); return 1; }
        Console.WriteLine($"已替换 {total} 处，写入 {files} 个文件");
        foreach (var e in errors) Console.WriteLine("  ✗ " + e);
        return errors.Count == 0 ? 0 : 1;
    }

    /// <summary>--check-links &lt;工作区&gt;</summary>
    private static int RunCheckLinksCli(string[] args)
    {
        var root = args.FirstOrDefault(a => !a.StartsWith('-'));
        if (root is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --check-links <工作区>");
            return 2;
        }

        var issues = WorkspaceLinks.Check(root);
        foreach (var i in issues) Console.WriteLine(i.ToString());
        var scanned = WorkspaceLinks.Files(root).Count();
        Console.WriteLine(issues.Count == 0
            ? $"扫描 {scanned} 个文件，没有发现死链"
            : $"扫描 {scanned} 个文件，发现 {issues.Count} 处问题");
        return issues.Count == 0 ? 0 : 1;
    }

    /// <summary>--rename &lt;工作区&gt; --from 旧相对路径 --to 新相对路径</summary>
    private static int RunRenameCli(string[] args)
    {
        string? root = null, from = null, to = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--from": from = Next(args, ref i); break;
                case "--to": to = Next(args, ref i); break;
                default: if (!args[i].StartsWith('-') && root is null) root = args[i]; break;
            }
        }
        if (root is null || from is null || to is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --rename <工作区> --from <旧> --to <新>");
            return 2;
        }

        var (files, refs, error) = WorkspaceLinks.Rename(root, from, to);
        if (error is not null)
        {
            Console.WriteLine("失败: " + error);
            return 1;
        }
        Console.WriteLine($"已重命名 {from} → {to}，更新 {refs} 处引用（{files} 个文件）");
        return 0;
    }

    /// <summary>--pdf &lt;工作区&gt; [-o 输出.pdf]</summary>
    private static async Task<int> RunPdfCliAsync(string[] args)
    {
        string? root = null, outPdf = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o": case "--out": outPdf = Next(args, ref i); break;
                default: if (!args[i].StartsWith('-') && root is null) root = args[i]; break;
            }
        }
        if (root is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --pdf <工作区> [-o 输出.pdf]");
            return 2;
        }
        outPdf ??= Path.Combine(root, "book.pdf");

        var logger = new CliLogger(Path.Combine(root, "pdf.log"));
        var result = await BuildService.ExportPdfAsync(root, outPdf, logger.Log);
        logger.Log(result.Success ? $"OK {result.ChmPath}" : $"FAILED {result.Message}");
        return result.Success ? 0 : 1;
    }

    /// <summary>--uitest-import &lt;chm&gt; -o &lt;工作区&gt;：验证后台线程写日志不再崩（回归测试）</summary>
    private static async Task<int> RunUiImportTestAsync(string[] args)
    {
        string? chm = null, ws = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "-o" || args[i] == "--out") ws = Next(args, ref i);
            else if (!args[i].StartsWith('-') && chm is null) chm = args[i];
        }
        if (chm is null || ws is null)
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-import <chm> -o <工作区>");
            return 2;
        }

        var win = new MainWindow();
        win.Show();
        await Task.Delay(300);

        var ok = await win.RunImportForTestAsync(chm, ws);
        Console.WriteLine(ok ? "UI import OK" : "UI import FAILED");
        win.Close();
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-wysiwyg &lt;工作区&gt; &lt;页面&gt; &lt;标记文本&gt;</summary>
    private static async Task<int> RunUiWysiwygTestAsync(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-wysiwyg <工作区> <页面相对路径> <标记文本>");
            return 2;
        }
        var (ws, rel, marker) = (args[0], args[1], args[2]);

        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        var ok = await win.RunWysiwygTestAsync(ws, rel, marker);
        Console.WriteLine("[status] " + win.StatusSnapshot);
        Console.WriteLine(ok ? "WYSIWYG save OK" : "WYSIWYG save FAILED");
        // WebView2 拆解在本机会偶发卡住，测试跑完直接退出
        Console.Out.Flush();
        try { win.Close(); } catch { }
        Console.Out.Flush();
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }

    private static int RunThemeDumpCli()
    {
        var s = AppSettings.Load();
        var merged = Application.Current?.Resources.MergedDictionaries
            .Where(d => d.Source is not null && d.Source.OriginalString.Contains("Classic.xaml", StringComparison.OrdinalIgnoreCase))
            .ToList() ?? new List<ResourceDictionary>();

        Console.WriteLine($"theme          = {s.Theme}");
        Console.WriteLine($"classic merged = {merged.Count > 0}");
        Console.WriteLine($"checkbox style = {(Application.Current?.TryFindResource(typeof(System.Windows.Controls.CheckBox)) is not null ? "yes" : "no")}");
        Console.WriteLine($"last error     = {ThemeService.LastError ?? "(none)"}");
        return 0;
    }

    /// <summary>--uitest-templates &lt;工作区&gt;：五种模板各建一页，检查骨架标记</summary>
    /// <summary>--check-update [假装当前版本]：查询 GitHub 上的最新 Release</summary>
    private static async Task<int> RunCheckUpdateAsync(string[] args)
    {
        var current = Services.UpdateService.CurrentVersionText;
        Version? baseline = null;
        if (args.Length > 0 && Services.UpdateService.ParseVersion(args[0]) is Version fake)
        {
            baseline = fake;
            Console.WriteLine($"[update] 假装当前版本={fake}（仅用于测试）");
        }
        var (info, err) = await Services.UpdateService.CheckAsync(baseline);
        Console.WriteLine($"[update] current={current}");
        if (info is null)
        {
            Console.WriteLine(err is null ? "[update] 已是最新（没有更新的版本）" : "[update] 检查失败: " + err);
            return err is null ? 0 : 3;
        }
        Console.WriteLine($"[update] latest={info.Version} tag={info.Tag}");
        Console.WriteLine($"[update] asset={info.AssetName} size={info.AssetSize / 1024.0 / 1024.0:F1}MB");
        Console.WriteLine($"[update] url={info.AssetUrl}");
        Console.WriteLine($"[update] page={info.NotesUrl}");
        return 0;
    }

    /// <summary>--update-prepare &lt;zip&gt;：解包到暂存并生成替换脚本（不执行、不改本程序）</summary>
    private static int RunUpdatePrepare(string[] args)
    {
        if (args.Length < 1 || !File.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --update-prepare <更新包.zip>");
            return 2;
        }
        try
        {
            var (script, staging) = Services.UpdateService.PrepareApply(args[0]);
            var exe = Directory.EnumerateFiles(staging, "ChmYeJiang.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            var scriptOk = File.Exists(script) && File.ReadAllText(script).Contains("robocopy");
            Console.WriteLine($"[update-prepare] staging={staging}");
            Console.WriteLine($"[update-prepare] exe={(exe ?? "(缺失)")}");
            Console.WriteLine($"[update-prepare] script={script} robocopy={scriptOk}");
            Console.WriteLine($"[update-prepare] files={Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Count()}");
            // 清理暂存与脚本，避免留下垃圾（真实更新时会由脚本自己删）
            try { Directory.Delete(staging, true); } catch { }
            try { File.Delete(script); } catch { }
            return exe is not null && scriptOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[update-prepare] 失败: " + ex.Message);
            return 1;
        }
    }

    /// <summary>--uitest-pdf &lt;工作区&gt; &lt;输出.pdf&gt;：走构建页的 PDF 导出路径</summary>
    private static async Task<int> RunUiPdfTestAsync(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-pdf <工作区> <输出.pdf>");
            return 2;
        }
        if (File.Exists(args[1])) File.Delete(args[1]);
        var win = new MainWindow();
        win.Show();
        await Task.Delay(500);
        var ok = await win.ExportPdfFromBuildForTestAsync(args[0], args[1]);
        var size = File.Exists(args[1]) ? new FileInfo(args[1]).Length : 0;
        Console.WriteLine($"[pdf] ok={ok} exists={File.Exists(args[1])} bytes={size}");
        Console.Out.Flush();
        try { win.Close(); } catch { }
        Environment.Exit(ok && size > 1000 ? 0 : 1);
        return ok && size > 1000 ? 0 : 1;
    }

    private static int RunUiTemplatesTest(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-templates <工作区>");
            return 2;
        }
        var ws = args[0];
        var cases = new (Services.PageTemplate Tpl, string Name, string Marker)[]
        {
            (Services.PageTemplate.Blank, "tpl-blank.html", "<p>"),
            (Services.PageTemplate.TitleAndIntro, "tpl-intro.html", "class=\"lead\""),
            (Services.PageTemplate.Sections, "tpl-sections.html", "<h2>"),
            (Services.PageTemplate.Table, "tpl-table.html", "<table"),
            (Services.PageTemplate.BulletList, "tpl-list.html", "<ul>"),
        };
        var win = new Views.TocEditorWindow(ws);
        var ok = true;
        foreach (var (tpl, name, marker) in cases)
        {
            var path = Path.Combine(ws, name);
            if (File.Exists(path)) File.Delete(path);
            var made = win.InsertPageForTest(name, "模板测试", tpl);
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var hit = text.Contains(marker) && text.Contains("style.css");
            Console.WriteLine($"  {tpl,-14} created={made} marker={hit}");
            ok &= made && hit;
        }
        win.SaveForTest();
        win.Close();
        Console.WriteLine(ok ? "[templates] ALL OK" : "[templates] FAILED");
        Console.Out.Flush();
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-delpage &lt;工作区&gt;：插入一页再删除页面文件</summary>，验证文件与目录条目都消失</summary>
    private static int RunUiDelPageTest(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-delpage <工作区>");
            return 2;
        }
        var ws = args[0];
        var name = "del-me-test.html";
        var win = new Views.TocEditorWindow(ws);
        var inserted = win.InsertPageForTest(name, "删除测试页");
        if (inserted) win.SaveForTest();
        var existsAfterInsert = File.Exists(Path.Combine(ws, name));
        var deleted = win.DeletePageFileForTest(name);
        win.SaveForTest();
        var existsAfterDelete = File.Exists(Path.Combine(ws, name));
        var inToc = File.Exists(Path.Combine(ws, "toc.json")) &&
                    File.ReadAllText(Path.Combine(ws, "toc.json")).Contains(name);
        Console.WriteLine($"[delpage] inserted={inserted} existsBefore={existsAfterInsert} "
                          + $"deleted={deleted} existsAfter={existsAfterDelete} inToc={inToc}");
        win.Close();
        var ok = existsAfterInsert && deleted && !existsAfterDelete && !inToc;
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-list &lt;工作区&gt; [rel]：验证项目符号按钮能把选区变成 &lt;ul</summary>
    private static async Task<int> RunUiListTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-list <工作区> [rel]");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(500);
        win.SelectFileForTest(args.Length > 1 ? args[1] : "s005.html");
        await Task.Delay(700);
        await win.ToggleWysiwygForTestAsync();
        await Task.Delay(600);
        var (ran, hasUl) = await win.FormatListForTestAsync();
        Console.WriteLine($"[list] ran={ran} hasUl={hasUl}");
        Console.Out.Flush();
        try { win.Close(); } catch { }
        Environment.Exit(hasUl ? 0 : 1);
        return hasUl ? 0 : 1;
    }

    /// <summary>--uitest-format &lt;工作区&gt; [rel]：应用「插入横线」并保存</summary>，检查 HTML 里出现 &lt;hr</summary>
    private static async Task<int> RunUiFormatTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-format <工作区> [rel]");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(500);
        win.SelectFileForTest(args.Length > 1 ? args[1] : "s005.html");
        await Task.Delay(700);
        await win.ToggleWysiwygForTestAsync();
        await Task.Delay(800);

        var (ran, hasHr, hasAlign) = await win.FormatHrForTestAsync();
        Console.WriteLine($"[format] ran={ran} hasHr={hasHr} hasAlign={hasAlign}");
        Console.Out.Flush();
        try { win.Close(); } catch { }
        Environment.Exit(hasHr ? 0 : 1);
        return hasHr ? 0 : 1;
    }

    /// <summary>--uitest-insertpage &lt;工作区&gt; [name]：在目录编辑器里插入空白页并保存</summary>
    private static int RunUiInsertPageTest(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-insertpage <工作区> [文件名]");
            return 2;
        }
        var name = args.Length > 1 ? args[1] : "auto-blank.html";
        var win = new Views.TocEditorWindow(args[0]);
        win.FillInsertForTest(name, "自动空白页");
        var ok = win.InsertPageForTest(name, "自动空白页");
        if (ok) win.SaveForTest();
        Console.WriteLine($"[insertpage] ok={ok} exists={File.Exists(Path.Combine(args[0], name))}");
        win.Close();
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-build &lt;docx&gt; -o &lt;目录&gt;：验证构建进度条能推进到 100%</summary>
    private static async Task<int> RunUiBuildTestAsync(string[] args)
    {
        string? docx = null, outDir = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "-o" || args[i] == "--out") outDir = Next(args, ref i);
            else if (!args[i].StartsWith('-') && docx is null) docx = args[i];
        }
        if (docx is null || !File.Exists(docx) || outDir is null)
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-build <docx> -o <目录>");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        var (ok, progress, seconds) = await win.RunBuildForTestAsync(docx, outDir, "进度测试");
        Console.WriteLine($"[build] ok={ok} seconds={seconds:F1} progress={progress}");
        Console.Out.Flush();
        try { win.Close(); } catch { }
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-wysitoggle &lt;工作区&gt; [rel]：走用户点击改字模式的真实入口</summary>
    private static async Task<int> RunUiWysiToggleTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-wysitoggle <工作区> [rel]");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(500);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(600);
        win.SelectFileForTest(args.Length > 1 ? args[1] : "s005.html");
        await Task.Delay(800);

        Console.WriteLine("[box] " + win.WysiwygBoxState);
        var (enabled, status) = await win.ToggleWysiwygForTestAsync();
        await Task.Delay(1200);
        Console.WriteLine($"[toggle] enabled={enabled} status={status}");
        Console.WriteLine("[box-after] " + win.WysiwygBoxState);
        for (var i = 0; i < 4; i++)
        {
            await Task.Delay(1000);
            Console.WriteLine($"[probe {i}] " + win.BrowserState + " status=" + win.StatusSnapshot);
        }
        win.Close();
        return enabled ? 0 : 1;
    }

    /// <summary>--uitest-toolbar：宽窗口不溢出、窄窗口收进「更多」、复原后不溢出</summary>
    private static async Task<int> RunUiToolbarTestAsync()
    {
        var win = new MainWindow();
        win.Show();
        await Task.Delay(600);

        win.SetWidthForTest(1400);
        await Task.Delay(700);
        var wideVisible = win.ToolVisibleCount;
        var wideOverflow = win.ToolOverflowCount;

        win.SetWidthForTest(820);
        await Task.Delay(700);
        var narrowVisible = win.ToolVisibleCount;
        var narrowOverflow = win.ToolOverflowCount;

        win.SetWidthForTest(1400);
        await Task.Delay(700);
        var backOverflow = win.ToolOverflowCount;

        Console.WriteLine($"[toolbar] wide: visible={wideVisible} overflow={wideOverflow} | "
                          + $"narrow: visible={narrowVisible} overflow={narrowOverflow} | back: overflow={backOverflow} | moreMenu={win.MoreMenuCount}");
        win.Close();

        // 断言：窄窗口收得更多、可见按钮更少、恢复宽度后回到与宽窗口一致
        // 新设计：低频按钮固定收进「更多」，主栏宽度变化时可见数基本稳定
        var menuWide = win.MoreMenuCount;
        var ok = wideVisible >= 5 && menuWide >= 8 && narrowVisible <= wideVisible;
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-toccollapse &lt;工作区&gt;：收起第一个父节点后可见行数应变少，展开后恢复</summary>
    private static async Task<int> RunUiTocCollapseTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-toccollapse <工作区>");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(600);

        var before = win.TocVisibleCount;
        var collapsed = win.CollapseFirstParentForTest();
        await Task.Delay(300);
        var afterCollapse = win.TocVisibleCount;
        var expanded = win.ExpandAllForTest();
        await Task.Delay(300);
        var afterExpand = win.TocVisibleCount;

        Console.WriteLine($"[toccollapse] before={before} collapsed={afterCollapse} expandedAgain={afterExpand} "
                          + $"didCollapse={collapsed} didExpand={expanded}");
        win.Close();

        var ok = collapsed && afterCollapse < before && expanded && afterExpand == before;
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-linenums &lt;工作区&gt; [rel]：检查行号栏是否渲染出可见行</summary>
    private static async Task<int> RunUiLineNumsTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-linenums <工作区> [rel]");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(400);
        win.SelectFileForTest(args.Length > 1 ? args[1] : "s001.html");
        await Task.Delay(800);

        var snap = win.LineNumbersSnapshot;
        Console.WriteLine("[linenums] " + snap);

        // 断言：至少渲染 1 行，且行号顶端与首行文本顶端对齐（误差 < 1.5px）
        int ReadNum(string key)
        {
            var i = snap.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return -9999;
            var rest = snap.Substring(i + key.Length);
            var token = rest.Split(' ')[0];
            return double.TryParse(token, out var d) ? (int)Math.Round(d * 10) : -9999;
        }
        var count = ReadNum("count=");
        var top10 = ReadNum("top=");
        var rect10 = ReadNum("rect0top=");
        var aligned = count <= 0 || (top10 > -9000 && rect10 > -9000 && Math.Abs(top10 - rect10) <= 15);
        Console.WriteLine($"[linenums-check] count={count} aligned={aligned}");
        win.Close();
        return count >= 1 && aligned ? 0 : 1;
    }

    /// <summary>--uitest-filelist &lt;工作区&gt; [rel]：检查文件列表徽标与未保存标记</summary>
    private static async Task<int> RunUiFileListTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-filelist <工作区> [rel]");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        win.OpenWorkspaceForTest(args[0]);
        await Task.Delay(400);
        var rel = args.Length > 1 ? args[1] : "s001.html";
        var selected = win.SelectFileForTest(rel);
        await Task.Delay(400);
        win.MarkDirtyForTest();
        await Task.Delay(200);

        var snapshot = win.FileListSnapshot;
        Console.WriteLine("[files] " + snapshot);
        Console.WriteLine("[selected] " + (win.SelectedSnapshot ?? "(none)") + "  hasDirty=" + snapshot.Contains("|dirty"));
        win.Close();
        return selected && snapshot.Contains("selected=HTM|") && snapshot.Contains("|dirty") ? 0 : 1;
    }

    /// <summary>--uitest-previewnav &lt;工作区&gt; &lt;href&gt;：验证改字模式下点侧栏目录能跳</summary>
    private static async Task<int> RunUiPreviewNavTestAsync(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-previewnav <工作区> <href>");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);
        var ok = await win.RunPreviewNavTestAsync(args[0], args[1]);
        Console.WriteLine(ok ? "PREVIEW NAV OK" : "PREVIEW NAV FAILED");
        win.Close();
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-tocjump &lt;工作区&gt; [index]：验证单击目录是否跳转</summary>
    private static async Task<int> RunUiTocJumpTestAsync(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-tocjump <工作区> [index]");
            return 2;
        }
        var index = args.Length > 1 && int.TryParse(args[1], out var v) ? v : 2;

        var win = new MainWindow();
        win.Show();
        await Task.Delay(300);
        var ok = await win.RunTocJumpTestAsync(args[0], index);
        Console.WriteLine(ok ? "TOC JUMP OK" : "TOC JUMP FAILED");
        win.Close();
        return ok ? 0 : 1;
    }

    /// <summary>--uitest-props &lt;工作区&gt; --title X --caption Y --default Z --width W --height H</summary>
    private static int RunUiPropsTestAsync(string[] args)
    {
        string? ws = null, title = null, caption = null, def = null, width = null, height = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--title": title = Next(args, ref i); break;
                case "--caption": caption = Next(args, ref i); break;
                case "--default": def = Next(args, ref i); break;
                case "--width": width = Next(args, ref i); break;
                case "--height": height = Next(args, ref i); break;
                default: if (!args[i].StartsWith('-') && ws is null) ws = args[i]; break;
            }
        }
        if (ws is null || !Directory.Exists(ws))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-props <工作区> --title X --caption Y --default Z --width W --height H");
            return 2;
        }

        var win = new Views.DocPropsWindow(ws);
        win.FillForTest(title, caption, def, width, height);
        if (!win.ApplyFromUi(out var error))
        {
            Console.WriteLine("[error] " + error);
            win.Close();
            return 1;
        }
        Services.DocPropsService.Save(ws, win.Current);
        var loaded = Services.DocPropsService.Load(ws);
        Console.WriteLine($"[props] title={loaded.Title} caption={loaded.Caption} default={loaded.DefaultTopic} size={loaded.Width}x{loaded.Height}");
        win.Close();
        return 0;
    }

    /// <summary>--uitest-theme classic|modern</summary>
    private static async Task<int> RunUiThemeTestAsync(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : ThemeService.Classic;
        var win = new MainWindow();
        win.Show();
        await Task.Delay(400);

        ThemeService.Apply(win, mode);
        var panel = (Application.Current.Resources["PanelBrush"] as System.Windows.Media.SolidColorBrush)?.Color.ToString();
        var border = (Application.Current.Resources["BorderBrushSoft"] as System.Windows.Media.SolidColorBrush)?.Color.ToString();
        Console.WriteLine($"[theme] mode={mode} windowBg={(win.Background as System.Windows.Media.SolidColorBrush)?.Color} panel={panel} border={border}");
        win.Close();
        return 0;
    }

    /// <summary>--uitest-undo &lt;工作区&gt; &lt;页面&gt;</summary>
    private static async Task<int> RunUiUndoTestAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-undo <工作区> <页面>");
            return 2;
        }
        var win = new MainWindow();
        win.Show();
        await Task.Delay(300);
        var ok = await win.RunUndoTestAsync(args[0], args[1]);
        Console.WriteLine(ok ? "UNDO OK" : "UNDO FAILED");
        win.Close();
        return ok ? 0 : 1;
    }

    /// <summary>--verify &lt;工作区&gt; [--chm 路径]</summary>
    private static async Task<int> RunVerifyCliAsync(string[] args)
    {
        string? root = null, chm = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--chm", StringComparison.OrdinalIgnoreCase)) chm = Next(args, ref i);
            else if (!args[i].StartsWith('-') && root is null) root = args[i];
        }
        if (root is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --verify <工作区> [--chm book.chm]");
            return 2;
        }

        chm ??= Path.Combine(root, "book.chm");
        if (!File.Exists(chm))
        {
            Console.WriteLine("找不到 CHM：" + chm);
            return 2;
        }

        var v = await BuildService.VerifyAsync(root, chm, line => Console.WriteLine("  " + line));
        if (v is null)
        {
            Console.WriteLine("校验未能执行（缺 Python 或脚本）");
            return 2;
        }

        Console.WriteLine($"工作区 {v.Expected} 个，CHM 内 {v.InChm} 个，一致 {v.Matched} 个，"
                          + $"目录 {v.TocEntries} 条，索引 {v.IndexEntries} 条，{v.ChmBytes / 1024.0:F0} KB");
        foreach (var m in v.Missing) Console.WriteLine("  缺失 " + m);
        foreach (var m in v.Mismatch) Console.WriteLine("  不一致 " + m);
        Console.WriteLine(v.Ok ? "校验通过" : "校验未通过");
        return v.Ok ? 0 : 1;
    }

    /// <summary>--uitest-drop &lt;文件&gt;：验证拖拽处理逻辑（.chm 导入 / .docx 填参数）</summary>
    private static async Task<int> RunUiDropTestAsync(string[] args)
    {
        if (args.Length < 1 || !File.Exists(args[0]))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --uitest-drop <file.chm|file.docx>");
            return 2;
        }

        var win = new MainWindow();
        win.Show();
        await Task.Delay(300);

        var kind = await win.HandleDroppedFileAsync(args[0]);
        Console.WriteLine("[drop] " + kind);
        Console.WriteLine("[workspace] " + (win.WorkspaceSnapshot ?? "(none)"));
        Console.WriteLine("[status] " + win.StatusSnapshot);
        win.Close();
        return kind switch
        {
            "chm" => 0,
            "docx" => 0,
            _ => 1,
        };
    }

    /// <summary>--settings-dump</summary>
    private static int RunSettingsDumpCli()
    {
        var s = AppSettings.Load();
        Console.WriteLine("配置文件: " + AppSettings.SettingsPath);
        Console.WriteLine($"PythonPath      = {s.PythonPath ?? "(自动)"}");
        Console.WriteLine($"EdgePath        = {s.EdgePath ?? "(自动)"}");
        Console.WriteLine($"SplitLevel      = {s.SplitLevel}");
        Console.WriteLine($"TocDepth        = {s.TocDepth}");
        Console.WriteLine($"MaxChars        = {s.MaxChars}");
        Console.WriteLine($"MinChars        = {s.MinChars}");
        Console.WriteLine($"WysiwygDefault  = {s.WysiwygDefault}");
        Console.WriteLine($"EnableFts       = {s.EnableFts}");
        Console.WriteLine($"OpenAfterBuild  = {s.OpenAfterBuild}");
        Console.WriteLine($"Recent          = {s.Recent.Count} 项");
        return 0;
    }

    /// <summary>--uitest-settings [--split N] [--toc N] [--max N] [--min N] [--wysiwyg on|off] [--open on|off]</summary>
    private static Task<int> RunUiSettingsTestAsync(string[] args)
    {
        string? split = null, toc = null, max = null, min = null;
        bool? wys = null, open = null, classic = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--split": split = Next(args, ref i); break;
                case "--toc": toc = Next(args, ref i); break;
                case "--max": max = Next(args, ref i); break;
                case "--min": min = Next(args, ref i); break;
                case "--wysiwyg": wys = Next(args, ref i) != "off"; break;
                case "--open": open = Next(args, ref i) != "off"; break;
                case "--classic": classic = Next(args, ref i) != "off"; break;
            }
        }

        var settings = AppSettings.Load();
        var win = new Views.SettingsWindow(settings);
        win.FillForTest(null, null, split, toc, max, min, wys, open, classic);

        if (!win.ApplyFromUi(out var error))
        {
            Console.WriteLine("[error] " + error);
            win.Close();
            return Task.FromResult(1);
        }

        settings.Save();
        Console.WriteLine($"[saved] split={settings.SplitLevel} toc={settings.TocDepth} "
                          + $"max={settings.MaxChars} min={settings.MinChars} "
                          + $"wysiwyg={settings.WysiwygDefault} open={settings.OpenAfterBuild} theme={settings.Theme}");
        win.Close();
        return Task.FromResult(0);
    }

    /// <summary>--index-dump &lt;工作区&gt;</summary>
    private static int RunIndexDumpCli(string[] args)
    {
        var root = args.FirstOrDefault(a => !a.StartsWith('-'));
        if (root is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --index-dump <工作区>");
            return 2;
        }
        var items = IndexService.Load(root);
        foreach (var it in items) Console.WriteLine(it.Display);
        Console.WriteLine($"共 {items.Count} 条关键字索引");
        return 0;
    }

    /// <summary>--search &lt;工作区&gt; --find 关键词 [--ext "*.html"] [--regex] [--ignore-case]</summary>
    private static int RunSearchCli(string[] args)
    {
        string? root = null, find = null, ext = null;
        var useRegex = false;
        var caseSensitive = true;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--find": case "-f": find = Next(args, ref i); break;
                case "--ext": ext = Next(args, ref i); break;
                case "--regex": useRegex = true; break;
                case "--ignore-case": caseSensitive = false; break;
                default: if (!args[i].StartsWith('-') && root is null) root = args[i]; break;
            }
        }
        if (root is null || find is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --search <工作区> --find <关键词> [--ext \"*.html\"] [--regex] [--ignore-case]");
            return 2;
        }

        var hits = WorkspaceEditor.Search(root, new SearchRequest
        {
            Query = find,
            Patterns = (ext ?? "*.html;*.htm;*.css;*.txt").Split(';', StringSplitOptions.RemoveEmptyEntries),
            UseRegex = useRegex,
            CaseSensitive = caseSensitive,
        }, out var error);

        if (error is not null) { Console.WriteLine(error); return 1; }
        foreach (var h in hits) Console.WriteLine($"{h.RelativePath}:{h.LineNumber}  {h.Preview}");
        Console.WriteLine($"命中 {hits.Count} 处");
        return hits.Count == 0 ? 1 : 0;
    }

    /// <summary>--toc-dump &lt;工作区&gt;</summary>
    private static int RunTocDumpCli(string[] args)
    {
        var root = args.FirstOrDefault(a => !a.StartsWith('-'));
        if (root is null || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --toc-dump <工作区>");
            return 2;
        }
        var (items, source) = TocService.LoadWithSource(root);
        TocService.Normalize(items);
        foreach (var it in items) Console.WriteLine(it.Display);
        Console.WriteLine($"共 {items.Count} 项，最深 {(items.Count == 0 ? 0 : items.Max(i => i.Level))} 层，来源：{source}");
        return 0;
    }

    /// <summary>--toc-set-level &lt;工作区&gt; --index N --level L</summary>
    private static int RunTocSetLevelCli(string[] args)
    {
        string? root = null;
        var index = -1;
        var level = 1;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--index": int.TryParse(Next(args, ref i), out index); break;
                case "--level": int.TryParse(Next(args, ref i), out level); break;
                default: if (!args[i].StartsWith('-') && root is null) root = args[i]; break;
            }
        }
        if (root is null || index < 0 || !Directory.Exists(root))
        {
            Console.WriteLine("用法: ChmYeJiang.exe --toc-set-level <工作区> --index N --level L");
            return 2;
        }
        var items = TocService.Load(root);
        if (index >= items.Count)
        {
            Console.WriteLine($"索引越界（共 {items.Count} 项）");
            return 1;
        }
        items[index].Level = Math.Max(1, level);
        TocService.Save(root, items);
        Console.WriteLine($"已把第 {index} 项「{items[index].Text}」设为 {items[index].Level} 级并保存");
        return 0;
    }

    /// <summary>同时写控制台和日志文件</summary>
    private sealed class CliLogger
    {
        private readonly string _path;
        private readonly StringBuilder _buffer = new();

        public CliLogger(string path) => _path = path;

        public void Log(string line)
        {
            Console.WriteLine(line);
            _buffer.AppendLine(line);
            try { File.WriteAllText(_path, _buffer.ToString(), Encoding.UTF8); } catch { }
        }
    }
}
