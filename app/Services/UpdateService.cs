using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace ChmYeJiang.Services;

public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\ChmYeJiang</summary>
    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChmYeJiang");
}

public sealed record UpdateInfo(string Version, string Tag, string NotesUrl, string AssetName, string AssetUrl, long AssetSize);

/// <summary>基于 GitHub Releases 的自动更新。</summary>
public static class UpdateService
{
    // 只查公开仓库的 latest release，不需要令牌（受匿名速率限制）
    private const string LatestApi = "https://api.github.com/repos/FunnyGold/chm-yejian/releases/latest";
    private const string ReleasePage = "https://github.com/FunnyGold/chm-yejian/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ChmYeJiang-Updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);

    public static string CurrentVersionText
    {
        get
        {
            var v = CurrentVersion;
            return v.Build >= 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }
    }

    /// <summary>查询最新版本；没有新版本或查询失败时返回 null（失败原因放到 error）。</summary>
    public static async Task<(UpdateInfo? info, string? error)> CheckAsync(Version? baseline = null, CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(LatestApi, ct);
            if (!resp.IsSuccessStatusCode)
                return (null, $"GitHub 返回 {(int)resp.StatusCode}");

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasePage : ReleasePage;
            var latest = ParseVersion(tag);
            if (latest is null) return (null, "Release tag 解析失败：" + tag);
            if (latest <= (baseline ?? CurrentVersion)) return (null, null);

            string assetName = "", assetUrl = "";
            long size = 0;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("installer", StringComparison.OrdinalIgnoreCase)) continue;
                    assetName = name;
                    assetUrl = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                    size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
                    break;
                }
            }
            if (assetUrl.Length == 0) return (null, "Release 里没有 win-x64 的 zip 包");

            return (new UpdateInfo(latest.ToString(3), tag, htmlUrl, assetName, assetUrl, size), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public static Version? ParseVersion(string tag)
    {
        var s = (tag ?? "").Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) s = s[..cut];
        var parts = s.Split('.');
        if (parts.Length < 2) return null;
        if (!int.TryParse(parts[0], out var major)) return null;
        if (!int.TryParse(parts[1], out var minor)) return null;
        var build = 0;
        if (parts.Length > 2 && !int.TryParse(parts[2], out build)) build = 0;
        return new Version(major, minor, build);
    }

    /// <summary>下载更新包到本地，回调进度（0–1）。返回 zip 路径。</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, Action<double, long, long>? progress,
        CancellationToken ct = default)
    {
        var dir = Path.Combine(AppPaths.DataDir, "update");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, info.AssetName);

        using var resp = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? info.AssetSize;

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(target);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (total > 0) progress?.Invoke((double)done / total, done, total);
        }
        return target;
    }

    /// <summary>
    /// 解包到暂存目录，写一个等待本进程退出的替换脚本并启动它。
    /// 返回 updater 脚本路径；调用方随后应立即退出程序。
    /// </summary>
    public static (string script, string staging) PrepareApply(string zipPath)
    {
        var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var staging = Path.Combine(AppPaths.DataDir, "update", "stage-" + Guid.NewGuid().ToString("N")[..8]);
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        ZipFile.ExtractToDirectory(zipPath, staging, true);

        // 更新包是一个目录：ChmYeJiang/…，找到含 exe 的那层
        var exeDir = staging;
        if (!File.Exists(Path.Combine(exeDir, "ChmYeJiang.exe")))
        {
            var found = Directory.EnumerateFiles(staging, "ChmYeJiang.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (found is not null) exeDir = Path.GetDirectoryName(found)!;
        }

        var pid = Environment.ProcessId;
        var script = Path.Combine(Path.GetTempPath(), $"chmyejiang-update-{pid}.cmd");
        var lines = new[]
        {
            "@echo off",
            "setlocal",
            $"set PID={pid}",
            $"set SRC={exeDir}",
            $"set DST={appDir}",
            ":wait",
            "tasklist /FI \"PID eq %PID%\" 2>nul | find \"%PID%\" >nul",
            "if not errorlevel 1 (",
            "  ping -n 2 127.0.0.1 >nul",
            "  goto wait",
            ")",
            "robocopy \"%SRC%\" \"%DST%\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS >nul",
            "start \"\" \"%DST%\\ChmYeJiang.exe\"",
            "rmdir /S /Q \"" + staging + "\" 2>nul",
            "del \"%~f0\"",
        };
        File.WriteAllText(script, string.Join("\r\n", lines) + "\r\n", new System.Text.UTF8Encoding(false));
        return (script, staging);
    }

    /// <summary>启动替换脚本（独立窗口，不受本进程退出影响）。</summary>
    public static void RunUpdater(string script)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{script}\"",
            UseShellExecute = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(script)!,
        };
        Process.Start(psi);
    }
}
