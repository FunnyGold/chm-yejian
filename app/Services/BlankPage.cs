using System.IO;
using System.Text;

namespace ChmYeJiang.Services;

/// <summary>新建页面时可选的骨架模板。</summary>
public enum PageTemplate
{
    Blank,
    TitleAndIntro,
    Sections,
    Table,
    BulletList,
}

/// <summary>在工作区里新建页面（按模板生成骨架，带 style.css 引用）。</summary>
public static class BlankPage
{
    public static string Create(string workspace, string dirRel, string fileName, string title)
        => Create(workspace, dirRel, fileName, title, PageTemplate.Blank);

    public static string Create(string workspace, string dirRel, string fileName, string title,
                                PageTemplate template = PageTemplate.Blank)
    {
        if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentException("文件名不能为空");
        if (!fileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            && !fileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            fileName += ".html";

        var dir = string.IsNullOrWhiteSpace(dirRel) ? workspace : Path.Combine(workspace, dirRel);
        Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, fileName);
        if (File.Exists(path)) throw new InvalidOperationException("同名文件已存在：" + fileName);

        var css = Path.GetRelativePath(dir, Path.Combine(workspace, "style.css")).Replace('\\', '/');
        var t = title.Replace("<", "&lt;").Replace(">", "&gt;");

        var body = new StringBuilder();
        body.AppendLine($"<h1>{t}</h1>");
        switch (template)
        {
            case PageTemplate.TitleAndIntro:
                body.AppendLine("<p class=\"lead\">在这里写这一页的说明（写完把这段替换掉）。</p>");
                break;
            case PageTemplate.Sections:
                body.AppendLine("<p class=\"lead\">分节结构的骨架：把小标题改成你的标题即可。</p>");
                body.AppendLine("<h2>第一节</h2>");
                body.AppendLine("<p></p>");
                body.AppendLine("<h2>第二节</h2>");
                body.AppendLine("<p></p>");
                body.AppendLine("<h2>第三节</h2>");
                body.AppendLine("<p></p>");
                break;
            case PageTemplate.Table:
                body.AppendLine("<div class=\"table-wrap\">");
                body.AppendLine("<table class=\"table\">");
                body.AppendLine("<tr><th>项目</th><th>数值</th><th>备注</th></tr>");
                body.AppendLine("<tr><td>&nbsp;</td><td>&nbsp;</td><td>&nbsp;</td></tr>");
                body.AppendLine("<tr><td>&nbsp;</td><td>&nbsp;</td><td>&nbsp;</td></tr>");
                body.AppendLine("</table>");
                body.AppendLine("</div>");
                break;
            case PageTemplate.BulletList:
                body.AppendLine("<ul>");
                body.AppendLine("<li>要点一</li>");
                body.AppendLine("<li>要点二</li>");
                body.AppendLine("<li>要点三</li>");
                body.AppendLine("</ul>");
                break;
            default:
                body.AppendLine("<p></p>");
                break;
        }

        var html = "<!DOCTYPE html>\n"
                   + "<html lang=\"zh-CN\">\n<head>\n<meta charset=\"utf-8\">\n"
                   + $"<title>{t}</title>\n"
                   + $"<link rel=\"stylesheet\" href=\"{css}\">\n</head>\n<body>\n"
                   + body.ToString()
                   + "</body>\n</html>\n";

        File.WriteAllText(path, html, new UTF8Encoding(false));
        return Path.GetRelativePath(workspace, path).Replace('\\', '/');
    }
}
