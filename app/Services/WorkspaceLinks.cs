using System.IO;
using System.Text.RegularExpressions;

namespace ChmYeJiang.Services;

public sealed record DeadLink(string Source, string Reference, string Reason)
{
    public override string ToString() => $"{Source}  →  {Reference}    ({Reason})";
}

/// <summary>工作区链接：死链检查与文件重命名后的引用重写。</summary>
public static class WorkspaceLinks
{
    private static readonly Regex RefRegex = new(
        @"(?<attr>href|src)\s*=\s*(?<q>[""'])(?<url>.*?)\k<q>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CssUrlRegex = new(
        @"url\(\s*(?<q>[""']?)(?<url>[^"")]+)\k<q>\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>目录文件 .hhc 里的 &lt;param name="Local" value="页面.html"&gt;</summary>
    private static readonly Regex HhcLocalRegex = new(
        @"<param[^>]*name\s*=\s*[""']Local[""'][^>]*value\s*=\s*[""'](?<url>[^""']*)[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex IdRegex = new(
        @"\b(?:id|name)\s*=\s*(?<q>[""'])(?<id>[^""']+)\k<q>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IEnumerable<string> Files(string root)
    {
        foreach (var pattern in new[] { "*.html", "*.htm", "*.css", "*.hhc" })
            foreach (var f in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (rel.StartsWith("#") || rel.StartsWith("$")) continue;
                // 只跳过工程产物；book.hhc 是目录文件，里面也有页面引用，必须处理
                if (rel.Equals("book.hhp", StringComparison.OrdinalIgnoreCase)
                    || rel.Equals("book.chm", StringComparison.OrdinalIgnoreCase)) continue;
                yield return f;
            }
    }

    private static bool IsExternal(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        var u = url.TrimStart();
        return u.StartsWith("#") || u.StartsWith("//")
               || u.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
               || u.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
               || u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
               || u.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
               || u.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
               || u.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
    }

    private static void SplitUrl(string url, out string path, out string suffix)
    {
        var cut = url.Length;
        var q = url.IndexOf('?');
        var h = url.IndexOf('#');
        if (q >= 0) cut = Math.Min(cut, q);
        if (h >= 0) cut = Math.Min(cut, h);
        path = url[..cut];
        suffix = url[cut..];
    }

    private static string Resolve(string root, string sourceFile, string path)
    {
        var p = path.Replace('/', Path.DirectorySeparatorChar);
        var full = p.StartsWith(Path.DirectorySeparatorChar)
            ? Path.Combine(root, p.TrimStart(Path.DirectorySeparatorChar))
            : Path.Combine(Path.GetDirectoryName(sourceFile)!, p);
        try { return Path.GetFullPath(full); }
        catch { return full; }
    }

    private static string RelFrom(string sourceFile, string targetAbs)
    {
        var dir = Path.GetDirectoryName(sourceFile)!;
        return Path.GetRelativePath(dir, targetAbs).Replace('\\', '/');
    }

    private static string? AnchorOf(string suffix)
    {
        var i = suffix.IndexOf('#');
        return i >= 0 ? suffix[(i + 1)..] : null;
    }

    // ---------------------------------------------------------------- 死链检查
    public static List<DeadLink> Check(string root, bool checkAnchors = true)
    {
        var issues = new List<DeadLink>();
        var idCache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var textCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        HashSet<string> AnchorsOf(string file)
        {
            if (idCache.TryGetValue(file, out var set)) return set;
            if (!textCache.TryGetValue(file, out var text))
            {
                try { text = TextFile.Read(file).Text; } catch { text = ""; }
                textCache[file] = text;
            }
            set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in IdRegex.Matches(text)) set.Add(m.Groups["id"].Value);
            idCache[file] = set;
            return set;
        }

        foreach (var file in Files(root))
        {
            string text;
            try { text = TextFile.Read(file).Text; }
            catch { continue; }
            textCache[file] = text;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');

            foreach (var url in ExtractUrls(text, rel.EndsWith(".hhc", StringComparison.OrdinalIgnoreCase)))
            {
                if (IsExternal(url)) continue;
                SplitUrl(url, out var path, out var suffix);
                if (path.Length == 0)
                {
                    // 纯锚点：指向自己
                    var anchor = AnchorOf(suffix);
                    if (checkAnchors && anchor is not null && !AnchorsOf(file).Contains(anchor))
                        issues.Add(new DeadLink(rel, url, "本页内锚点不存在"));
                    continue;
                }

                var target = Resolve(root, file, path);
                if (!File.Exists(target))
                {
                    issues.Add(new DeadLink(rel, url, "目标文件不存在"));
                    continue;
                }
                if (checkAnchors && suffix.Length > 0)
                {
                    var anchor = AnchorOf(suffix);
                    if (!string.IsNullOrEmpty(anchor) && !AnchorsOf(target).Contains(anchor))
                        issues.Add(new DeadLink(rel, url, "目标锚点不存在"));
                }
            }
        }
        issues.Sort((a, b) => string.CompareOrdinal(a.Source, b.Source));
        return issues;
    }

    private static IEnumerable<string> ExtractUrls(string text, bool isHhc)
    {
        foreach (Match m in RefRegex.Matches(text))
            yield return m.Groups["url"].Value.Trim();
        foreach (Match m in CssUrlRegex.Matches(text))
            yield return m.Groups["url"].Value.Trim();
        if (isHhc)
            foreach (Match m in HhcLocalRegex.Matches(text))
                yield return m.Groups["url"].Value.Trim();
    }

    // ---------------------------------------------------------------- 重命名 + 引用重写
    public static (int files, int refs, string? error) Rename(string root, string oldRel, string newRel)
    {
        var oldAbs = Path.GetFullPath(Path.Combine(root, oldRel.Replace('/', Path.DirectorySeparatorChar)));
        var newAbs = Path.GetFullPath(Path.Combine(root, newRel.Replace('/', Path.DirectorySeparatorChar)));

        if (!File.Exists(oldAbs)) return (0, 0, "原文件不存在：" + oldRel);
        if (File.Exists(newAbs) && !string.Equals(oldAbs, newAbs, StringComparison.OrdinalIgnoreCase))
            return (0, 0, "目标已存在：" + newRel);
        try { Directory.CreateDirectory(Path.GetDirectoryName(newAbs)!); }
        catch (Exception ex) { return (0, 0, "无法创建目录：" + ex.Message); }

        var touched = 0;
        var changed = 0;

        foreach (var file in Files(root))
        {
            TextFile.Loaded loaded;
            try { loaded = TextFile.Read(file); } catch { continue; }

            var hits = 0;
            string Rewrite(Match m, string urlGroup)
            {
                var raw = m.Groups[urlGroup].Value;
                var url = raw.Trim();
                if (IsExternal(url)) return m.Value;
                SplitUrl(url, out var path, out var suffix);
                if (path.Length == 0) return m.Value;

                var target = Resolve(root, file, path);
                if (!string.Equals(target, oldAbs, StringComparison.OrdinalIgnoreCase)) return m.Value;

                hits++;
                var replacement = RelFrom(file, newAbs) + suffix;
                if (string.Equals(raw, replacement, StringComparison.Ordinal)) return m.Value;
                return m.Value.Replace(raw, replacement);
            }

            var text = RefRegex.Replace(loaded.Text, m => Rewrite(m, "url"));
            text = CssUrlRegex.Replace(text, m => Rewrite(m, "url"));
            if (file.EndsWith(".hhc", StringComparison.OrdinalIgnoreCase))
                text = HhcLocalRegex.Replace(text, m => Rewrite(m, "url"));

            if (hits > 0)
            {
                try
                {
                    TextFile.Write(file, text, loaded.Kind);
                    touched++;
                    changed += hits;
                }
                catch { }
            }
        }

        try
        {
            File.Move(oldAbs, newAbs, overwrite: false);
        }
        catch (Exception ex)
        {
            return (touched, changed, "重命名失败：" + ex.Message);
        }
        return (touched, changed, null);
    }
}
