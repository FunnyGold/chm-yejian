using System.IO;
using System.Text.RegularExpressions;

namespace ChmYeJiang.Services;

public sealed class ReplaceRequest
{
    public required string Find { get; init; }
    public string Replace { get; init; } = "";
    public string[] Patterns { get; init; } = { "*.html", "*.htm", "*.css", "*.txt" };
    public bool UseRegex { get; init; }
    public bool CaseSensitive { get; init; }
}

public sealed record ReplaceHit(string RelativePath, int Count);

public sealed record SearchHit(string RelativePath, int LineNumber, string Preview);

public sealed class SearchRequest
{
    public required string Query { get; init; }
    public string[] Patterns { get; init; } = { "*.html", "*.htm", "*.css", "*.txt" };
    public bool UseRegex { get; init; }
    public bool CaseSensitive { get; init; }
    public int MaxHits { get; init; } = 2000;
}

/// <summary>工作区批量文本替换：预览与执行走同一套匹配逻辑。</summary>
public static class WorkspaceEditor
{
    public static Regex? BuildRegex(ReplaceRequest req, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(req.Find))
        {
            error = "查找内容为空";
            return null;
        }
        var opts = req.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        var source = req.UseRegex ? req.Find : Regex.Escape(req.Find);
        try
        {
            return new Regex(source, opts);
        }
        catch (ArgumentException ex)
        {
            error = "正则有误：" + ex.Message;
            return null;
        }
    }

    public static IEnumerable<string> Files(string root, IEnumerable<string> patterns)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pattern in patterns.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            foreach (var f in Directory.EnumerateFiles(root, pattern.Trim(), SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (rel.StartsWith("#") || rel.StartsWith("$")) continue;
                if (rel.StartsWith("book.", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(f)) yield return f;
            }
        }
    }

    public static List<ReplaceHit> Preview(string root, ReplaceRequest req, out string? error)
    {
        var hits = new List<ReplaceHit>();
        var re = BuildRegex(req, out error);
        if (re is null) return hits;

        foreach (var path in Files(root, req.Patterns))
        {
            string text;
            try { text = TextFile.Read(path).Text; }
            catch { continue; }
            var count = re.Matches(text).Count;
            if (count > 0)
                hits.Add(new ReplaceHit(Path.GetRelativePath(root, path).Replace('\\', '/'), count));
        }
        hits.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        return hits;
    }

    /// <summary>在工作区里搜内容，返回「文件:行号 + 该行片段」，供编辑器跳转。</summary>
    public static List<SearchHit> Search(string root, SearchRequest req, out string? error)
    {
        error = null;
        var hits = new List<SearchHit>();
        if (string.IsNullOrEmpty(req.Query))
        {
            error = "搜索内容为空";
            return hits;
        }

        var opts = req.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        var source = req.UseRegex ? req.Query : Regex.Escape(req.Query);
        Regex re;
        try { re = new Regex(source, opts); }
        catch (ArgumentException ex)
        {
            error = "正则有误：" + ex.Message;
            return hits;
        }

        foreach (var path in Files(root, req.Patterns))
        {
            string text;
            try { text = TextFile.Read(path).Text; }
            catch { continue; }

            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!re.IsMatch(lines[i])) continue;
                var preview = lines[i].Trim();
                if (preview.Length > 160) preview = preview[..160] + "…";
                hits.Add(new SearchHit(Path.GetRelativePath(root, path).Replace('\\', '/'),
                    i + 1, preview));
                if (hits.Count >= req.MaxHits) goto done;
            }
        }
        done:
        return hits;
    }

    public static (int files, int total, List<string> errors) Apply(string root, ReplaceRequest req,
        out string? error)
    {
        error = null;
        var errors = new List<string>();
        var re = BuildRegex(req, out error);
        if (re is null) return (0, 0, errors);

        var files = 0;
        var total = 0;
        foreach (var path in Files(root, req.Patterns))
        {
            TextFile.Loaded loaded;
            try { loaded = TextFile.Read(path); }
            catch (Exception ex) { errors.Add(Path.GetFileName(path) + ": " + ex.Message); continue; }

            var count = re.Matches(loaded.Text).Count;
            if (count == 0) continue;

            string replaced;
            try
            {
                replaced = req.UseRegex
                    ? re.Replace(loaded.Text, req.Replace)
                    : re.Replace(loaded.Text, _ => req.Replace);
            }
            catch (Exception ex)
            {
                errors.Add(Path.GetFileName(path) + ": " + ex.Message);
                continue;
            }

            try
            {
                TextFile.Write(path, replaced, loaded.Kind);
                files++;
                total += count;
            }
            catch (Exception ex)
            {
                errors.Add(Path.GetFileName(path) + ": " + ex.Message);
            }
        }
        return (files, total, errors);
    }
}
