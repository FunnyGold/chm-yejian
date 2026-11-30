namespace ChmYeJiang.Services;

/// <summary>左侧目录列表的一行：层级、是否可折叠、折叠箭头方向。</summary>
public sealed class TocRow
{
    public int Index { get; init; }
    public int Level { get; init; }
    public string Text { get; init; } = "";
    public string File { get; init; } = "";
    public string Anchor { get; init; } = "";
    public bool HasChildren { get; init; }
    public bool Expanded { get; init; }

    public string Display => new string(' ', Math.Max(0, Level - 1) * 3) + Text;

    /// <summary>有子项才显示箭头；展开为 ▾，收起为 ▸。</summary>
    public string Arrow => HasChildren ? (Expanded ? "▾" : "▸") : "";
}
