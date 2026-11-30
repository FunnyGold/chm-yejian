#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 HTML 工作区打包成 CHM 工程（.hhp + .hhc），并可调用 chmcmd 编译。

支持两种工作区：
  · 从 docx 转换来的（含 toc.json，按标题树建目录）
  · 用 chm_import.py 导入的（含 import.json，沿用原 CHM 的 .hhc 或按页面标题生成）

用法:
  python make_hhp.py <工作区> [--compile] [--title 书名]
                     [--chmcmd <chmcmd.exe>] [--toc-depth 8]
"""
import sys, os, json, re, shutil, subprocess

DEFAULT_CHMCMD = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'chmcmd.exe')
INTERNAL_PREFIXES = ('#', '$')          # CHM 内部对象，不能当普通文件打包
PROJECT_FILES = ('book.hhp', 'book.hhc', 'book.chm')


def find_chmcmd(explicit=None):
    here = os.path.dirname(os.path.abspath(__file__))
    cands = [explicit,
             os.path.join(here, 'chmcmd.exe'),
             os.path.join(here, 'fpc', 'install', 'bin', 'i386-win32', 'chmcmd.exe'),
             r'C:\FPC\3.2.2\bin\i386-win32\chmcmd.exe']
    for c in cands:
        if c and os.path.isfile(c):
            return c
    return None


def esc_attr(s):
    return (s or '').replace('"', '&quot;').replace('<', '&lt;').replace('>', '&gt;')


def build_tree(toc):
    root = []
    stack = [(0, root)]
    for item in toc:
        lvl = max(1, int(item.get('level') or 1))
        while len(stack) > 1 and stack[-1][0] >= lvl:
            stack.pop()
        node = {'item': item, 'children': []}
        stack[-1][1].append(node)
        stack.append((lvl, node['children']))
    return root


def render_tree(nodes):
    if not nodes:
        return ''
    out = ['<UL>']
    for n in nodes:
        it = n['item']
        loc = it['file'] + (('#' + it['anchor']) if it.get('anchor') else '')
        out.append('<LI><OBJECT type="text/sitemap">')
        out.append('<param name="Name" value="%s">' % esc_attr(it['text']))
        out.append('<param name="Local" value="%s">' % esc_attr(loc))
        out.append('</OBJECT>')
        out.append(render_tree(n['children']))
        out.append('</LI>')
    out.append('</UL>')
    return ''.join(out)


def page_title(path, fallback):
    """从 HTML 里取 <title> 或第一个 <h1>"""
    try:
        with open(path, encoding='utf-8', errors='replace') as f:
            head = f.read(8000)
    except Exception:
        return fallback
    for pat in (r'<title[^>]*>(.*?)</title>', r'<h1[^>]*>(.*?)</h1>'):
        m = re.search(pat, head, re.S | re.I)
        if m:
            t = re.sub(r'<[^>]+>', '', m.group(1)).strip()
            if t:
                return t
    return fallback


def flat_toc(src, files):
    items = []
    for f in files:
        if not f.lower().endswith(('.html', '.htm')) or f.lower() == 'index.html':
            continue
        items.append({'level': 1, 'text': page_title(os.path.join(src, f), f),
                      'file': f, 'anchor': ''})
    return items


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    src = sys.argv[1]
    args = sys.argv[2:]
    use_fts = '--fts' in args
    title = None
    chmcmd = DEFAULT_CHMCMD
    do_compile = '--compile' in args
    toc_depth = 8

    for flag, key in (('-o', 'outdir'), ('--title', 'title'),
                      ('--chmcmd', 'chmcmd'), ('--toc-depth', 'toc_depth')):
        if flag in args:
            i = args.index(flag)
            val = args[i + 1]
            del args[i:i + 2]
            if key == 'outdir':
                pass  # 兼容旧参数，工作区即输出目录
            elif key == 'title':
                title = val
            elif key == 'chmcmd':
                chmcmd = val
            else:
                toc_depth = int(val)

    # ---- 读取工程描述（toc.json 或 import.json）----
    imported, toc = None, []
    imp_path = os.path.join(src, 'import.json')
    if os.path.isfile(imp_path):
        with open(imp_path, encoding='utf-8') as f:
            imported = json.load(f)
    toc_path = os.path.join(src, 'toc.json')
    if os.path.isfile(toc_path):
        with open(toc_path, encoding='utf-8') as f:
            toc = json.load(f)

    # ---- 收集文件 ----
    files = []
    for dirpath, _, names in os.walk(src):
        for n in sorted(names):
            rel = os.path.relpath(os.path.join(dirpath, n), src).replace('\\', '/')
            low = rel.lower()
            if low.endswith(('.chm', '.hhp', '.json', '.log')):
                continue
            if os.path.basename(rel).lower() in PROJECT_FILES:
                continue
            if rel.split('/')[0].startswith(INTERNAL_PREFIXES):
                continue
            base = os.path.basename(rel).lower()
            if base.startswith('_print') or base.startswith('_preview'):
                continue  # 导出 PDF 的临时页 / 预览临时副本，不能打进 CHM
            if rel.lower().endswith('.hhc'):
                continue  # 原 .hhc 会被复制成 book.hhc，避免重复
            files.append(rel)

    # ---- 标题 ----
    if title is None and imported:
        title = imported.get('title')
    if title is None:
        title = os.path.splitext(os.path.basename(os.path.abspath(src)))[0]
        idx = os.path.join(src, 'index.html')
        if os.path.isfile(idx):
            t = page_title(idx, '')
            if t:
                title = t

    # ---- 默认页 ----
    default_topic = None
    if imported:
        d = (imported.get('default_topic') or '').lstrip('/')
        if d and os.path.isfile(os.path.join(src, d)):
            default_topic = d
    if not default_topic:
        default_topic = 'index.html' if 'index.html' in files else (files[0] if files else '')

    # ---- 文档属性（docprops.json 可覆盖书名/窗口标题/默认页/初始大小）----
    caption = title
    win_w, win_h = 960, 720
    props_path = os.path.join(src, 'docprops.json')
    if os.path.isfile(props_path):
        try:
            with open(props_path, encoding='utf-8') as f:
                props = json.load(f)
        except Exception:
            props = {}
        if (props.get('title') or '').strip():
            title = props['title'].strip()
        if (props.get('caption') or '').strip():
            caption = props['caption'].strip()
        d = (props.get('default_topic') or '').lstrip('/')
        if d and os.path.isfile(os.path.join(src, d)):
            default_topic = d
        try:
            win_w = int(props.get('width') or win_w)
            win_h = int(props.get('height') or win_h)
        except Exception:
            pass

    # ---- 目录树 ----
    os.makedirs(src, exist_ok=True)
    hhc_path = os.path.join(src, 'book.hhc')
    copied = None
    if imported and imported.get('toc_file'):
        cand = os.path.join(src, imported['toc_file'].lstrip('/'))
        if os.path.isfile(cand):
            copied = cand
    if copied:
        if os.path.abspath(copied) != os.path.abspath(hhc_path):
            shutil.copyfile(copied, hhc_path)
    else:
        if not toc:
            toc = flat_toc(src, files)
        body = render_tree(build_tree([t for t in toc if t['level'] <= toc_depth]))
        hhc = ('<!DOCTYPE HTML PUBLIC "-//IETF//DTD HTML//EN">\r\n<HTML><HEAD>'
               '<meta name="GENERATOR" content="Microsoft HTML Help Workshop 4.1">'
               '</HEAD><BODY>\r\n' + body + '\r\n</BODY></HTML>\r\n')
        with open(hhc_path, 'w', encoding='gbk', errors='replace', newline='') as f:
            f.write(hhc)

    # ---- 关键字索引（index.json → k.hhk）----
    idx_json = os.path.join(src, 'index.json')
    index_items = []
    if os.path.isfile(idx_json):
        try:
            with open(idx_json, encoding='utf-8') as f:
                index_items = [it for it in json.load(f)
                               if (it.get('keyword') or '').strip()]
        except Exception as e:
            print('警告：index.json 解析失败（%s），本次不生成索引' % e)
            index_items = []

    hhk_name = None
    if index_items:
        hhk_name = 'k.hhk'
        index_items.sort(key=lambda it: (it.get('keyword') or '').lower())
        rows = []
        for it in index_items:
            target = (it.get('file') or '').strip()
            anchor = (it.get('anchor') or '').strip()
            local = target + (('#' + anchor) if anchor else '')
            rows.append('<LI><OBJECT type="text/sitemap">'
                        '<param name="Name" value="%s">'
                        '<param name="Local" value="%s">'
                        '</OBJECT>' % (esc_attr(it['keyword']), esc_attr(local)))
        body = '<UL>\r\n' + '\r\n'.join(rows) + '\r\n</UL>'
        hhk = ('<!DOCTYPE HTML PUBLIC "-//IETF//DTD HTML//EN">\r\n<HTML><HEAD>'
               '<meta name="GENERATOR" content="Microsoft HTML Help Workshop 4.1">'
               '</HEAD><BODY>\r\n' + body + '\r\n</BODY></HTML>\r\n')
        with open(os.path.join(src, hhk_name), 'w', encoding='gbk',
                  errors='replace', newline='') as f:
            f.write(hhk)
        print('  索引条目: %d（%s）' % (len(index_items), hhk_name))

    # ---- .hhp ----
    if 'book.hhc' not in files:
        files.append('book.hhc')
    if hhk_name and hhk_name not in files:
        files.append(hhk_name)

    opts = ['[OPTIONS]',
            'Compatibility=1.1 or later',
            'Language=0x804 Chinese (PRC)',
            'Compiled file=book.chm',
            'Contents file=book.hhc']
    if hhk_name:
        opts += ['Index file=%s' % hhk_name, 'Binary Index=Yes']
    opts += ['Default topic=%s' % default_topic,
             'Default Window=Main',
             'Display compile progress=No',
             'Full-text search=%s' % ('Yes' if use_fts else 'No'),
             'Title=%s' % title,
             '',
             '[WINDOWS]',
             'Main="%s","book.hhc",,"%s","%s",,,,,0x23520,,0x384e,'
             '[80,60,%d,%d],,,,,,,0' % (caption, default_topic, default_topic,
                                       80 + win_w, 60 + win_h),
             '',
             '[FILES]']
    lines = opts
    lines += files
    hhp_path = os.path.join(src, 'book.hhp')
    with open(hhp_path, 'w', encoding='gbk', errors='replace', newline='') as f:
        f.write('\r\n'.join(lines) + '\r\n')

    mode = '导入工作区' if imported else '转换工作区'
    print('工程文件: %s' % hhp_path)
    print('  %s，目录%s，文件 %d 个，标题 %r'
          % (mode, '沿用原 .hhc' if copied else '按标题生成/由 toc.json 生成',
             len(files), title))

    if not do_compile:
        return 0
    chmcmd = find_chmcmd(chmcmd)
    if not chmcmd:
        print('找不到 chmcmd（可用 --chmcmd 指定）')
        return 1
    cwd = os.getcwd()
    try:
        os.chdir(src)
        p = subprocess.run([chmcmd, 'book.hhp'], capture_output=True, text=True,
                           encoding='utf-8', errors='replace')
        if p.returncode != 0:
            print('chmcmd 失败 (%d): %s' % (p.returncode, (p.stderr or '')[-500:]))
            return p.returncode
        out = (p.stdout or '').strip()
        if out:
            print('chmcmd: %s' % out.splitlines()[-1])
    finally:
        os.chdir(cwd)
    chm = os.path.join(src, 'book.chm')
    if os.path.isfile(chm):
        print('产出: %s (%d 字节)' % (chm, os.path.getsize(chm)))
        return 0
    print('没有生成 book.chm')
    return 1


if __name__ == '__main__':
    sys.exit(main())
