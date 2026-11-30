using System.Diagnostics;
using System.IO;
using System.Text;

namespace ChmYeJiang.Services;

public sealed class BuildOptions
{
    public required string DocxPath { get; init; }
    public required string OutputDir { get; init; }
    public string? Title { get; init; }
    public int SplitLevel { get; init; } = 8;
    public int TocDepth { get; init; } = 8;
    public bool KeepWordSpacing { get; init; } = true;
    /// <summary>页面用 GBK 输出（CHM 老阅读器/手机兼容）；false 用 UTF-8。</summary>
    public bool GbkPages { get; init; } = true;
    public int MaxChars { get; init; } = 1100;
    public int MinChars { get; init; } = 400;
    public string? PythonPath { get; init; }
}

public sealed class BuildResult
{
    public bool Success { get; init; }
    public string? ChmPath { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>调用随包的 Python 脚本完成 docx→HTML→CHM，并调用 chmcmd 编译。</summary>
public static class BuildService
{
    private static string ToolDir => Path.Combine(AppContext.BaseDirectory, "tools");

    /// <summary>是否在 .hhp 里启用全文检索（实验：中文需要打过补丁的 chmcmd）</summary>
    public static bool FtsEnabled { get; set; }

    private static string? _cachedPython;

    public static IEnumerable<string> PythonCandidates(string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred)) yield return preferred;
        yield return Path.Combine(AppContext.BaseDirectory, "python", "python.exe");

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string p;
            try { p = Path.Combine(dir.Trim(), "python.exe"); }
            catch { continue; }
            yield return p;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "Programs", "Python", "Python313", "python.exe");
        yield return Path.Combine(local, "Programs", "Python", "Python312", "python.exe");
        yield return Path.Combine(local, "Programs", "Python", "Python311", "python.exe");
        yield return @"C:\Python313\python.exe";
        yield return @"C:\Python312\python.exe";

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".dsh", "dsh-runtimes", "dsh-primary-runtime",
            "dependencies", "python", "python.exe");
    }

    /// <summary>找出第一个「能 import docx 和 lxml」的 Python。</summary>
    public static async Task<string?> FindPythonAsync(string? preferred, Action<string>? log,
        CancellationToken ct = default)
    {
        if (_cachedPython is not null && File.Exists(_cachedPython)) return _cachedPython;

        foreach (var p in PythonCandidates(preferred).Distinct())
        {
            if (!File.Exists(p)) continue;
            var (code, _) = await RunCaptureAsync(p,
                new[] { "-c", "import docx,lxml" }, AppContext.BaseDirectory, ct);
            if (code == 0)
            {
                _cachedPython = p;
                log?.Invoke($"Python: {p}");
                return p;
            }
            log?.Invoke($"跳过 {p}（缺少 python-docx / lxml）");
        }
        return null;
    }

    public static string? ResolvePython(string? preferred)
    {
        if (_cachedPython is not null && File.Exists(_cachedPython)) return _cachedPython;
        if (!string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred)) return preferred;
        return PythonCandidates(null).FirstOrDefault(p => File.Exists(p));
    }

    private static string? _envMessage;

    public static string? ChmCmdPath
    {
        get
        {
            var p = Path.Combine(ToolDir, "chmcmd.exe");
            return File.Exists(p) ? p : null;
        }
    }

    public static async Task<(bool ok, string message)> CheckEnvironmentAsync(string? pythonPath,
        Action<string> log, CancellationToken ct = default)
    {
        var python = await FindPythonAsync(pythonPath, log, ct);
        if (python is null)
            return (false, "找不到可用的 Python。需要 Python 3.8+ 并装有 python-docx、lxml；\n"
                           + "可以放一份便携版到应用目录的 python\\ 下，或在设置里指定路径。");

        var (code, output) = await RunCaptureAsync(python,
            new[] { "-c", "import sys,docx,lxml;print(sys.version.split()[0])" },
            AppContext.BaseDirectory, ct);
        if (code != 0)
            return (false, "Python 缺少依赖：需要 python-docx 与 lxml。\n" + LastLines(output, 6));
        log($"依赖检查通过（Python {output.Trim()}）");

        if (ChmCmdPath is null)
            return (false, "找不到 tools\\chmcmd.exe（CHM 编译器）。");
        log($"编译器: {ChmCmdPath}");
        return (true, "环境就绪");
    }

    public static async Task<BuildResult> BuildAsync(BuildOptions opt, Action<string> log,
        CancellationToken ct = default)
    {
        var python = await FindPythonAsync(opt.PythonPath, null, ct);
        if (python is null) return new BuildResult { Message = "找不到可用的 Python（需要 python-docx 与 lxml）" };
        var chmcmd = ChmCmdPath;
        if (chmcmd is null) return new BuildResult { Message = "找不到 chmcmd.exe" };

        var docx2html = Path.Combine(ToolDir, "docx2html.py");
        var makeHhp = Path.Combine(ToolDir, "make_hhp.py");
        if (!File.Exists(docx2html) || !File.Exists(makeHhp))
            return new BuildResult { Message = "缺少转换脚本（tools\\*.py）" };

        var outDir = opt.OutputDir;
        Directory.CreateDirectory(outDir);

        log($"① 解析 Word：{Path.GetFileName(opt.DocxPath)}");
        var args1 = new List<string>
        {
            docx2html, opt.DocxPath, "-o", outDir,
            "--split-level", opt.SplitLevel.ToString(),
            "--toc-depth", opt.TocDepth.ToString(),
            "--max-chars", opt.MaxChars.ToString(),
            "--min-chars", opt.MinChars.ToString()
        };
          log("docx2html 参数: " + string.Join(" ", args1.Skip(2)));
          if (!opt.KeepWordSpacing) args1.Add("--web-spacing");
          if (!opt.GbkPages) args1.Add("--utf8-pages");
        if (!string.IsNullOrWhiteSpace(opt.Title)) { args1.Add("--title"); args1.Add(opt.Title!); }

        try { System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "build-args.txt"), string.Join(" ", args1)); } catch { }
        var code = await RunAsync(python, args1, AppContext.BaseDirectory, log, ct);
        if (code != 0) return new BuildResult { Message = "Word 解析失败（详见日志）" };

        log("② 生成 .hhp/.hhc 并编译 CHM");
        var args2 = new List<string> { makeHhp, outDir, "--compile", "--chmcmd", chmcmd, "--toc-depth", opt.TocDepth.ToString() };
        if (FtsEnabled) args2.Add("--fts");
        if (!string.IsNullOrWhiteSpace(opt.Title)) { args2.Add("--title"); args2.Add(opt.Title!); }

        code = await RunAsync(python, args2, AppContext.BaseDirectory, log, ct);
        if (code != 0) return new BuildResult { Message = "CHM 编译失败（详见日志）" };

        var chm = Path.Combine(outDir, "book.chm");
        if (!File.Exists(chm)) return new BuildResult { Message = "编译完成但没有产出 book.chm" };

        var kb = new FileInfo(chm).Length / 1024.0;
        log($"完成：{chm}（{kb:F0} KB）");
        return new BuildResult { Success = true, ChmPath = chm, Message = $"生成 {kb:F0} KB" };
    }

    /// <summary>把现成 CHM 解包成工作区。返回是否成功与提示。</summary>
    public static async Task<(bool ok, string message)> ImportChmAsync(string chmPath, string workspace,
        Action<string> log, CancellationToken ct = default)
    {
        var python = await FindPythonAsync(null, null, ct);
        if (python is null) return (false, "找不到可用的 Python");
        var script = Path.Combine(ToolDir, "chm_import.py");
        if (!File.Exists(script)) return (false, "缺少 tools\\chm_import.py");

        Directory.CreateDirectory(workspace);
        var code = await RunAsync(python, new[] { script, chmPath, "-o", workspace, "--force" }, AppContext.BaseDirectory, log, ct);
        if (code != 0) return (false, "导入失败（详见日志）");
        var meta = Path.Combine(workspace, "import.json");
        if (!File.Exists(meta)) return (false, "导入完成但缺少 import.json");
        return (true, "工作区：" + workspace);
    }

    /// <summary>把工作区重新打包成 CHM。</summary>
    public static async Task<BuildResult> RepackAsync(string workspace, Action<string> log,
        CancellationToken ct = default)
    {
        var python = await FindPythonAsync(null, null, ct);
        if (python is null) return new BuildResult { Message = "找不到可用的 Python" };
        var chmcmd = ChmCmdPath;
        if (chmcmd is null) return new BuildResult { Message = "找不到 chmcmd.exe" };
        var script = Path.Combine(ToolDir, "make_hhp.py");
        if (!File.Exists(script)) return new BuildResult { Message = "缺少 tools\\make_hhp.py" };

        var repackArgs = new List<string> { script, workspace, "--compile", "--chmcmd", chmcmd, "--toc-depth", "8" };
        if (FtsEnabled) repackArgs.Add("--fts");
        var code = await RunAsync(python, repackArgs.ToArray(),
            AppContext.BaseDirectory, log, ct);
        if (code != 0) return new BuildResult { Message = "打包失败（详见日志）" };

        var chm = Path.Combine(workspace, "book.chm");
        if (!File.Exists(chm)) return new BuildResult { Message = "打包完成但没有产出 book.chm" };
        var kb = new FileInfo(chm).Length / 1024.0;
        log($"完成：{chm}（{kb:F0} KB）");
        return new BuildResult { Success = true, ChmPath = chm, Message = $"生成 {kb:F0} KB" };
    }

    public sealed record VerifyResult(bool Ok, int Expected, int InChm, int Matched,
        List<string> Missing, List<string> Mismatch, int TocEntries, int IndexEntries, long ChmBytes);

    /// <summary>构建后校验：解包 CHM 与工作区逐文件比对（存在性 + SHA-256）。</summary>
    public static async Task<VerifyResult?> VerifyAsync(string workspace, string chmPath,
        Action<string> log, CancellationToken ct = default)
    {
        try
        {
            var python = await FindPythonAsync(null, null, ct);
            if (python is null) { log("找不到可用的 Python，跳过校验"); return null; }

            var script = Path.Combine(ToolDir, "verify_chm.py");
            if (!File.Exists(script)) { log("缺少 tools\\verify_chm.py，跳过校验"); return null; }

            var reportPath = Path.Combine(workspace, "build-report.json");
            if (File.Exists(reportPath)) File.Delete(reportPath);

            await RunAsync(python, new[] { script, workspace, chmPath, "-o", reportPath },
                AppContext.BaseDirectory, _ => { }, ct);

            if (!File.Exists(reportPath)) { log("校验没有产出报告"); return null; }

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(reportPath));
            var root = doc.RootElement;

            static List<string> StrList(System.Text.Json.JsonElement e)
                => e.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? e.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToList()
                    : new List<string>();

            return new VerifyResult(
                root.GetProperty("ok").GetBoolean(),
                root.GetProperty("expected").GetInt32(),
                root.GetProperty("in_chm").GetInt32(),
                root.GetProperty("matched").GetInt32(),
                StrList(root.GetProperty("missing")),
                StrList(root.GetProperty("mismatch")),
                root.GetProperty("toc_entries").GetInt32(),
                root.GetProperty("index_entries").GetInt32(),
                root.GetProperty("chm_bytes").GetInt64());
        }
        catch (Exception ex)
        {
            log("校验异常：" + ex.Message);
            return null;
        }
    }

    /// <summary>把工作区导出成 PDF：先拼打印用 HTML，再用 Edge 无头模式打印。</summary>
    public static async Task<BuildResult> ExportPdfAsync(string workspace, string outPdf,
        Action<string> log, CancellationToken ct = default, string? edgePath = null)
    {
        var python = await FindPythonAsync(null, null, ct);
        if (python is null) return new BuildResult { Message = "找不到可用的 Python" };

        var script = Path.Combine(ToolDir, "make_print_html.py");
        if (!File.Exists(script)) return new BuildResult { Message = "缺少 tools\\make_print_html.py" };

        log("① 生成打印用 HTML");
        var code = await RunAsync(python, new[] { script, workspace }, AppContext.BaseDirectory, log, ct);
        if (code != 0) return new BuildResult { Message = "生成打印页面失败" };

        var printHtml = Path.Combine(workspace, "_print.html");
        if (!File.Exists(printHtml)) return new BuildResult { Message = "没有生成 _print.html" };

        var edge = FindEdge(edgePath);
        if (edge is null) return new BuildResult { Message = "找不到 Microsoft Edge（导出 PDF 需要它）" };
        log($"② Edge 无头打印：{edge}");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPdf))!);
        if (File.Exists(outPdf)) File.Delete(outPdf);

        var url = new Uri(printHtml).AbsoluteUri;
        var args = new[]
        {
            "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
            "--virtual-time-budget=15000",
            $"--print-to-pdf={Path.GetFullPath(outPdf)}", url
        };
        var code2 = await RunAsync(edge, args, workspace, line =>
        {
            if (!string.IsNullOrWhiteSpace(line) && !line.Contains("DevTools"))
                log("  " + line);
        }, ct);
        if (code2 != 0 && !File.Exists(outPdf))
            return new BuildResult { Message = $"Edge 打印失败（退出码 {code2}）" };
        if (!File.Exists(outPdf)) return new BuildResult { Message = "Edge 没有产出 PDF" };

        try { File.Delete(printHtml); } catch { }   // 临时页不能留在工作区里被打进 CHM

        var kb = new FileInfo(outPdf).Length / 1024.0;
        log($"完成：{outPdf}（{kb:F0} KB）");
        return new BuildResult { Success = true, ChmPath = outPdf, Message = $"生成 PDF {kb:F0} KB" };
    }

    public static string? FindEdge(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        var cands = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Edge", "Application", "msedge.exe"),
        };
        return cands.FirstOrDefault(File.Exists);
    }

    public static Task<int> RunAsync(string exe, IEnumerable<string> args, string workDir,
        Action<string> log, CancellationToken ct = default)
        => RunCoreAsync(exe, args, workDir, log, ct);

    private static async Task<(int code, string output)> RunCaptureAsync(string exe,
        IEnumerable<string> args, string workDir, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var code = await RunCoreAsync(exe, args, workDir, line => sb.AppendLine(line), ct);
        return (code, sb.ToString());
    }

    private static async Task<int> RunCoreAsync(string exe, IEnumerable<string> args, string workDir,
        Action<string> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        if (!p.Start()) throw new InvalidOperationException($"无法启动 {exe}");
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }

    private static string LastLines(string s, int n)
    {
        var lines = s.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join("\n", lines.TakeLast(n));
    }
}
