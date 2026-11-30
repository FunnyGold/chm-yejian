#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""docx -> 静态 HTML 站（验证结构还原是否忠实，不涉及 CHM 打包）

设计目标：先用真实文档验证「Word 结构 -> HTML 页面树」的映射规则，
产出一个能在浏览器里直接翻的静态站；规则确定后再移植到 C# 导入器。

用法:
  python docx2html.py <file.docx> -o <outdir>
                      [--split-level 8]   # <=该级别的标题切新页
                      [--toc-depth 4]     # 侧边目录显示到第几级
                      [--title 书名]

输出:
  index.html        封面 + 完整目录
  s001.html ...     正文页
  style.css         样式
  assets/           引用到的图片
  report.json       统计与问题清单
"""
import sys, os, re, json, shutil, zipfile, html, collections
from lxml import etree
from docx import Document

W = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
R = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
WP = 'http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing'
A = 'http://schemas.openxmlformats.org/drawingml/2006/main'
V = 'urn:schemas-microsoft-com:vml'
O = 'urn:schemas-microsoft-com:office:office'

CN_NUM = '零一二三四五六七八九十'

EMBED_SIDEBAR = False  # 默认不再把目录侧栏嵌进每一页（CHM 左侧本来就有目录树）
PAGE_ENCODING = 'gbk'   # CHM 是 Windows/IE 格式，老阅读器（手机 App 等）按 ANSI 解码，用 GBK 最稳
TABLE_MAX_ROWS = 20   # 单张表最多多少行，超出则拆到新页（表头重复）
KEEP_SPACING = True
BASE_STYLE = {}   # doc_baseline() 的结果，用于省略与正文相同的样式   # False 时忽略 Word 的段前段后与行距，用网页默认间距

def q(t):
    return '{%s}%s' % (W, t)


def qa(t):
    return '{%s}%s' % (A, t)


def esc(s):
    return html.escape(s or '', quote=False)


def attr(s):
    return html.escape(s or '', quote=True)


HEADING_RE = re.compile(r'^(heading|标题)\s*([1-9])$', re.I)


# ---------------------------------------------------------------- 结构解析
def style_chain(style):
    out, seen, cur = [], set(), style
    while cur is not None:
        k = id(getattr(cur, 'element', cur))
        if k in seen:
            break
        seen.add(k)
        out.append(cur)
        try:
            cur = cur.base_style
        except Exception:
            cur = None
    return out


def level_from_outline(el):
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


def level_from_style(style):
    if style is None:
        return None
    for s in style_chain(style):
        try:
            nm = (s.name or '').strip()
            sid = (s.style_id or '').strip()
        except Exception:
            continue
        m = HEADING_RE.match(nm) or HEADING_RE.match(sid)
        if m:
            return int(m.group(2))
        if re.fullmatch(r'heading[1-9]', sid, re.I):
            return int(sid[-1])
    return None


def para_heading_level(p_el, para):
    lv = level_from_outline(p_el)
    if lv:
        return lv
    try:
        st = para.style
    except Exception:
        return None
    if st is not None:
        lv = level_from_outline(st.element)
        if lv:
            return lv
    return level_from_style(st)


def has_numpr(p_el):
    ppr = p_el.find(q('pPr'))
    if ppr is None:
        return None
    np_ = ppr.find(q('numPr'))
    if np_ is None:
        return None
    ilvl = np_.find(q('ilvl'))
    nid = np_.find(q('numId'))
    try:
        lvl = int(ilvl.get(q('val'))) if ilvl is not None else 0
    except Exception:
        lvl = 0
    n = nid.get(q('val')) if nid is not None else '0'
    return (n, lvl)


def para_text(p_el):
    return ''.join(t.text or '' for t in p_el.iter(q('t')))


def is_hr_rect(r):
    return (r.get('hr') in ('t', 'true', '1')
            or r.get('{%s}hr' % O) in ('t', 'true', '1'))


def has_hr(p_el):
    for r in p_el.findall('.//{%s}rect' % V):
        if is_hr_rect(r):
            return True
    return False



def doc_baseline(doc):
    """文档级基线：docDefaults + Normal 样式里的字体 / 字号 / 行距 / 首行缩进。"""
    out = {}

    def take(rpr, ppr):
        if rpr is not None:
            sz = rpr.find(q('sz'))
            if sz is not None and 'size' not in out:
                try:
                    v = float(sz.get(q('val'))) / 2.0
                    if 4 <= v <= 72:
                        out['size'] = v
                except Exception:
                    pass
            rf = rpr.find(q('rFonts'))
            if rf is not None and 'font' not in out:
                face = (rf.get(q('eastAsia')) or '').strip() or (rf.get(q('ascii')) or '').strip()
                if face and len(face) <= 40:
                    out['font'] = face
        if ppr is not None:
            sp = ppr.find(q('spacing'))
            if sp is not None and 'line' not in out:
                line = sp.get(q('line'))
                rule = (sp.get(q('lineRule')) or 'auto')
                try:
                    lv = int(line)
                    out['line'] = round(lv / 240.0, 2) if rule == 'auto' else None
                except Exception:
                    pass
            ind = ppr.find(q('ind'))
            if ind is not None and 'indent' not in out:
                fc = ind.get(q('firstLineChars'))
                fl = ind.get(q('firstLine'))
                if fc:
                    try:
                        out['indent'] = '%gem' % (int(fc) / 100.0)
                    except Exception:
                        pass
                elif fl:
                    try:
                        out['indent'] = '%gpt' % (int(fl) / 20.0)
                    except Exception:
                        pass

    try:
        dd = doc.styles.element.find(q('docDefaults'))
        if dd is not None:
            d = dd.find(q('rPrDefault'))
            if d is not None:
                take(d.find(q('rPr')), None)
            d = dd.find(q('pPrDefault'))
            if d is not None:
                take(None, d.find(q('pPr')))
    except Exception:
        pass
    try:
        for el in doc.styles.element.findall(q('style')):
            if (el.get(q('default')) or '') in ('1', 'true') and el.get(q('type')) == 'paragraph':
                take(el.find(q('rPr')), el.find(q('pPr')))
                break
    except Exception:
        pass
    try:
        normal = doc.styles['Normal']
        take(normal.element.find(q('rPr')), normal.element.find(q('pPr')))
    except Exception:
        pass
    return out



def _collect_ppr(pr, out):
    """把一段 pPr 的属性并进 out（样式链用同名覆盖）。"""
    if pr is None:
        return
    jc = pr.find(q('jc'))
    if jc is not None:
        out['jc'] = jc.get(q('val'))
    ind = pr.find(q('ind'))
    if ind is not None:
        for k in ('firstLineChars', 'firstLine', 'left', 'right'):
            v = ind.get(q(k))
            if v is not None:
                out[k] = v
    sp = pr.find(q('spacing'))
    if sp is not None:
        for k in ('line', 'lineRule', 'before', 'after'):
            v = sp.get(q(k))
            if v is not None:
                out[k] = v
    shd = pr.find(q('shd'))
    if shd is not None:
        fill = (shd.get(q('fill')) or '').strip()
        if re.fullmatch(r'[0-9a-fA-F]{6}', fill) and fill.lower() != 'ffffff':
            out['fill'] = fill


def para_props(para, p_el):
    """段落属性 = 样式链（基类在前）+ 直接格式。Word 的中文缩进多半写在样式里。"""
    merged = {}
    chain = []
    try:
        st = para.style
        seen = set()
        while st is not None and id(st) not in seen:
            seen.add(id(st))
            chain.append(st.element)
            st = st.base_style
    except Exception:
        chain = []
    for el in reversed(chain):
        _collect_ppr(el.find(q('pPr')), merged)
    _collect_ppr(p_el.find(q('pPr')), merged)
    return merged


def css_from_props(m):
    css = []
    if 'firstLineChars' in m:
        try:
            css.append('text-indent:%gem' % (int(m['firstLineChars']) / 100.0))
        except Exception:
            pass
    elif 'firstLine' in m:
        try:
            css.append('text-indent:%gpt' % (int(m['firstLine']) / 20.0))
        except Exception:
            pass
    for key, prop in (('left', 'margin-left'), ('right', 'margin-right')):
        if key in m:
            try:
                css.append('%s:%gpt' % (prop, int(m[key]) / 20.0))
            except Exception:
                pass
    if KEEP_SPACING and 'line' in m:
        try:
            lv = int(m['line'])
            rule = m.get('lineRule') or 'auto'
            if rule == 'auto':
                lh = lv / 240.0
                # 用 Word 里的真实行距，但夹在 1.15~2.2 之间
                lh = max(1.15, min(2.2, lh))
                css.append('line-height:%.2f' % lh)
            elif rule == 'exact':
                css.append('line-height:%gpt' % (lv / 20.0))
        except Exception:
            pass
    if KEEP_SPACING:
        for key, prop in (('before', 'margin-top'), ('after', 'margin-bottom')):
            if key in m:
                try:
                    pt = int(m[key]) / 20.0
                    # 0 磅不写死，交给 CSS 的默认段间距，否则段落会粘在一起
                    if pt > 0.5:
                        css.append('%s:%gpt' % (prop, pt))
                except Exception:
                    pass
    if 'fill' in m:
        css.append('background:#%s' % m['fill'])
    return ';'.join(css)


def para_style(ppr):
    """段落级：首行缩进 / 左右缩进 / 行距 / 段前段后 / 底纹 -> 内联样式。"""
    if ppr is None:
        return ""
    css = []
    ind = ppr.find(q("ind"))
    if ind is not None:
        fl_chars = ind.get(q("firstLineChars"))
        fl = ind.get(q("firstLine"))
        if fl_chars:
            try:
                css.append("text-indent:%gem" % (int(fl_chars) / 100.0))
            except Exception:
                pass
        elif fl:
            try:
                css.append("text-indent:%gpt" % (int(fl) / 20.0))
            except Exception:
                pass
        for key, prop in (("left", "margin-left"), ("right", "margin-right")):
            v = ind.get(q(key))
            if v:
                try:
                    css.append("%s:%gpt" % (prop, int(v) / 20.0))
                except Exception:
                    pass
    sp = ppr.find(q("spacing")) if KEEP_SPACING else None
    if sp is not None:
        line = sp.get(q("line"))
        rule = (sp.get(q("lineRule")) or "auto")
        if line:
            try:
                lv = int(line)
                if rule == "auto":
                    css.append("line-height:%.2f" % (lv / 240.0))
                elif rule == "exact":
                    css.append("line-height:%gpt" % (lv / 20.0))
            except Exception:
                pass
        for key, prop in (("before", "margin-top"), ("after", "margin-bottom")):
            v = sp.get(q(key))
            if v:
                try:
                    css.append("%s:%gpt" % (prop, int(v) / 20.0))
                except Exception:
                    pass
    shd = ppr.find(q("shd"))
    if shd is not None:
        fill = (shd.get(q("fill")) or "").strip()
        if re.fullmatch(r"[0-9a-fA-F]{6}", fill) and fill.lower() != "ffffff":
            css.append("background:#%s" % fill)
    return ";".join(css)


def classify_para(p_el, para):
    txt = para_text(p_el)
    if not txt.strip():
        if has_hr(p_el):
            return {'t': 'hr'}
        if p_el.findall('.//' + q('drawing')) or p_el.findall('.//' + q('object')):
            return {'t': 'p', 'el': p_el, 'align': None, 'empty_img': True}
        return None
    lvl = para_heading_level(p_el, para)
    if lvl:
        return {'t': 'h', 'level': min(lvl, 9), 'text': txt.strip(), 'el': p_el}
    num = has_numpr(p_el)
    if num:
        return {'t': 'li', 'el': p_el, 'numId': num[0], 'ilvl': min(num[1], 8)}
    props = para_props(para, p_el)
    align = props.get('jc')
    style = css_from_props(props)
    if align == 'both':
        align = 'justify'
    # Word 的分页：显式分页符、段落前分页、Word 渲染分页位置
    pb = False
    try:
        for br in p_el.findall('.//' + q('br')):
            if (br.get(q('type')) or '') == 'page':
                pb = True
                break
        if not pb:
            ppr2 = p_el.find(q('pPr'))
            if ppr2 is not None:
                pbb = ppr2.find(q('pageBreakBefore'))
                if pbb is not None:
                    v = (pbb.get(q('val')) or 'true')
                    pb = v not in ('0', 'false')
    except Exception:
        pass
    return {'t': 'p', 'el': p_el, 'align': align, 'style': style, 'pagebreak': pb}



def split_para_by_pagebreak(p_el, doc):
    """按 Word 的分页位置把段落拆成多段（只在段落/run 边界拆，保留标题识别）。"""
    brs = [b for b in p_el.findall('.//' + q('br')) if (b.get(q('type')) or '') == 'page']
    if not brs:
        return [p_el]

    groups = []
    cur = []
    pending_break = False
    for child in list(p_el):
        tag = etree.QName(child).localname
        if tag == 'pPr':
            continue
        hit = any(
            (b.get(q('type')) or '') == 'page' for b in child.findall('.//' + q('br')))
        if hit and cur:
            groups.append((cur, pending_break))
            cur = []
            pending_break = True
        cur.append(child)
    if cur:
        groups.append((cur, pending_break))
    if len(groups) <= 1:
        return [p_el]

    out = []
    ppr = p_el.find(q('pPr'))
    for i, (runs, pb) in enumerate(groups):
        newp = etree.Element(q('p'))
        if ppr is not None:
            newp.append(etree.fromstring(etree.tostring(ppr)))
        for r in runs:
            newp.append(etree.fromstring(etree.tostring(r)))
        if i > 0:
            newp.set('__pagebreak', '1')
        out.append(newp)
    return out


def split_table_blocks(tbl_el, max_rows=None):
    """长表格按行数拆成多个 table：表头（首行）重复，后续块标记分页。"""
    limit = max_rows or TABLE_MAX_ROWS
    rows = tbl_el.findall(q('tr'))
    if limit <= 0 or len(rows) <= limit:
        return [{'t': 'table', 'el': tbl_el}]
    header = rows[0]
    body = rows[1:]
    out = []
    for i in range(0, len(body), limit):
        chunk = body[i:i + limit]
        newtbl = etree.Element(q('tbl'))
        for src in (tbl_el.find(q('tblPr')), tbl_el.find(q('tblGrid'))):
            if src is not None:
                newtbl.append(etree.fromstring(etree.tostring(src)))
        newtbl.append(etree.fromstring(etree.tostring(header)))
        for r in chunk:
            newtbl.append(etree.fromstring(etree.tostring(r)))
        b = {'t': 'table', 'el': newtbl}
        if out:
            b['pagebreak'] = True
            b['cont'] = True
        out.append(b)
    return out


def parse_blocks(parent, doc):
    """把 p / tbl 序列解析成块列表，连续的 li 合并成 list"""
    blocks = []
    cur_list = None
    for child in parent.iterchildren():
        if child.tag == q('p'):
            try:
                from docx.text.paragraph import Paragraph
                pieces = split_para_by_pagebreak(child, doc)
            except Exception:
                pieces = [child]
            for piece in pieces:
                try:
                    para = Paragraph(piece, doc)
                except Exception:
                    continue
                b = classify_para(piece, para)
                if b is None:
                    cur_list = None
                    continue
                if piece.get('__pagebreak') == '1':
                    b['pagebreak'] = True
                if b['t'] == 'li':
                    if cur_list is None:
                        cur_list = {'t': 'list', 'numId': b['numId'], 'items': []}
                        blocks.append(cur_list)
                    cur_list['items'].append(b)
                    continue
                cur_list = None
                blocks.append(b)
            continue
        elif child.tag == q('tbl'):
            cur_list = None
            blocks.extend(split_table_blocks(child))
        elif child.tag == q('sdt'):
            cur_list = None
            content = child.find(q('sdtContent'))
            if content is not None:
                blocks.extend(parse_blocks(content, doc))
        else:
            cur_list = None
    return blocks


# ---------------------------------------------------------------- 编号定义
def load_numbering(path):
    num2abs, abslvls = {}, {}
    try:
        with zipfile.ZipFile(path) as z:
            if 'word/numbering.xml' not in z.namelist():
                return num2abs, abslvls
            root = etree.fromstring(z.read('word/numbering.xml'))
    except Exception:
        return num2abs, abslvls
    for num in root.findall(q('num')):
        nid = num.get(q('numId'))
        ref = num.find(q('abstractNumId'))
        if ref is not None:
            num2abs[nid] = ref.get(q('val'))
    for a in root.findall(q('abstractNum')):
        aid = a.get(q('abstractNumId'))
        table = {}
        for lvl in a.findall(q('lvl')):
            il = lvl.get(q('ilvl'))
            nf = lvl.find(q('numFmt'))
            table[il] = nf.get(q('val')) if nf is not None else 'decimal'
        abslvls[aid] = table
    return num2abs, abslvls


OL_TYPE = {'decimal': '1', 'lowerLetter': 'a', 'upperLetter': 'A',
           'lowerRoman': 'i', 'upperRoman': 'I', 'decimalZero': '1'}


# ---------------------------------------------------------------- 渲染上下文
class Ctx:
    def __init__(self, doc, docx_path, outdir):
        self.doc = doc
        self.docx_path = docx_path
        self.outdir = outdir
        self.assets = os.path.join(outdir, 'assets')
        os.makedirs(self.assets, exist_ok=True)
        self.copied = {}
        self.count = collections.Counter()
        self.unresolved = []
        self.bookmark_anchor = {}      # 书签名 -> 标题锚点 id
        self.anchor_page = {}          # 标题锚点 id -> 页面文件
        self.media_used = set()
        self.rels = doc.part.rels
        self.num2abs, self.abslvls = load_numbering(docx_path)
        self.styles_by_id = {}
        self._rpr_cache = {}
        self.default_rpr = None
        try:
            styles_el = doc.styles.element
            for st in styles_el.findall(q('style')):
                sid = st.get(q('styleId'))
                if sid:
                    self.styles_by_id[sid] = st
            dd = styles_el.find(q('docDefaults'))
            if dd is not None:
                d = dd.find(q('rPrDefault'))
                if d is not None:
                    self.default_rpr = d.find(q('rPr'))
        except Exception:
            pass

    def href_for(self, bookmark_name):
        aid = self.bookmark_anchor.get(bookmark_name)
        if not aid:
            return None
        page = self.anchor_page.get(aid)
        if not page:
            return None
        return '%s#%s' % (page, aid)

    def numfmt(self, num_id, ilvl):
        aid = self.num2abs.get(num_id)
        if not aid:
            return 'decimal'
        return self.abslvls.get(aid, {}).get(str(ilvl), 'decimal')

    def image(self, rid, px_w, px_h, alt=''):
        try:
            part = self.rels[rid].target_part
            name = os.path.basename(str(part.partname))
        except Exception:
            return ''
        if name not in self.copied:
            try:
                blob = self.rels[rid].target_part.blob
            except Exception:
                return ''
            dst = os.path.join(self.assets, name)
            opt, note = img_optimize(blob, name)
            if note and len(opt) < len(blob):
                self.count["img_saved_bytes"] += (len(blob) - len(opt))
                blob = opt
            with open(dst, 'wb') as f:
                f.write(blob)
            self.copied[name] = True
            self.media_used.add(name)
        self.count['images'] += 1
        style = ''
        if px_w:
            style = ' style="width:%dpx;max-width:100%%;height:auto"' % px_w
        return ('<img class="pic" src="assets/%s" alt="%s"%s loading="lazy">'
                % (attr(name), attr(alt), style))


# ---------------------------------------------------------------- 行内渲染

def img_optimize(blob, name, max_width=1200, jpeg_quality=88):
    """图片压缩：超过 max_width 等比缩小；PNG 优化、JPEG 降质量。"""
    ext = os.path.splitext(name)[1].lower()
    if ext not in ('.png', '.jpg', '.jpeg'):
        return blob, ''
    try:
        from PIL import Image
        import io
    except Exception:
        return blob, ''
    try:
        im = Image.open(io.BytesIO(blob))
        im.load()
    except Exception:
        return blob, ''
    try:
        w0, h0 = im.size
        if w0 > max_width:
            im = im.resize((max_width, max(1, int(h0 * max_width / float(w0)))), Image.LANCZOS)
        buf = io.BytesIO()
        if ext in ('.jpg', '.jpeg'):
            if im.mode not in ('RGB', 'L'):
                im = im.convert('RGB')
            im.save(buf, format='JPEG', quality=jpeg_quality, optimize=True, progressive=True)
        else:
            if im.mode == 'P':
                im = im.convert('RGBA')
            im.save(buf, format='PNG', optimize=True)
        out = buf.getvalue()
        if len(out) >= len(blob):
            return blob, ''
        note = ('%d→%dpx' % (w0, im.size[0])) if w0 > max_width else 'recompress'
        return out, note
    except Exception:
        return blob, ''


def _style_chain_by_id(ctx, style_id):
    """按 basedOn 链取样式元素，基类在前。"""
    out = []
    seen = set()
    cur = style_id
    while cur and cur not in seen:
        seen.add(cur)
        el = ctx.styles_by_id.get(cur)
        if el is None:
            break
        out.append(el)
        b = el.find(q('basedOn'))
        cur = b.get(q('val')) if b is not None else None
    out.reverse()
    return out


def _set_prop(target, child):
    """把 child 复制进 target，同名标签先删掉（后写覆盖先写）。"""
    tag = etree.QName(child).localname
    for old in list(target):
        if etree.QName(old).localname == tag:
            target.remove(old)
    target.append(etree.fromstring(etree.tostring(child)))


def merged_rpr(ctx, p_el, r_el):
    """docDefaults -> 段落样式链 -> 字符样式链 -> 直接格式，合成一个 rPr。"""
    # 缓存键：段落样式 + 字符样式 + 直接 rPr 的原文
    key = None
    try:
        ppr = p_el.find(q('pPr')) if p_el is not None else None
        ps = ppr.find(q('pStyle')) if ppr is not None else None
        psid = ps.get(q('val')) if ps is not None else ''
        rpr0 = r_el.find(q('rPr')) if r_el is not None else None
        rs = rpr0.find(q('rStyle')) if rpr0 is not None else None
        rsid = rs.get(q('val')) if rs is not None else ''
        direct = etree.tostring(rpr0) if rpr0 is not None else b''
        key = (psid, rsid, direct)
        cached = ctx._rpr_cache.get(key)
        if cached is not None:
            return cached
    except Exception:
        key = None
    out = etree.Element(q('rPr'))
    if ctx.default_rpr is not None:
        for ch in ctx.default_rpr:
            _set_prop(out, ch)

    ppr = p_el.find(q('pPr')) if p_el is not None else None
    if ppr is not None:
        ps = ppr.find(q('pStyle'))
        if ps is not None:
            for el in _style_chain_by_id(ctx, ps.get(q('val'))):
                src = el.find(q('rPr'))
                if src is not None:
                    for ch in src:
                        _set_prop(out, ch)

    rpr = r_el.find(q('rPr')) if r_el is not None else None
    if rpr is not None:
        rs = rpr.find(q('rStyle'))
        if rs is not None:
            for el in _style_chain_by_id(ctx, rs.get(q('val'))):
                src = el.find(q('rPr'))
                if src is not None:
                    for ch in src:
                        _set_prop(out, ch)
        for ch in rpr:
            if etree.QName(ch).localname != 'rStyle':
                _set_prop(out, ch)
    if key is not None:
        try:
            if len(ctx._rpr_cache) > 20000:
                ctx._rpr_cache.clear()
            ctx._rpr_cache[key] = out
        except Exception:
            pass
    return out


def fmt_wrap(inner, rpr):
    if not inner or rpr is None:
        return inner
    b = rpr.find(q('b')) is not None
    i = rpr.find(q('i')) is not None
    u = rpr.find(q('u'))
    st = rpr.find(q('strike'))
    dst = rpr.find(q('dstrike'))
    va = rpr.find(q('vertAlign'))
    if b:
        inner = '<strong>%s</strong>' % inner
    if i:
        inner = '<em>%s</em>' % inner
    if u is not None and u.get(q('val')) != 'none':
        inner = '<u>%s</u>' % inner
    if st is not None or dst is not None:
        inner = '<s>%s</s>' % inner
    if va is not None:
        v = va.get(q('val'))
        if v == 'superscript':
            inner = '<sup>%s</sup>' % inner
        elif v == 'subscript':
            inner = '<sub>%s</sub>' % inner
    # 字体 / 字号 / 颜色 / 高亮底纹：Word 里最常用的四项，写成内联样式
    style = []
    col = rpr.find(q('color'))
    if col is not None:
        v = (col.get(q('val')) or '').strip()
        if re.fullmatch(r'[0-9a-fA-F]{6}', v) and v.upper() not in ('000000',):
            style.append('color:#%s' % v)
    sz = rpr.find(q('sz'))
    if sz is not None:
        try:
            pt = float(sz.get(q('val'))) / 2.0
            base_pt = BASE_STYLE.get('size')
            if 4 <= pt <= 96 and (base_pt is None or abs(pt - base_pt) > 0.01):
                style.append('font-size:%gpt' % pt)
        except Exception:
            pass
    rf = rpr.find(q('rFonts'))
    if rf is not None:
        face = (rf.get(q('eastAsia')) or '').strip() or (rf.get(q('ascii')) or '').strip()
        if face and len(face) <= 40 and face != BASE_STYLE.get('font'):
            style.append('font-family:%s' % face.replace('"', '').replace("'", ''))
    hl = rpr.find(q('highlight'))
    if hl is not None:
        hl_map = {'yellow': '#ffff00', 'green': '#00ff00', 'cyan': '#00ffff',
                  'magenta': '#ff00ff', 'blue': '#0000ff', 'red': '#ff0000',
                  'darkBlue': '#000080', 'darkCyan': '#008080', 'darkGreen': '#008000',
                  'darkMagenta': '#800080', 'darkRed': '#800000', 'darkYellow': '#808000',
                  'darkGray': '#808080', 'lightGray': '#c0c0c0', 'black': '#000000'}
        v = hl_map.get((hl.get(q('val')) or '').strip())
        if v:
            style.append('background:%s' % v)
    shd = rpr.find(q('shd'))
    if shd is not None:
        fill = (shd.get(q('fill')) or '').strip()
        if re.fullmatch(r'[0-9a-fA-F]{6}', fill) and fill.lower() != 'ffffff':
            style.append('background:#%s' % fill)
    if style:
        inner = '<span style="%s">%s</span>' % (';'.join(style), inner)
    return inner


def render_drawing(d_el, ctx):
    out = []
    for blip in d_el.iter(qa('blip')):
        rid = blip.get('{%s}embed' % R) or blip.get('{%s}link' % R)
        w = h = None
        ext = d_el.find('.//{%s}extent' % WP)
        if ext is not None:
            try:
                w = int(int(ext.get('cx')) / 9525)
                h = int(int(ext.get('cy')) / 9525)
                if w > 900:
                    ratio = 900.0 / w
                    w, h = 900, int(h * ratio)
            except Exception:
                pass
        if rid:
            img = ctx.image(rid, w, h)
            if img:
                out.append(img)
    return ''.join(out)


def render_run(r_el, ctx, p_el=None):
    rpr = merged_rpr(ctx, p_el, r_el)
    parts = []
    for child in r_el:
        tag = etree.QName(child).localname
        if tag == 't':
            parts.append(esc(child.text))
        elif tag == 'br':
            parts.append('<br>')
        elif tag == 'tab':
            parts.append('&nbsp;&nbsp;&nbsp;&nbsp;')
        elif tag == 'noBreakHyphen':
            parts.append('-')
        elif tag == 'drawing':
            parts.append(render_drawing(child, ctx))
        elif tag == 'pict':
            for r in child.findall('.//{%s}rect' % V):
                if not is_hr_rect(r):
                    continue
                parts.append('<hr>')
                ctx.count['hr'] += 1
        elif tag == 'object':
            parts.append('<span class="ole">[内嵌对象]</span>')
            ctx.count['ole'] += 1
        elif tag == 'instrText':
            pass
    inner = ''.join(parts)
    return fmt_wrap(inner, rpr)


def render_inline(p_el, ctx):
    out = []

    def walk(el):
        for child in el:
            t = etree.QName(child).localname
            if t == 'r':
                out.append(render_run(child, ctx, p_el))
            elif t == 'hyperlink':
                rid = child.get('{%s}id' % R)
                anchor = child.get(q('anchor'))
                inner = []
                for r in child.findall(q('r')):
                    inner.append(render_run(r, ctx, p_el))
                body = ''.join(inner)
                if anchor:
                    target = ctx.href_for(anchor)
                    if target:
                        out.append('<a href="%s">%s</a>' % (attr(target), body))
                        ctx.count['link_in'] += 1
                    else:
                        out.append('<a class="broken" href="#">%s</a>' % body)
                        ctx.count['link_broken'] += 1
                        ctx.unresolved.append(anchor)
                elif rid:
                    try:
                        url = ctx.rels[rid].target_ref
                    except Exception:
                        url = ''
                    if url:
                        out.append('<a href="%s" target="_blank" rel="noopener">%s</a>'
                                   % (attr(url), body))
                        ctx.count['link_ext'] += 1
                    else:
                        out.append(body)
                else:
                    out.append(body)
            elif t in ('sdt', 'smartTag', 'ins'):
                walk(child)
            elif t == 'sdtContent':
                walk(child)
            elif t == 'bookmarkStart':
                pass
            elif t == 'fldSimple':
                walk(child)
    walk(p_el)
    return ''.join(out)


# ---------------------------------------------------------------- 表格
def cell_text(tc_el):
    return ''.join(t.text or '' for t in tc_el.iter(q('t')))


def build_grid(tbl_el):
    rows = tbl_el.findall(q('tr'))
    grid = []
    for r_i, tr in enumerate(rows):
        row = []
        col = 0
        for tc in tr.findall(q('tc')):
            tcpr = tc.find(q('tcPr'))
            span = 1
            vmerge = None
            if tcpr is not None:
                gs = tcpr.find(q('gridSpan'))
                if gs is not None:
                    try:
                        span = int(gs.get(q('val')))
                    except Exception:
                        span = 1
                vm = tcpr.find(q('vMerge'))
                if vm is not None:
                    vmerge = vm.get(q('val')) or 'continue'
            row.append({'el': tc, 'col': col, 'span': span, 'vmerge': vmerge,
                        'text': cell_text(tc).strip()})
            col += span
        grid.append(row)
    return grid


def render_table(tbl_el, ctx):
    grid = build_grid(tbl_el)
    n_rows = len(grid)
    max_cols = max((sum(c['span'] for c in row) for row in grid), default=0)
    if not grid or not max_cols:
        return ''

    # 单元格内块
    def cell_html(tc):
        blocks = parse_blocks(tc, ctx.doc)
        return render_blocks_inner(blocks, ctx)

    # 计算 vMerge 的 rowspan
    occ = [[None] * max_cols for _ in range(n_rows)]
    for r_i, row in enumerate(grid):
        for cell in row:
            for k in range(cell['span']):
                if cell['col'] + k < max_cols:
                    occ[r_i][cell['col'] + k] = cell

    for r_i, row in enumerate(grid):
        for cell in row:
            if cell['vmerge'] == 'restart':
                span_cols = [cell['col'] + k for k in range(cell['span'])]
                rs = 1
                for nr in range(r_i + 1, n_rows):
                    ok = all(occ[nr][c] is not None and occ[nr][c].get('vmerge') == 'continue'
                             for c in span_cols)
                    if not ok:
                        break
                    rs += 1
                cell['rowspan'] = rs
            elif cell['vmerge'] == 'continue':
                cell['skip'] = True
            else:
                cell['rowspan'] = 1

    # 1x1 表格当提示框
    if n_rows == 1 and max_cols == 1:
        ctx.count['callout'] += 1
        return '<div class="callout">%s</div>' % cell_html(grid[0][0]['el'])

    # 列宽
    colgroup = ''
    tg = tbl_el.find(q('tblGrid'))
    if tg is not None:
        ws = []
        for gc in tg.findall(q('gridCol')):
            try:
                ws.append(int(gc.get(q('w'))))
            except Exception:
                ws.append(0)
        if ws and sum(ws) > 0:
            total = float(sum(ws))
            colgroup = '<colgroup>' + ''.join(
                '<col style="width:%.1f%%">' % (w * 100.0 / total) for w in ws) + '</colgroup>'

    cls = 'table'
    if n_rows <= 2 and max_cols <= 2:
        cls += ' box'
    out = ['<div class="table-wrap"><table class="%s">' % cls, colgroup]
    for r_i, row in enumerate(grid):
        cells = []
        tag = 'th' if r_i == 0 and n_rows > 1 and is_header_row(grid[0]) else 'td'
        for cell in row:
            if cell.get('skip'):
                continue
            extra = ''
            if cell['span'] > 1:
                extra += ' colspan="%d"' % cell['span']
            rs = cell.get('rowspan', 1)
            if rs > 1:
                extra += ' rowspan="%d"' % rs
            cells.append('<%s%s>%s</%s>' % (tag, extra, cell_html(cell['el']), tag))
        out.append('<tr>%s</tr>' % ''.join(cells))
    out.append('</table></div>')
    ctx.count['tables'] += 1
    return ''.join(out)


def is_header_row(row):
    """首行若全加粗且无空单元格，视为表头"""
    if not row:
        return False
    for cell in row:
        tc = cell['el']
        for r in tc.iter(q('r')):
            rpr = r.find(q('rPr'))
            if rpr is None or rpr.find(q('b')) is None:
                return False
    return True


# ---------------------------------------------------------------- 块渲染
def render_list(items, ctx):
    """按 ilvl 生成嵌套列表"""
    root = []
    stack = [(0, root, None)]

    def new_node(it):
        fmt = ctx.numfmt(it['numId'], it['ilvl'])
        ordered = fmt not in ('bullet', 'none')
        return {'html': None, 'it': it, 'fmt': fmt, 'ordered': ordered, 'children': []}

    for it in items:
        lvl = it['ilvl']
        while len(stack) > 1 and stack[-1][0] > lvl:
            stack.pop()
        if len(stack) > 1 and stack[-1][0] < lvl:
            parent_list = stack[-1][1]
            if parent_list:
                last = parent_list[-1]
                child = last['children'] or []
                last['children'] = child
                stack.append((lvl, child, last))
        node = new_node(it)
        stack[-1][1].append(node)

    def emit(nodes):
        if not nodes:
            return ''
        out = []
        i = 0
        while i < len(nodes):
            ordered = nodes[i]['ordered']
            j = i
            chunk = []
            while j < len(nodes) and nodes[j]['ordered'] == ordered:
                chunk.append(nodes[j])
                j += 1
            tag = 'ol' if ordered else 'ul'
            typ = ''
            if ordered:
                t = OL_TYPE.get(chunk[0]['fmt'])
                if t and t != '1':
                    typ = ' type="%s"' % t
            body = []
            for nd in chunk:
                inner = render_inline(nd['it']['el'], ctx)
                inner += emit(nd['children'] or [])
                body.append('<li>%s</li>' % inner)
            out.append('<%s%s>%s</%s>' % (tag, typ, ''.join(body), tag))
            i = j
        return ''.join(out)

    ctx.count['lists'] += 1
    return emit(root)


def render_block(b, ctx):
    t = b['t']
    if t == 'h':
        return None  # 标题在页面层处理
    if t == 'p':
        inner = render_inline(b['el'], ctx)
        if not inner.strip():
            return ''
        al = b.get('align')
        cls = ' class="%s"' % al if al in ('center', 'right', 'justify') else ''
        sp = b.get('style') or ''
        sa = ' style="%s"' % sp if sp else ''
        return '<p%s%s>%s</p>' % (cls, sa, inner)
    if t == 'hr':
        ctx.count['hr'] += 1
        return '<hr>'
    if t == 'list':
        return render_list(b['items'], ctx)
    if t == 'table':
        html = render_table(b['el'], ctx)
        if b.get('cont') and html:
            return '<p class="tcont">（续）</p>' + html
        return html
    return ''


def render_blocks_inner(blocks, ctx):
    out = []
    for b in blocks:
        if b['t'] == 'h':
            lvl = b['level']
            tag = min(max(int(lvl), 1), 6)   # HTML 只有 h1..h6
            out.append('<h%d>%s</h%d>' % (tag, render_inline(b['el'], ctx), tag))
        else:
            out.append(render_block(b, ctx))
    return ''.join(out)


# ---------------------------------------------------------------- 页面装配
CSS = """
:root{--fg:#1f2328;--muted:#656d76;--line:#d8dee4;--bg:#fff;--side:#f6f8fa;--link:#0969da}
*{box-sizing:border-box}
body{margin:0;font-family:"Microsoft YaHei","PingFang SC",-apple-system,"Segoe UI",sans-serif;
  color:#1f2328;background:#ffffff;line-height:1.75;font-size:15px}
a{color:#0969da;text-decoration:none}
a:hover{text-decoration:underline}
#side{position:fixed;top:0;left:0;width:300px;height:100%;overflow:auto;background:#f6f8fa;
  border-right:1px solid #d8dee4;padding:16px 12px 40px;font-size:13px}
#side .book{font-weight:700;font-size:15px;margin-bottom:12px;line-height:1.4}
#side ul{list-style:none;margin:0;padding-left:12px}
#side>ul{padding-left:0}
#side li{margin:2px 0}
#side a{display:block;padding:2px 6px;border-radius:4px;color:#24292f;overflow:hidden;
  text-overflow:ellipsis;white-space:nowrap}
#side a:hover{background:#eaeef2}
#side a.active{background:#ddf4ff;color:#0550ae;font-weight:600}
#main{margin-left:300px;padding:32px 48px 80px;max-width:1000px}
.tcont{color:#656d76;font-size:12px;margin:.2em 0 0}
body.noside #main{margin-left:0;padding:14px 22px;max-width:none}
h1,h2,h3,h4,h5,h6{line-height:1.35;margin:1.4em 0 .5em}
h1{font-size:1.9em;border-bottom:2px solid #d8dee4;padding-bottom:.3em}
h2{font-size:1.55em;border-bottom:1px solid #d8dee4;padding-bottom:.25em}
h3{font-size:1.3em}h4{font-size:1.15em}h5{font-size:1.05em}h6{font-size:1em;color:#656d76}
p{margin:.4em 0 .7em}
.center{text-align:center}.right{text-align:right}
hr{border:0;border-top:1.5px solid #a0a0a0;margin:1.2em 0}
ul,ol{margin:.4em 0 .8em;padding-left:1.8em}
li{margin:.15em 0}
ul{list-style:disc}ul ul{list-style:circle}ul ul ul{list-style:square}
.table-wrap{margin:1em 0;border:1px solid #d8dee4;border-radius:6px}
table.table{border-collapse:collapse;width:100%;max-width:100%;table-layout:auto;font-size:.92em}
table.table td,table.table th{border:1px solid #d8dee4;padding:5px 8px;vertical-align:top;word-wrap:break-word;overflow-wrap:break-word}
table.table th{background:#f0f3f6;font-weight:600;text-align:left}
table.table.box{background:#fbfcfd}
.callout{border:1px solid #d8dee4;border-left:4px solid #8fb3d9;background:#f7fafc;
  padding:8px 14px;margin:1em 0;border-radius:4px}
img.pic{max-width:100%;height:auto;margin:.6em 0;border:1px solid #eee;border-radius:4px}
.ole{color:#b35900;background:#fff4e5;padding:0 4px;border-radius:3px}
a.broken{color:#c62828;text-decoration:line-through}
.pager{margin-top:60px;padding-top:16px;overflow:hidden;text-align:center;
  border-top:1px solid #d8dee4;font-size:14px}
.crumb{color:#656d76;font-size:13px;margin-bottom:20px}
.crumb a{color:#656d76}
.cover h1{border:0}
.cover .meta{color:#656d76;margin-top:8px}
@media(max-width:820px){#side{display:none}#main{margin-left:0;padding:20px}}
"""


def level_ranks(headings):
    """把实际出现的标题级别映射成 1..N 的可见层级。

    Word 的标题若从「标题 2」起手，绝对级别是 2..6，按绝对级别过滤会少显示一层；
    按 rank 过滤才是用户直觉上的「显示前 N 层」。
    """
    levels = sorted({h['level'] for h in headings})
    return {lv: i + 1 for i, lv in enumerate(levels)}


def toc_entries(headings, depth):
    ranks = level_ranks(headings)
    out = []
    for h in headings:
        rank = ranks.get(h['level'], 1)
        if rank <= depth:
            item = dict(h)
            item['rank'] = rank
            out.append(item)
    return out


def render_sidebar(headings, depth, title, active_page, index_prefix=''):
    out = ['<div class="book">%s</div><ul>' % esc(title)]
    stack = [0]
    cur_open = False
    for h in toc_entries(headings, depth):
        lvl = h.get('rank', h['level'])
        href = '%s#%s' % (h['page_file'], h['anchor'])
        cls = ' class="active"' if h['page_no'] == active_page else ''
        while lvl > stack[-1]:
            out.append('<li><ul>')
            stack.append(stack[-1] + 1)
            cur_open = True
        while lvl < stack[-1]:
            out.append('</ul></li>')
            stack.pop()
        out.append('<li><a%s href="%s">%s</a></li>' % (cls, attr(href), esc(h['text'])))
    while len(stack) > 1:
        out.append('</ul></li>')
        stack.pop()
    out.append('</ul>')
    return '\n'.join(out)


def page_shell(title, body, sidebar, path_prefix=''):
    """头部/正文各占一行；默认不嵌侧栏目录（CHM 左侧已有目录树）。"""
    nav =('<nav id="side">\n%s\n</nav>\n' % sidebar) if (EMBED_SIDEBAR and sidebar) else ''
    cls = '' if nav else ' class="noside"'
    return ('<!DOCTYPE html>\n'
            '<html lang="zh-CN">\n<head>\n<meta charset="%s">\n<meta http-equiv="Content-Type" content="text/html; charset=%s">\n'
            '<meta name="viewport" content="width=device-width,initial-scale=1">\n'
            '<title>%s</title>\n<link rel="stylesheet" href="%sstyle.css">\n</head>\n'
            '<body%s>\n%s<main id="main">\n%s\n</main>\n'
            '</body>\n</html>\n'
            % (PAGE_ENCODING, PAGE_ENCODING, esc(title), path_prefix, cls, nav, body))


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    path = sys.argv[1]
    outdir = None
    split_level = 8
    toc_depth = 8
    max_chars = 1100
    min_chars = 300
    title_override = None
    args = sys.argv[2:]
    i = 0
    while i < len(args):
        a = args[i]
        if a in ('-o', '--out') and i + 1 < len(args):
            outdir = args[i + 1]; i += 2
        elif a == '--split-level' and i + 1 < len(args):
            split_level = int(args[i + 1]); i += 2
        elif a == '--toc-depth' and i + 1 < len(args):
            toc_depth = int(args[i + 1]); i += 2
        elif a == '--title' and i + 1 < len(args):
            title_override = args[i + 1]; i += 2
        elif a == '--max-chars' and i + 1 < len(args):
            max_chars = int(args[i + 1]); i += 2
        elif a == '--table-rows':
            global TABLE_MAX_ROWS
            try:
                TABLE_MAX_ROWS = max(5, int(args[i + 1]))
            except Exception:
                pass
            i += 2
        elif a == '--utf8-pages':
            global PAGE_ENCODING
            PAGE_ENCODING = 'utf-8'; i += 1
        elif a == '--with-sidebar':
            global EMBED_SIDEBAR
            EMBED_SIDEBAR = True; i += 1
        elif a == '--web-spacing':
            global KEEP_SPACING
            KEEP_SPACING = False; i += 1
        elif a == '--min-chars' and i + 1 < len(args):
            min_chars = int(args[i + 1]); i += 2
        else:
            i += 1
    if not outdir:
        outdir = os.path.join(os.path.dirname(os.path.abspath(path)), 'build', 'html')
    os.makedirs(outdir, exist_ok=True)

    doc = Document(path)
    ctx = Ctx(doc, path, outdir)
    blocks = parse_blocks(doc.element.body, doc)

    # ---------- pass 1: 标题编号 / 分页 / 书签映射 ----------
    counters = [0] * 10
    headings = []
    page_no = 0
    cur_page = None
    cur_anchor = None

    def new_page():
        nonlocal page_no
        page_no += 1
        return {'no': page_no, 'file': 's%03d.html' % page_no, 'blocks': [],
                'title': None, 'crumbs': []}

    pages = []
    for b in blocks:
        if b['t'] == 'h':
            lvl = b['level']
            counters[lvl] += 1
            for k in range(lvl + 1, 10):
                counters[k] = 0
            b['anchor'] = 'h-' + '-'.join(str(counters[k]) for k in range(1, lvl + 1))
            if lvl <= split_level or cur_page is None:
                cur_page = new_page()
                cur_page['title'] = b['text']
                cur_page['crumbs'] = [(h['level'], h['text']) for h in headings
                                      if h['level'] < lvl]
                pages.append(cur_page)
            b['page_no'] = cur_page['no']
            b['page_file'] = cur_page['file']
            cur_page['blocks'].append(b)
            cur_anchor = b['anchor']
            headings.append({'level': lvl, 'text': b['text'], 'anchor': b['anchor'],
                             'page_no': cur_page['no'], 'page_file': cur_page['file']})
            # 本段内的书签
            for bm in b['el'].findall('.//' + q('bookmarkStart')):
                nm = bm.get(q('name'))
                if nm:
                    ctx.bookmark_anchor[nm] = cur_anchor
        else:
            if b.get('pagebreak') and cur_page is not None and cur_page['blocks']:
                cur_page = new_page()
                cur_page['title'] = '续'
                cur_page['crumbs'] = []
                pages.append(cur_page)
            if cur_page is None:
                cur_page = new_page()
                cur_page['title'] = '前言'
                pages.append(cur_page)
            cur_page['blocks'].append(b)
            if 'el' in b:
                for bm in b['el'].findall('.//' + q('bookmarkStart')):
                    nm = bm.get(q('name'))
                    if nm and cur_anchor:
                        ctx.bookmark_anchor[nm] = cur_anchor

    # ---------- 自适应切页：超长页按下一级标题再切 ----------
    if max_chars:
        def chars_of(bl):
            return sum(block_chars(x) for x in bl)

        new_pages = []
        for pg in pages:
            stack = [pg]
            i = 0
            while i < len(stack):
                p = stack[i]
                if chars_of(p['blocks']) <= max_chars:
                    i += 1
                    continue
                hs = [b for b in p['blocks'] if b['t'] == 'h']
                if not hs:
                    i += 1
                    continue
                base = min(b['level'] for b in hs)
                deeper = [b['level'] for b in hs if b['level'] > base]
                if not deeper:
                    deeper = [base]   # 改走按段落容量切分
                cut = min(deeper)
                segs, cur = [], []
                for b in p['blocks']:
                    if b['t'] == 'h' and b['level'] <= cut and cur:
                        segs.append(cur)
                        cur = [b]
                    else:
                        cur.append(b)
                if cur:
                    segs.append(cur)
                if len(segs) <= 1:
                    # 已经没有更深的标题可切：按段落容量切（模拟 Word 的固定页高）
                    block_chunks, cur_chunk, acc = [], [], 0
                    for bb in p['blocks']:
                        c = block_chars(bb)
                        if cur_chunk and acc + c > max_chars and bb['t'] != 'h':
                            block_chunks.append(cur_chunk)
                            cur_chunk = [bb]
                            acc = c
                        else:
                            cur_chunk.append(bb)
                            acc += c
                    if cur_chunk:
                        block_chunks.append(cur_chunk)
                    if len(block_chunks) > 1:
                        parts = []
                        for k, seg in enumerate(block_chunks):
                            ttl = (p['title'] or '')
                            if k:
                                ttl = (ttl + '（续）') if ttl else '（续）'
                            parts.append({'no': 0, 'file': '', 'blocks': seg,
                                          'title': ttl,
                                          'crumbs': list(p.get('crumbs') or [])})
                        stack[i:i + 1] = parts
                        continue
                    i += 1
                    continue
                parts = []
                for s in segs:
                    fh = next((b for b in s if b['t'] == 'h'), None)
                    parts.append({'no': 0, 'file': '', 'blocks': s,
                                  'title': fh['text'] if fh else (p['title'] or ''),
                                  'crumbs': list(p.get('crumbs') or [])})
                stack[i:i + 1] = parts
            new_pages.extend(stack)
        pages = new_pages

    # 合并过短的页（只有小节标题、点进去一句话的"空页"）
    if min_chars and split_level < 8:   # 每个标题一页时不做小页合并
        def page_chars(pg):
            return sum(block_chars(b) for b in pg['blocks'])

        changed = True
        while changed:
            changed = False
            out = []
            i = 0
            while i < len(pages):
                pg = pages[i]
                tiny = page_chars(pg) < min_chars
                cover = bool(pg['blocks']) and pg['blocks'][0]['t'] == 'h' \
                    and pg['blocks'][0]['level'] <= 1
                if tiny and not cover and i + 1 < len(pages):
                    pages[i + 1]['blocks'] = pg['blocks'] + pages[i + 1]['blocks']
                    changed = True
                    i += 1
                    continue
                if tiny and not cover and out:
                    out[-1]['blocks'].extend(pg['blocks'])
                    changed = True
                    i += 1
                    continue
                out.append(pg)
                i += 1
            pages = out

    # 重新编号，建立 锚点 -> 页面 映射
    for i, pg in enumerate(pages, 1):
        pg['no'] = i
        pg['file'] = 's%03d.html' % i

    anchor_meta = {b['anchor']: (b['level'], b['text'])
                   for b in blocks if b['t'] == 'h'}
    for pg in pages:
        for b in pg['blocks']:
            if b['t'] == 'h':
                b['page_file'] = pg['file']
                b['page_no'] = pg['no']
                ctx.anchor_page[b['anchor']] = pg['file']
    for pg in pages:
        fh = next((b for b in pg['blocks'] if b['t'] == 'h'), None)
        if fh:
            segs = fh['anchor'].split('-')[1:]
            cr = []
            for k in range(1, len(segs)):
                anc = 'h-' + '-'.join(segs[:k])
                if anc in anchor_meta:
                    cr.append(anchor_meta[anc])
            pg['crumbs'] = cr
    for h in headings:
        h['page_file'] = ctx.anchor_page.get(h['anchor'], 'index.html')
        h['page_no'] = int(h['page_file'][1:4]) if h['page_file'].startswith('s') else -1

    # ---------- pass 2: 渲染 ----------
    book_title = title_override or (headings[0]['text'] if headings and headings[0]['level'] == 1
                                    else os.path.splitext(os.path.basename(path))[0])

    page_stats = []
    for idx, pg in enumerate(pages):
        body = []
        if pg['crumbs']:
            body.append('<div class="crumb">%s</div>' % ' / '.join(
                esc(t) for _, t in pg['crumbs']))
        for b in pg['blocks']:
            if b['t'] == 'h':
                lvl = b['level']
                tag = min(max(int(lvl), 1), 6)
                body.append('<h%d id="%s">%s</h%d>'
                            % (tag, b['anchor'], render_inline(b['el'], ctx), tag))
                ctx.count['headings'] += 1
            else:
                body.append(render_block(b, ctx))
        nav = ['<div class="pager">']
        if idx > 0:
            prev = pages[idx - 1]
            nav.append('<a href="%s">&larr; %s</a>' % (prev['file'], esc(prev['title'] or '')))
        else:
            nav.append('<a href="index.html">&larr; 目录</a>')
        if idx + 1 < len(pages):
            nxt = pages[idx + 1]
            nav.append('<a href="%s">%s &rarr;</a>' % (nxt['file'], esc(nxt['title'] or '')))
        nav.append('</div>')
        body.append(''.join(nav))

        sidebar = render_sidebar(headings, toc_depth, book_title, pg['no'])
        htm = page_shell('%s - %s' % (pg['title'] or pg['file'], book_title),
                         '\n'.join(body), sidebar)
        with open(os.path.join(outdir, pg['file']), 'w', encoding=PAGE_ENCODING, errors='xmlcharrefreplace') as f:
            f.write(htm)
        page_stats.append({'file': pg['file'], 'title': pg['title'],
                           'chars': render_text(pg), 'blocks': len(pg['blocks'])})

    # ---------- index ----------
    idx_body = ['<div class="cover">', '<h1>%s</h1>' % esc(book_title)]
    idx_body.append('<p class="meta">共 %d 页 · 标题 %d 个 · 表格 %d · 图片 %d · 字符 %d</p>'
                    % (len(pages), len(headings), ctx.count['tables'],
                       ctx.count['images'], sum(render_text(p) for p in pages)))
    idx_body.append('<h2>目录</h2>')
    idx_body.append('<ul class="idx-toc">')
    for h in toc_entries(headings, max(toc_depth, 6)):
        idx_body.append('<li class="l%d"><a href="%s#%s">%s</a></li>'
                        % (h['level'], h['page_file'], h['anchor'], esc(h['text'])))
    idx_body.append('</ul></div>')
    sidebar = render_sidebar(headings, toc_depth, book_title, -1)
    with open(os.path.join(outdir, 'index.html'), 'w', encoding=PAGE_ENCODING, errors='xmlcharrefreplace') as f:
        f.write(page_shell(book_title, ''.join(idx_body), sidebar))

    base = doc_baseline(doc)
    BASE_STYLE.update(base)
    base_css = []
    if base.get('font'): base_css.append('body{font-family:%s}' % base['font'])
    if base.get('size'): base_css.append('body{font-size:%gpt}' % base['size'])
    if base.get('line') and base['line'] >= 1.15: base_css.append('body{line-height:%.2f}' % max(1.15, min(2.2, base['line'])))
    if base.get('indent'): base_css.append('p{text-indent:%s}' % base['indent'])
    with open(os.path.join(outdir, 'style.css'), 'w', encoding='utf-8') as f:
        f.write(CSS + ('\n' + '\n'.join(base_css) if base_css else ''))

    # -------- 目录树（供 CHM 的 .hhc 使用） --------
    toc = [{'level': h['level'], 'text': h['text'],
            'file': h['page_file'], 'anchor': h['anchor']} for h in headings]
    with open(os.path.join(outdir, 'toc.json'), 'w', encoding='utf-8') as f:
        json.dump(toc, f, ensure_ascii=False, indent=2)

    # ---------- report ----------
    all_media = set()
    try:
        with zipfile.ZipFile(path) as z:
            for n in z.namelist():
                if n.startswith('word/media/'):
                    all_media.add(os.path.basename(n))
    except Exception:
        pass
    report = {
        'source': os.path.basename(path),
        'outdir': outdir,
        'split_level': split_level,
        'toc_depth': toc_depth,
        'pages': len(pages),
        'headings': len(headings),
        'counts': dict(ctx.count),
        'unresolved_bookmarks': sorted(set(ctx.unresolved)),
        'media_referenced': sorted(ctx.media_used),
        'media_unused': sorted(all_media - ctx.media_used),
        'page_stats': page_stats,
    }
    with open(os.path.join(outdir, 'report.json'), 'w', encoding='utf-8') as f:
        json.dump(report, f, ensure_ascii=False, indent=2)

    print('=' * 70)
    print('源文件 : %s' % os.path.basename(path))
    print('输出   : %s' % outdir)
    print('切页级别: L%d    目录深度: L%d' % (split_level, toc_depth))
    print('-' * 70)
    print('页面 %d  · 标题 %d  · 表格 %d  · 图片 %d  · 列表 %d  · 横线 %d  · 提示框 %d'
          % (len(pages), len(headings), ctx.count['tables'], ctx.count['images'],
             ctx.count['lists'], ctx.count['hr'], ctx.count['callout']))
    print('内部链接 %d（未解析 %d）  · 外链 %d  · 内嵌对象 %d'
          % (ctx.count['link_in'], ctx.count['link_broken'], ctx.count['link_ext'],
             ctx.count['ole']))
    if ctx.unresolved:
        print('未解析书签: %s' % sorted(set(ctx.unresolved)))
    unused = sorted(all_media - ctx.media_used)
    if unused:
        print('未被引用的媒体: %s' % unused)
    print('-' * 70)
    print('前 8 页:')
    for ps in page_stats[:8]:
        print('  %-12s %6d 字  %s' % (ps['file'], ps['chars'], (ps['title'] or '')[:40]))
    print('...')
    return 0


def block_chars(b):
    t = b['t']
    if t == 'h':
        return len(b.get('text') or '')
    if t == 'p':
        return len(para_text(b['el']))
    if t == 'hr':
        return 0
    if t == 'list':
        return sum(len(para_text(i['el'])) for i in b['items'])
    if t == 'table':
        return len(''.join(x.text or '' for x in b['el'].iter(q('t'))))
    return 0


def render_text(pg):
    return sum(block_chars(b) for b in pg['blocks'])


if __name__ == '__main__':
    sys.exit(main())
