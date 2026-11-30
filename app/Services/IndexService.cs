using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChmYeJiang.Services;

public sealed class IndexItem
{
    [JsonPropertyName("keyword")] public string Keyword { get; set; } = "";
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = "";

    public string Display => $"{Keyword}   →   {File}{(string.IsNullOrEmpty(Anchor) ? "" : "#" + Anchor)}";
}

/// <summary>CHM 关键字索引（index.json ↔ .hhk）</summary>
public static class IndexService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string JsonPath(string workspace) => Path.Combine(workspace, "index.json");

    public static List<IndexItem> Load(string workspace)
    {
        var p = JsonPath(workspace);
        if (!File.Exists(p)) return new List<IndexItem>();
        try
        {
            return JsonSerializer.Deserialize<List<IndexItem>>(File.ReadAllText(p))
                   ?? new List<IndexItem>();
        }
        catch
        {
            return new List<IndexItem>();
        }
    }

    public static void Save(string workspace, List<IndexItem> items)
    {
        var cleaned = items
            .Where(i => !string.IsNullOrWhiteSpace(i.Keyword) && !string.IsNullOrWhiteSpace(i.File))
            .OrderBy(i => i.Keyword, StringComparer.OrdinalIgnoreCase)
            .ToList();
        File.WriteAllText(JsonPath(workspace), JsonSerializer.Serialize(cleaned, JsonOpts),
            new System.Text.UTF8Encoding(false));
    }

    /// <summary>从页面标题批量生成候选关键字（只在索引为空时用作起点）</summary>
    public static List<IndexItem> SuggestFromTitles(string workspace)
    {
        var items = new List<IndexItem>();
        foreach (var f in Directory.EnumerateFiles(workspace, "*.htm*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(workspace, f).Replace('\\', '/');
            if (rel.StartsWith("#") || rel.StartsWith("$")) continue;
            string title = rel;
            try
            {
                var text = TextFile.Read(f).Text;
                var m = System.Text.RegularExpressions.Regex.Match(text,
                    @"<title[^>]*>(.*?)</title>",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    | System.Text.RegularExpressions.RegexOptions.Singleline);
                if (m.Success)
                {
                    var t = System.Text.RegularExpressions.Regex
                        .Replace(m.Groups[1].Value, "<[^>]+>", "").Trim();
                    if (t.Length > 0) title = t;
                }
            }
            catch { }
            if (title.Length > 60) title = title[..60];
            items.Add(new IndexItem { Keyword = title, File = rel });
        }
        return items.OrderBy(i => i.Keyword, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
