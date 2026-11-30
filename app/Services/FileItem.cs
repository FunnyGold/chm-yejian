using System.ComponentModel;
using System.IO;

namespace ChmYeJiang.Services;

/// <summary>文件列表项：类型徽标 + 未保存标记。</summary>
public sealed class FileItem : INotifyPropertyChanged
{
    public string Rel { get; init; } = "";
    public string Badge { get; init; } = "FILE";
    public string BadgeBg { get; init; } = "#EDF2F7";
    public string BadgeFg { get; init; } = "#4A5568";

    private bool _dirty;
    public bool Dirty
    {
        get => _dirty;
        set
        {
            if (_dirty == value) return;
            _dirty = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dirty)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static FileItem From(string rel)
    {
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        var (badge, bg, fg) = ext switch
        {
            ".html" or ".htm" => ("HTM", "#EAF2FB", "#2B6CB0"),
            ".css" => ("CSS", "#F1EAFB", "#6B46C1"),
            ".js" => ("JS", "#FDF6E3", "#B7791F"),
            ".txt" => ("TXT", "#EDF2F7", "#4A5568"),
            ".json" => ("JSN", "#EDF2F7", "#4A5568"),
            ".hhc" => ("TOC", "#E6FFFA", "#2C7A7B"),
            ".hhk" => ("IDX", "#E6FFFA", "#2C7A7B"),
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico"
                => ("IMG", "#E6F4EA", "#2F855A"),
            _ => (ext.TrimStart('.').ToUpperInvariant() is { Length: > 0 } s
                    ? s.Substring(0, Math.Min(3, s.Length))
                    : "FILE", "#EDF2F7", "#4A5568"),
        };
        return new FileItem { Rel = rel, Badge = badge, BadgeBg = bg, BadgeFg = fg };
    }
}
