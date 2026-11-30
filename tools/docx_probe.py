#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""docx 结构探测器（只读）

用途：在写 Word -> CHM 导入器之前，先摸清一份 docx 的结构质量：
  - 标题是靠大纲级别/标题样式（A 类）还是靠手动加粗放大（B 类）
  - 交叉引用域、目录域、书签、编号列表、浮动图片、公式等"高成本元素"的存量
  - 正文基准字号、样式使用分布

用法：
  python docx_probe.py <file.docx> [--json out.json] [--tree 60]

只读，不修改源文件。
"""
import sys, json, re, collections, os, zipfile

from lxml import etree
from docx import Document
from docx.text.paragraph import Paragraph

W = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
WP = 'http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing'
M = 'http://schemas.openxmlformats.org/officeDocument/2006/math'


def q(tag):
    return '{%s}%s' % (W, tag)


HEADING_RE = re.compile(r'^(heading|标题)\s*([1-9])$', re.I)
NUM_PREFIX_RE = re.compile(
    r'^\s*(第[一二三四五六七八九十百零〇\d]+[章节篇部讲回]|'
    r'第\s*\d+\s*[章节]|'
    r'\d+(?:\.\d+)*[\s、.．]|'
    r'[一二三四五六七八九十]+[、.．]|'
    r'[（(][一二三四五六七八九十\d]+[）)]|'
    r'chapter\s*\d+|附录\s*[A-Z一二三四五六七八九十\d]|'
    r'part\s*[IVXLC\d]+)', re.I)


def style_chain(style):
    out = []
    seen = set()
    cur = style
    while cur is not None:
        key = id(cur.element) if getattr(cur, 'element', None) is not None else id(cur)
        if key in seen:
            break
        seen.add(key)
        out.append(cur)
        try:
            cur = cur.base_style
        except Exception:
            cur = None
    return out


def level_from_style(style):
    """按样式名 / styleId 判断标题级别"""
    for s in style_chain(style):
        name = ''
        sid = ''
        try:
            name = (s.name or '').strip()
        except Exception:
            pass
        try:
            sid = (s.style_id or '').strip()
        except Exception:
            pass
        m = HEADING_RE.match(name)
        if m:
            return int(m.group(2))
        m = HEADING_RE.match(sid)
        if m:
            return int(m.group(2))
        if re.fullmatch(r'heading[1-9]', sid, re.I):
            return int(sid[-1])
        if re.fullmatch(r'[1-9]', sid) and 'heading' in name.lower():
            return int(sid)
    return None


def level_from_outline(el):
    """直接读 w:pPr/w:outlineLvl"""
    if el is None:
        return None
    ppr = el.find(q('pPr'))
    if ppr is None:
        return None
    ol = ppr.find(q('outlineLvl'))
    if ol is None:
        return None
    try:
        return int(ol.get(q('val'))) + 1
    except Exception:
        return None


def level_from_style_outline(style):
    for s in style_chain(style):
        try:
            el = s.element
        except Exception:
            continue
        lv = level_from_outline(el)
        if lv:
            return lv
    return None


def doc_default_pt(doc):
    try:
        dd = doc.styles.element.find(q('docDefaults'))
        if dd is not None:
            for path in (('rPrDefault', 'rPr', 'sz'),):
                node = dd
                for step in path:
                    node = node.find(q(step)) if node is not None else None
                if node is not None:
                    return int(node.get(q('val'))) / 2.0
    except Exception:
        pass
    try:
        n = doc.styles['Normal']
        if n.font is not None and n.font.size is not None:
            return n.font.size.pt
    except Exception:
        pass
    return 10.5


def style_pt(style):
    for s in style_chain(style):
        try:
            if s.font is not None and s.font.size is not None:
                return round(s.font.size.pt, 1)
        except Exception:
            pass
    return None


def para_pt(para, default_pt):
    sizes = []
    for r in para.runs:
        try:
            if r.font is not None and r.font.size is not None:
                sizes.append(round(r.font.size.pt, 1))
        except Exception:
            pass
    if sizes:
        return collections.Counter(sizes).most_common(1)[0][0]
    sp = style_pt(para.style) if para.style is not None else None
    return sp if sp is not None else default_pt


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    path = sys.argv[1]
    tree_n = 60
    json_out = None
    args = sys.argv[2:]
    i = 0
    while i < len(args):
        if args[i] == '--tree' and i + 1 < len(args):
            tree_n = int(args[i + 1]); i += 2
        elif args[i] == '--json' and i + 1 < len(args):
            json_out = args[i + 1]; i += 2
        else:
            i += 1

    doc = Document(path)
    body = doc.element.body
    default_pt = doc_default_pt(doc)

    paras = []          # (index, el, Paragraph, text)
    tables = 0
    table_rows = 0
    for child in body.iterchildren():
        if child.tag == q('p'):
            try:
                p = Paragraph(child, doc)
            except Exception:
                continue
            paras.append((len(paras), child, p, (p.text or '').strip()))
        elif child.tag == q('tbl'):
            tables += 1
            table_rows += len(child.findall(q('tr')))

    style_hist = collections.Counter()
    outline_only = []       # 有 outlineLvl 但没有标题样式
    style_only = []         # 有标题样式但没有 outlineLvl
    no_structure_big = []   # 无任何结构但字号明显大于正文（B 类信号）

    headings = []           # (level, text, para_index, source)
    size_hist = collections.Counter()
    numbered = 0

    for idx, el, p, text in paras:
        try:
            sname = p.style.name if p.style is not None else ''
        except Exception:
            sname = ''
        style_hist[sname] += 1

        lv_direct = level_from_outline(el)
        try:
            lv_style_ol = level_from_style_outline(p.style) if p.style is not None else None
        except Exception:
            lv_style_ol = None
        try:
            lv_name = level_from_style(p.style) if p.style is not None else None
        except Exception:
            lv_name = None

        lv = lv_direct or lv_style_ol or lv_name
        src = 'outlineLvl' if lv_direct else ('style.outlineLvl' if lv_style_ol else ('styleName' if lv_name else None))

        if lv and text:
            headings.append({'level': lv, 'text': text, 'para': idx, 'source': src})

        if lv_name and not lv_direct and not lv_style_ol:
            style_only.append(text[:40])
        if lv_direct and not lv_name:
            outline_only.append(text[:40])

        if not lv and text:
            try:
                ppr = el.find(q('pPr'))
                if ppr is not None and ppr.find(q('numPr')) is not None:
                    numbered += 1
            except Exception:
                pass
            pt = para_pt(p, default_pt)
            size_hist[pt] += 1
            if pt >= default_pt * 1.4:
                no_structure_big.append({'text': text[:40], 'pt': pt})

    # ---- 正文基准字号（按字符数加权）
    weighted = collections.Counter()
    for idx, el, p, text in paras:
        if not text or any(h['para'] == idx for h in headings):
            continue
        pt = para_pt(p, default_pt)
        weighted[pt] += max(len(text), 1)
    body_pt = weighted.most_common(1)[0][0] if weighted else default_pt

    # ---- 图片 / 图形
    inline_imgs = len(body.findall('.//{%s}inline' % WP))
    anchor_imgs = len(body.findall('.//{%s}anchor' % WP))
    picts = len(body.findall('.//' + q('pict')))
    omml = len(body.findall('.//{%s}oMath' % M))
    ole = len(body.findall('.//' + q('object')))

    # ---- 超链接 / 域 / 书签
    hyperlinks = body.findall('.//' + q('hyperlink'))
    ext_links = 0
    int_links = 0
    for h in hyperlinks:
        if h.get(q('anchor')):
            int_links += 1
        else:
            ext_links += 1

    instrs = []
    for el in body.iter(q('instrText')):
        if el.text and el.text.strip():
            instrs.append(el.text.strip())
    for el in body.iter(q('fldSimple')):
        v = el.get(q('instr'))
        if v:
            instrs.append(v.strip())
    field_cmds = collections.Counter()
    for s in instrs:
        tok = re.split(r'\s+', s.strip())
        if tok and tok[0]:
            field_cmds[tok[0].upper()] += 1

    bm_start = body.findall('.//' + q('bookmarkStart'))
    toc_bm = sum(1 for b in bm_start if (b.get(q('name')) or '').startswith('_Toc'))

    sdt = len(body.findall('.//' + q('sdt')))

    # ---- 媒体清单
    media = collections.Counter()
    media_bytes = 0
    try:
        with zipfile.ZipFile(path) as z:
            for n in z.namelist():
                if n.startswith('word/media/'):
                    ext = os.path.splitext(n)[1].lower().lstrip('.')
                    media[ext] += 1
                    try:
                        media_bytes += z.getinfo(n).file_size
                    except Exception:
                        pass
    except Exception:
        pass

    # ---- 分节 / 页眉页脚
    sections = len(doc.sections)
    has_header = any(s.header and not s.header.is_linked_to_previous for s in doc.sections)
    has_footer = any(s.footer and not s.footer.is_linked_to_previous for s in doc.sections)

    total_chars = sum(len(t) for _, _, _, t in paras)
    for t in body.findall('.//' + q('tbl')):
        for tx in t.iter(q('t')):
            total_chars += len(tx.text or '')

    lvl_hist = collections.Counter(h['level'] for h in headings)
    ordered_levels = sorted(lvl_hist)

    # A/B 判定
    n_para = len([1 for _, _, _, t in paras if t])
    coverage = (len(headings) / n_para * 100.0) if n_para else 0.0
    if len(headings) >= 3 and ordered_levels == list(range(1, len(ordered_levels) + 1)):
        verdict = 'A 类（结构良好：标题层级连续）'
    elif len(headings) >= 3:
        verdict = 'A 类（有标题，但层级不连续：%s）' % ordered_levels
    elif no_structure_big:
        verdict = 'B 类（无结构，仅靠字号放大）'
    else:
        verdict = '无标题结构（或整篇扁平）'

    report = {
        'file': os.path.basename(path),
        'size_bytes': os.path.getsize(path),
        'verdict': verdict,
        'paragraphs_total': len(paras),
        'paragraphs_nonempty': n_para,
        'total_chars': total_chars,
        'body_base_pt': body_pt,
        'doc_default_pt': default_pt,
        'headings_total': len(headings),
        'heading_levels': dict(sorted(lvl_hist.items())),
        'heading_coverage_pct': round(coverage, 2),
        'tables': tables,
        'table_rows': table_rows,
        'images_inline': inline_imgs,
        'images_anchor_floating': anchor_imgs,
        'images_legacy_pict': picts,
        'omml_equations': omml,
        'ole_objects': ole,
        'hyperlinks_external': ext_links,
        'hyperlinks_internal': int_links,
        'fields': dict(field_cmds),
        'bookmarks': len(bm_start),
        'toc_bookmarks': toc_bm,
        'content_controls_sdt': sdt,
        'numbered_paragraphs': numbered,
        'sections': sections,
        'has_header': has_header,
        'has_footer': has_footer,
        'media': dict(media),
        'media_bytes': media_bytes,
        'top_styles': style_hist.most_common(12),
        'body_size_hist': size_hist.most_common(8),
        'headings_with_outline_only': outline_only[:10],
        'headings_with_style_only': style_only[:10],
        'big_text_without_structure': no_structure_big[:10],
        'heading_tree': headings,
    }

    # ---------- 输出 ----------
    print('=' * 72)
    print('文件: %s  (%.2f MB)' % (report['file'], report['size_bytes'] / 1048576))
    print('判定: %s' % verdict)
    print('=' * 72)
    print('段落 %d（非空 %d）  字符 %d' % (len(paras), n_para, total_chars))
    print('正文基准字号 %.1fpt   文档默认 %.1fpt' % (body_pt, default_pt))
    print('标题 %d 个，层级分布 %s，占非空段落 %.1f%%'
          % (len(headings), dict(sorted(lvl_hist.items())), coverage))
    print()
    print('--- 高成本元素 ---')
    print('表格 %d（%d 行）' % (tables, table_rows))
    print('图片 内嵌 %d / 浮动 %d / 旧式 pict %d' % (inline_imgs, anchor_imgs, picts))
    print('公式(OMML) %d   OLE 对象 %d' % (omml, ole))
    print('超链接 外链 %d / 内链 %d   书签 %d（_Toc %d）' % (ext_links, int_links, len(bm_start), toc_bm))
    print('域: %s' % (dict(field_cmds) or '无'))
    print('编号列表段 %d   内容控件 %d   分节 %d' % (numbered, sdt, sections))
    print('页眉 %s  页脚 %s' % (has_header, has_footer))
    print('媒体: %s  合计 %.2f MB' % (dict(media) or '无', media_bytes / 1048576))
    print()
    print('--- 样式使用 Top ---')
    for n, c in style_hist.most_common(10):
        print('  %-28s %d' % (n or '(无样式)', c))
    print()
    print('--- 正文段落字号分布（无标题）---')
    for pt, c in size_hist.most_common(8):
        print('  %.1fpt  %d 段%s' % (pt, c, '   <- 正文基准' if pt == body_pt else ''))
    if outline_only:
        print('\n注意: %d 段有大纲级别但无标题样式，例: %s' % (len(outline_only), outline_only[:3]))
    if style_only:
        print('注意: %d 段有标题样式但无大纲级别，例: %s' % (len(style_only), style_only[:3]))
    if no_structure_big:
        print('注意: %d 段字号偏大但无任何结构（疑似手工标题）' % len(no_structure_big))
        for x in no_structure_big[:5]:
            print('    %.1fpt  %s' % (x['pt'], x['text']))

    print()
    print('--- 标题树（前 %d 条）---' % min(tree_n, len(headings)))
    for h in headings[:tree_n]:
        print('%s[L%d] %s' % ('  ' * (h['level'] - 1), h['level'], h['text'][:60]))
    if len(headings) > tree_n:
        print('... 还有 %d 条' % (len(headings) - tree_n))

    if json_out:
        os.makedirs(os.path.dirname(os.path.abspath(json_out)), exist_ok=True)
        with open(json_out, 'w', encoding='utf-8') as f:
            json.dump(report, f, ensure_ascii=False, indent=2)
        print('\nJSON 已写入: %s' % json_out)
    return 0


if __name__ == '__main__':
    sys.exit(main())
