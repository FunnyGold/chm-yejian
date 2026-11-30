#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把工作区里的所有页面拼成一个「适合打印」的 HTML，供 WebView2 导出 PDF。

用法:
  python make_print_html.py <工作区> [-o 输出文件]

要点：
  · 只取每页 <main> 里的正文，去掉侧边栏、面包屑、上下页导航
  · 每页包一层 .page，打印时自动分页
  · 相对资源路径按「相对工作区根」重写，避免子目录里的页面引用失效
  · 默认不收录 index.html（它是导航页），除非它没有 main
"""
import sys, os, re, json


def strip_tags(html):
    return re.sub(r'<[^>]+>', '', html)


def page_order(root, files):
    """优先按 toc.json / book.hhc 的顺序，其次按文件名自然排序"""
    order = []

    def push(name):
        if name and name in files and name not in order:
            order.append(name)

    toc_path = os.path.join(root, 'toc.json')
    if os.path.isfile(toc_path):
        try:
            with open(toc_path, encoding='utf-8') as f:
                for it in json.load(f):
                    push((it.get('file') or '').lstrip('/'))
        except Exception:
            pass

    if not order:
        hhc = os.path.join(root, 'book.hhc')
        if os.path.isfile(hhc):
            try:
                raw = open(hhc, 'rb').read().decode('gbk', 'replace')
                for m in re.finditer(r'name\s*=\s*"Local"\s+value\s*=\s*"([^"#]+)', raw):
                    push(m.group(1).lstrip('/'))
            except Exception:
                pass

    def natural(s):
        return [int(t) if t.isdigit() else t.lower() for t in re.split(r'(\d+)', s)]

    for f in sorted(files, key=natural):
        push(f)
    return order


def rewrite_local_refs(html, page_rel):
    """把页面里的相对引用改成相对工作区根"""
    base_dir = os.path.dirname(page_rel)

    def fix(m):
        attr, q, url = m.group('attr'), m.group('q'), m.group('url')
        u = url.strip()
        if not u or u.startswith(('#', '/', 'http:', 'https:', 'data:', 'mailto:', 'javascript:')):
            return m.group(0)
        path, sep, suffix = u.partition('#')
        suffix = (sep + suffix) if sep else ''
        path2, q2, query = path.partition('?')
        query = (q2 + query) if q2 else ''
        joined = os.path.normpath(os.path.join(base_dir, path2)).replace('\\', '/')
        if joined.startswith('..'):
            return m.group(0)
        return f'{attr}={q}{joined}{query}{suffix}{q}'

    html = re.sub(r'(?P<attr>href|src)\s*=\s*(?P<q>["\'])(?P<url>.*?)(?P=q)', fix, html)
    return html


def extract_main(html):
    m = re.search(r'<main[^>]*>(.*?)</main>', html, re.S | re.I)
    body = m.group(1) if m else None
    if body is None:
        m = re.search(r'<body[^>]*>(.*?)</body>', html, re.S | re.I)
        body = m.group(1) if m else html
    body = re.sub(r'<div class="pager">.*?</div>', '', body, flags=re.S)
    body = re.sub(r'<div class="crumb">.*?</div>', '', body, flags=re.S)
    return body


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    root = sys.argv[1]
    out = os.path.join(root, '_print.html')
    args = sys.argv[2:]
    if '-o' in args:
        out = args[args.index('-o') + 1]

    files = []
    for dp, _, names in os.walk(root):
        for n in names:
            if n.lower().endswith(('.html', '.htm')):
                files.append(os.path.relpath(os.path.join(dp, n), root).replace('\\', '/'))

    if not files:
        print('工作区里没有 HTML 页面')
        return 1

    order = page_order(root, set(files))
    sections = []
    total_chars = 0
    for rel in order:
        if rel.lower() == 'index.html' and len(order) > 1:
            continue
        try:
            html = open(os.path.join(root, rel), encoding='utf-8', errors='replace').read()
        except Exception:
            continue
        body = extract_main(html)
        if not body or not strip_tags(body).strip():
            continue
        total_chars += len(strip_tags(body))
        body = rewrite_local_refs(body, rel)
        sections.append(f'<section class="page">\n{body}\n</section>')

    css = ''
    css_path = os.path.join(root, 'style.css')
    if os.path.isfile(css_path):
        css = open(css_path, encoding='utf-8', errors='replace').read()

    doc = f"""<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8">
<title>print</title>
<style>{css}</style>
<style>
  @page {{ margin: 14mm 12mm; }}
  @media print {{
    #side, .pager, .crumb {{ display: none !important; }}
    #main {{ margin: 0 !important; padding: 0 !important; max-width: none !important; }}
    .page {{ page-break-after: always; break-after: page; }}
    .page:last-child {{ page-break-after: auto; break-after: auto; }}
  }}
  body {{ background: #fff; }}
  #main {{ margin: 0; padding: 0; max-width: none; }}
  .table-wrap, table {{ max-width: 100%; }}
  img {{ max-width: 100%; height: auto; }}
</style>
</head><body>
{chr(10).join(sections)}
</body></html>
"""
    with open(out, 'w', encoding='utf-8') as f:
        f.write(doc)
    print('生成 %s（%d 页，%d 字符）' % (out, len(sections), total_chars))
    return 0


if __name__ == '__main__':
    sys.exit(main())
