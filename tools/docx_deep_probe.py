#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""docx 深挖探测：专查 w:pict / VML 图形、表格形状、分页、编号、内部链接。

用法: python docx_deep_probe.py <file.docx>
"""
import sys, collections, json, os
from lxml import etree
from docx import Document

W = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
V = 'urn:schemas-microsoft-com:vml'
R = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'


def q(t):
    return '{%s}%s' % (W, t)


def ln(el):
    n = etree.QName(el)
    return '%s:%s' % ((n.namespace or '').rsplit('/', 1)[-1], n.localname)


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    doc = Document(sys.argv[1])
    body = doc.element.body

    picts = body.findall('.//' + q('pict'))
    print('w:pict 总数: %d' % len(picts))

    top = collections.Counter()
    allc = collections.Counter()
    with_img = 0
    txt_chars = 0
    in_tbl = 0
    for p in picts:
        kids = list(p)
        names = [ln(k) for k in kids]
        for n in names:
            top[n] += 1
        for el in p.iter():
            allc[ln(el)] += 1
        if p.findall('.//{%s}imagedata' % V):
            with_img += 1
        for t in p.iter(q('t')):
            txt_chars += len(t.text or '')
        anc = p.getparent()
        while anc is not None and anc.tag != q('tbl'):
            anc = anc.getparent()
        if anc is not None:
            in_tbl += 1

    print('  直接子元素 Top: %s' % top.most_common(12))
    print('  后代元素 Top: %s' % allc.most_common(20))
    print('  含 v:imagedata 的 pict: %d   位于表格内的 pict: %d' % (with_img, in_tbl))
    print('  pict 内文本合计字符: %d' % txt_chars)

    # 表格形状
    tbls = body.findall('.//' + q('tbl'))
    dims = collections.Counter()
    for t in tbls:
        rows = t.findall(q('tr'))
        cols = max((len(r.findall(q('tc'))) for r in rows), default=0)
        dims[(len(rows), cols)] += 1
    print('\n表格 %d 个，尺寸分布 (行x列): %s' % (len(tbls), dims.most_common(10)))

    # 分页
    br_page = 0
    for br in body.iter(q('br')):
        if br.get(q('type')) == 'page':
            br_page += 1
    lrpb = len(body.findall('.//' + q('lastRenderedPageBreak')))
    print('显式分页符: %d   渲染分页标记: %d' % (br_page, lrpb))

    # 编号
    numids = collections.Counter()
    for p in body.iter(q('p')):
        ppr = p.find(q('pPr'))
        if ppr is None:
            continue
        np_ = ppr.find(q('numPr'))
        if np_ is None:
            continue
        ilvl = np_.find(q('ilvl'))
        nid = np_.find(q('numId'))
        numids[(nid.get(q('val')) if nid is not None else '?',
                ilvl.get(q('val')) if ilvl is not None else '?')] += 1
    print('编号段 numId/ilvl 组合数: %d，Top: %s'
          % (len(numids), numids.most_common(8)))

    # 内部链接与书签
    print('\n--- 内部超链接 (13 个) ---')
    for h in body.findall('.//' + q('hyperlink')):
        a = h.get(q('anchor'))
        if a:
            txt = ''.join(t.text or '' for t in h.iter(q('t')))[:40]
            print('   -> #%s   %s' % (a, txt))
    print('--- 书签 ---')
    for b in body.findall('.//' + q('bookmarkStart')):
        print('   %s (id=%s)' % (b.get(q('name')), b.get(q('id'))))

    # VML rect 属性
    rects = body.findall('.//{%s}rect' % V)
    print('\n--- VML rect 属性 (%d 个) ---' % len(rects))
    attr_keys = collections.Counter()
    fills = collections.Counter()
    styles = collections.Counter()
    for r in rects:
        for k in r.attrib:
            attr_keys[etree.QName(k).localname] += 1
        f = r.get('fillcolor')
        if f:
            fills[f.lower()] += 1
        st = r.get('style') or ''
        if 'position:absolute' in st.replace(' ', ''):
            styles['absolute'] += 1
        if 'z-index' in st:
            styles['z-index'] += 1
    print('  属性出现次数: %s' % attr_keys.most_common(10))
    print('  填充色 Top: %s' % fills.most_common(8))
    print('  定位样式: %s' % dict(styles))
    for r in rects[:3]:
        print('  样本: %s' % {etree.QName(k).localname: (v[:60] if len(v) > 60 else v)
                              for k, v in r.attrib.items()})

    # numbering 定义
    try:
        import zipfile
        with zipfile.ZipFile(sys.argv[1]) as z:
            root = etree.fromstring(z.read('word/numbering.xml'))
        anum = root.findall(q('abstractNum'))
        fmts = collections.Counter()
        lvltxt = collections.Counter()
        for a in anum:
            for lvl in a.findall(q('lvl')):
                nf = lvl.find(q('numFmt'))
                lt = lvl.find(q('lvlText'))
                if nf is not None:
                    fmts[nf.get(q('val'))] += 1
                if lt is not None:
                    lvltxt[lt.get(q('val'))] += 1
        print('\nnumbering.xml: abstractNum %d, num %d'
              % (len(anum), len(root.findall(q('num')))))
        print('  numFmt: %s' % fmts.most_common(8))
        print('  lvlText Top: %s' % lvltxt.most_common(10))
    except Exception as e:
        print('\nnumbering 读取失败: %s' % e)

    # 字体
    fonts = collections.Counter()
    for rf in body.iter(q('rFonts')):
        ea = rf.get(q('eastAsia'))
        ascii_ = rf.get(q('ascii'))
        if ea or ascii_:
            fonts['%s/%s' % (ea or '-', ascii_ or '-')] += 1
    print('\n字体(eastAsia/ascii) Top: %s' % fonts.most_common(8))

    # 符号与特殊 run
    syms = len(body.findall('.//' + q('sym')))
    tabs = len(body.findall('.//' + q('tab')))
    print('w:sym 符号 %d   w:tab %d' % (syms, tabs))

    # 段落数量 Top-长度（找超长段落）
    lens = []
    for p in body.findall('.//' + q('p')):
        t = ''.join(x.text or '' for x in p.iter(q('t')))
        if t.strip():
            lens.append(len(t))
    lens.sort(reverse=True)
    print('最长段落字符数 Top5: %s   段落中位长度: %d'
          % (lens[:5], lens[len(lens) // 2] if lens else 0))


if __name__ == '__main__':
    main()
