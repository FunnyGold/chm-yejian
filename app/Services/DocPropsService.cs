using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChmYeJiang.Services;

/// <summary>文档属性：书名、窗口标题、默认首页、初始窗口大小（写入 docprops.json，打包时生效）。</summary>
public sealed class DocProps
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("caption")] public string Caption { get; set; } = "";
    [JsonPropertyName("default_topic")] public string DefaultTopic { get; set; } = "";
    [JsonPropertyName("width")] public int Width { get; set; } = 960;
    [JsonPropertyName("height")] public int Height { get; set; } = 720;
}

public static class DocPropsService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string PathOf(string workspace) => Path.Combine(workspace, "docprops.json");

    /// <summary>读取属性；没有 docprops.json 时从 import.json 推断一份初值。</summary>
    public static DocProps Load(string workspace)
    {
        var p = PathOf(workspace);
        if (File.Exists(p))
        {
            try
            {
                var d = JsonSerializer.Deserialize<DocProps>(File.ReadAllText(p));
                if (d is not null) return d;
            }
            catch { }
        }

        var props = new DocProps();
        var imp = Path.Combine(workspace, "import.json");
        if (File.Exists(imp))
        {
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(imp))
                           as System.Text.Json.Nodes.JsonObject;
                props.Title = node?["title"]?.GetValue<string>() ?? "";
                props.DefaultTopic = (node?["default_topic"]?.GetValue<string>() ?? "").TrimStart('/');
            }
            catch { }
        }

        if (props.Title.Length == 0)
        {
            var idx = Path.Combine(workspace, "index.html");
            props.Title = Directory.Exists(workspace)
                ? Path.GetFileName(workspace.TrimEnd(Path.DirectorySeparatorChar))
                : "";
            if (File.Exists(idx))
            {
                try
                {
                    var m = System.Text.RegularExpressions.Regex.Match(
                        TextFile.Read(idx).Text, @"<title[^>]*>(.*?)</title>",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                        | System.Text.RegularExpressions.RegexOptions.Singleline);
                    if (m.Success) props.Title = m.Groups[1].Value.Trim();
                }
                catch { }
            }
        }

        if (props.Caption.Length == 0) props.Caption = props.Title;
        return props;
    }

    public static void Save(string workspace, DocProps props)
    {
        File.WriteAllText(PathOf(workspace), JsonSerializer.Serialize(props, JsonOpts),
            new System.Text.UTF8Encoding(false));
    }
}
