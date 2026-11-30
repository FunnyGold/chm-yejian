using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ChmYeJiang.Services;

public sealed class TocItem
{
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = "";

    public string Display => new string(' ', (Math.Max(1, Level) - 1) * 4) + Text
                             + (string.IsNullOrEmpty(File) ? "" : $"   →  {File}");
}

/// <summary>目录（toc.json / book.hhc）的读取、规范化与保存。</summary>
public static class TocService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly Regex ParamRegex = new(
        @"<param\s+name\s*=\s*[""'](?<name>Name|Local)[""']\s*value\s*=\s*[""'](?<value>[^""']*)[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UlRegex = new(@"</?UL>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TitleRegex = new(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static List<TocItem> Load(string workspace) => LoadWithSource(workspace).items;

    /// <summary>读取目录并说明来源：优先用户编辑过的 toc.json，其次 CHM 自带的目录文件，最后才是页面标题。</summary>
    public static (List<TocItem> items, string source) LoadWithSource(string workspace)
    {
        var json = Path.Combine(workspace, "toc.json");
        if (File.Exists(json))
        {
            try
            {
                var items = JsonSerializer.Deserialize<List<TocItem>>(File.ReadAllText(json));
                if (items is { Count: > 0 })
                    return (items, DescribeJsonSource(workspace));
            }
            catch { }
        }

        // 导入时记录的目录文件，名字可能是任意的（mmc_blue.hhc / toc.hhc / ...）
        var importedToc = ImportedTocFile(workspace);
        if (importedToc is not null)
        {
            var items = LoadFromHhc(importedToc);
            if (items.Count > 0)
                return (items, "CHM 目录（" + Path.GetFileName(importedToc) + "）");
        }

        var book = Path.Combine(workspace, "book.hhc");
        if (File.Exists(book))
        {
            var items = LoadFromHhc(book);
            if (items.Count > 0) return (items, "book.hhc");
        }

        return (LoadFromPages(workspace), "页面标题（这个工作区没有 CHM 目录）");
    }

    private static string DescribeJsonSource(string workspace)
    {
        try
        {
            var p = Path.Combine(workspace, "import.json");
            if (!File.Exists(p)) return "toc.json";
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(p))
                       as System.Text.Json.Nodes.JsonObject;
            var src = node?["toc_source"]?.GetValue<string>();
            return src switch
            {
                "tocidx" => "CHM 二进制目录（#TOCIDX）",
                "hhc" => "CHM 目录（已编辑）",
                "edited" => "toc.json（已编辑）",
                _ => "toc.json",
            };
        }
        catch
        {
            return "toc.json";
        }
    }

    /// <summary>import.json 里记录的原始 .hhc 路径；不存在则返回 null。</summary>
    private static string? ImportedTocFile(string workspace)
    {
        try
        {
            var p = Path.Combine(workspace, "import.json");
            if (!File.Exists(p)) return null;
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(p))
                       as System.Text.Json.Nodes.JsonObject;
            var name = node?["toc_file"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) return null;

            var full = Path.Combine(workspace,
                name.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>从 .hhc 还原层级：<UL> 的嵌套深度就是层级</summary>
    private static List<TocItem> LoadFromHhc(string path)
    {
        string text;
        try { text = TextFile.Read(path).Text; }
        catch { return new List<TocItem>(); }

        var items = new List<TocItem>();
        var depth = 0;
        TocItem? pending = null;

        // 按出现顺序同时扫描 <UL> 与 <param>
        foreach (Match m in Regex.Matches(text, @"</?UL>|<param[^>]*>", RegexOptions.IgnoreCase))
        {
            if (m.Value.StartsWith("<UL", StringComparison.OrdinalIgnoreCase))
            {
                depth++;
                continue;
            }
            if (m.Value.StartsWith("</UL", StringComparison.OrdinalIgnoreCase))
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            var pm = ParamRegex.Match(m.Value);
            if (!pm.Success) continue;
            var name = pm.Groups["name"].Value;
            var value = pm.Groups["value"].Value;

            if (name.Equals("Name", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    pending = null;   // 空标题不是真实节点，跳过（项数才可复现）
                    continue;
                }
                pending = new TocItem { Level = Math.Max(1, depth), Text = value };
                items.Add(pending);
            }
            else if (pending is not null)
            {
                var cut = value.IndexOf('#');
                pending.File = (cut >= 0 ? value[..cut] : value).TrimStart('/');
                pending.Anchor = cut >= 0 ? value[(cut + 1)..] : "";
                pending = null;
            }
        }
        return items;
    }

    private static List<TocItem> LoadFromPages(string workspace)
    {
        var items = new List<TocItem>();
        var files = Directory.EnumerateFiles(workspace, "*.htm*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(workspace, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("#") && !f.StartsWith("$"))
            .Where(f => !f.Equals("index.html", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var rel in files)
        {
            var title = rel;
            try
            {
                var m = TitleRegex.Match(TextFile.Read(Path.Combine(workspace, rel)).Text);
                if (m.Success && m.Groups[1].Value.Trim().Length > 0)
                    title = Regex.Replace(m.Groups[1].Value, "<[^>]+>", "").Trim();
            }
            catch { }
            items.Add(new TocItem { Level = 1, Text = title, File = rel });
        }
        return items;
    }

    /// <summary>规范化：首项始终 1 级，其余不得跳级（最多比前一项深 1 级）</summary>
    public static void Normalize(List<TocItem> items)
    {
        if (items.Count == 0) return;
        items[0].Level = 1;
        for (var i = 1; i < items.Count; i++)
        {
            var max = items[i - 1].Level + 1;
            if (items[i].Level < 1) items[i].Level = 1;
            if (items[i].Level > max) items[i].Level = max;
        }
    }

    public static void Save(string workspace, List<TocItem> items)
    {
        Normalize(items);
        File.WriteAllText(Path.Combine(workspace, "toc.json"),
            JsonSerializer.Serialize(items, JsonOpts), new System.Text.UTF8Encoding(false));

        // 让 make_hhp 用 toc.json 重新生成 .hhc，而不是沿用导入时那份
        var impPath = Path.Combine(workspace, "import.json");
        if (File.Exists(impPath))
        {
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(impPath));
                if (node is System.Text.Json.Nodes.JsonObject obj)
                {
                    obj["toc_file"] = null;
                    obj["toc_source"] = "edited";
                    obj["toc_entries"] = items.Count;
                    File.WriteAllText(impPath, obj.ToJsonString(JsonOpts),
                        new System.Text.UTF8Encoding(false));
                }
            }
            catch { }
        }

        var hhc = Path.Combine(workspace, "book.hhc");
        if (File.Exists(hhc))
        {
            try { File.Delete(hhc); } catch { }
        }
    }
}
