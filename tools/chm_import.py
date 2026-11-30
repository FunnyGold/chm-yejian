#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""CHM 导入器：把现成 .chm 解包成可编辑的工作区。

用法:
  python chm_import.py <book.chm> -o <工作区目录> [--7z <7z.exe 路径>] [--force]

做的事：
  1. 用 7-Zip 解包（CHM 内容多为 LZX 压缩，借用 7-Zip 的成熟解码器）
  2. 解析 CHM 里的 /#SYSTEM，取出标题、默认页、目录/索引文件名
  3. 写 import.json，供 make_hhp.py 重新打包时使用
"""
import sys, os, json, re, struct, subprocess, datetime

SYSTEM_CODES = {0: 'toc', 1: 'index', 2: 'default', 3: 'title', 4: 'flags'}


def find_7z(explicit=None):
    here = os.path.dirname(os.path.abspath(__file__))
    cands = [explicit,
             os.path.join(here, '7z.exe'),
             os.path.join(here, '7za.exe'),
             r'C:\Program Files\7-Zip\7z.exe',
             r'C:\Program Files (x86)\7-Zip\7z.exe']
    for d in (os.environ.get('PATH') or '').split(os.pathsep):
        if d.strip():
            cands.append(os.path.join(d.strip(), '7z.exe'))
    for c in cands:
        if c and os.path.isfile(c):
            return c
    return None


def decode_str(raw):
    if not raw:
        return ''
    raw = raw.rstrip(b'\x00')
    for enc in ('utf-8', 'gbk', 'latin-1'):
        try:
            return raw.decode(enc)
        except Exception:
            continue
    return raw.decode('latin-1', 'replace')


def parse_system(blob):
    """#SYSTEM：u32 版本 + (u16 code, u16 len, data) 记录"""
    out = {}
    if len(blob) < 4:
        return out
    p = 4
    while p + 4 <= len(blob):
        code, ln = struct.unpack_from('<HH', blob, p)
        p += 4
        if p + ln > len(blob):
            break
        data = blob[p:p + ln]
        p += ln
        key = SYSTEM_CODES.get(code)
        if key and key not in out:
            out[key] = data
    return out


# ---------------- 二进制目录（#TOCIDX） ----------------
TOC_ENTRY_HAS_CHILDREN = 4
TOC_ENTRY_HAS_LOCAL = 8


def _cstr(blob, off):
    if off is None or off >= len(blob):
        return ''
    end = blob.find(b'\x00', off)
    if end < 0:
        end = len(blob)
    return decode_str(blob[off:end])


def parse_tocidx(tocidx, topics, strings, urltbl, urlstr):
    """解析 /#TOCIDX，返回 [{level,text,file,anchor}]；结构见 FPC chmreader.GetTOCSitemap"""
    if len(tocidx) < 16:
        return []

    def lookup_topic(tid):
        pos = tid * 16
        if pos + 16 > len(topics):
            return '', ''
        title_off, url_off = struct.unpack_from('<II', topics, pos + 4)
        title = '' if title_off == 0xFFFFFFFF else _cstr(strings, title_off)
        url = ''
        if url_off + 12 <= len(urltbl):
            urlstr_off = struct.unpack_from('<I', urltbl, url_off + 8)[0]
            if urlstr_off + 8 < len(urlstr):
                url = _cstr(urlstr, urlstr_off + 8)
        return title, url

    out = []
    entry_info_off, _entries_off, _entry_count, _topics_off = struct.unpack_from(
        '<IIII', tocidx, 0)
    if entry_info_off == 0 or entry_info_off >= len(tocidx):
        return []

    seen = set()
    max_items = max(64, len(tocidx) // 16)

    def walk(offset, level):
        """返回下一个兄弟节点偏移"""
        p = offset + 4
        if p + 16 > len(tocidx) or offset in seen:
            return 0
        seen.add(offset)
        props = struct.unpack_from('<I', tocidx, p)[0]
        index = struct.unpack_from('<I', tocidx, p + 4)[0]
        nxt = struct.unpack_from('<I', tocidx, p + 12)[0]
        child = 0
        if props & TOC_ENTRY_HAS_CHILDREN and p + 20 <= len(tocidx):
            child = struct.unpack_from('<I', tocidx, p + 16)[0]

        if props & TOC_ENTRY_HAS_LOCAL:
            title, url = lookup_topic(index)
        else:
            title, url = _cstr(strings, index), ''

        local, anchor = url, ''
        if '#' in local:
            local, anchor = local.split('#', 1)

        out.append({'level': level, 'text': title or local or '(无标题)',
                    'file': local.lstrip('/'), 'anchor': anchor})

        c = child
        guard = 0
        while c and guard < max_items:
            c = walk(c, level + 1)
            guard += 1
        return nxt

    n = entry_info_off
    guard = 0
    while n and guard < max_items:
        n = walk(n, 1)
        guard += 1
    return out



def decode_text(raw):
    for enc in ('utf-8-sig', 'utf-8', 'gbk', 'utf-16'):
        try:
            return raw.decode(enc)
        except Exception:
            continue
    return raw.decode('gbk', 'replace')


def parse_hhk(path):
    """解析 .hhk 的 sitemap，返回 [{keyword, file, anchor}]"""
    text = decode_text(open(path, 'rb').read())
    items, pending = [], None
    for m in re.finditer(r'<param\s+name\s*=\s*["\'](Name|Local)["\']\s*'
                         r'value\s*=\s*["\']([^"\']*)["\']', text, re.I):
        kind, value = m.group(1).lower(), m.group(2)
        if kind == 'name':
            if not value.strip():
                pending = None
                continue
            pending = {'keyword': value, 'file': '', 'anchor': ''}
            items.append(pending)
        elif pending is not None:
            cut = value.find('#')
            pending['file'] = (value[:cut] if cut >= 0 else value).lstrip('/')
            pending['anchor'] = value[cut + 1:] if cut >= 0 else ''
            pending = None
    return [i for i in items if i['file']]


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    chm = sys.argv[1]
    args = sys.argv[2:]
    outdir = None
    exe7z = None
    force = '--force' in args
    prefer_tocidx = '--prefer-tocidx' in args
    for flag, key in (('-o', 'outdir'), ('--out', 'outdir'), ('--7z', '7z')):
        if flag in args:
            i = args.index(flag)
            val = args[i + 1]
            del args[i:i + 2]
            if key == 'outdir':
                outdir = val
            else:
                exe7z = val

    if not os.path.isfile(chm):
        print('文件不存在: %s' % chm)
        return 1
    outdir = outdir or os.path.splitext(os.path.basename(chm))[0] + '_work'
    if os.path.isdir(outdir) and os.listdir(outdir) and not force:
        print('工作区非空，加 --force 覆盖: %s' % outdir)
        return 1
    os.makedirs(outdir, exist_ok=True)

    seven = find_7z(exe7z)
    if not seven:
        print('找不到 7z.exe（可用 --7z 指定）。CHM 内容是 LZX 压缩，需要它解码。')
        return 1
    print('解包工具: %s' % seven)

    p = subprocess.run([seven, 'x', os.path.abspath(chm), '-o' + os.path.abspath(outdir), '-y'],
                       capture_output=True, text=True, encoding='utf-8', errors='replace')
    if p.returncode != 0:
        print('解包失败 (%d):\n%s' % (p.returncode, (p.stderr or p.stdout or '')[-800:]))
        return 1

    files = []
    for dp, _, names in os.walk(outdir):
        for n in names:
            rel = os.path.relpath(os.path.join(dp, n), outdir).replace('\\', '/')
            files.append(rel)
    files.sort()

    meta = {}
    sys_path = os.path.join(outdir, '#SYSTEM')
    if os.path.isfile(sys_path):
        with open(sys_path, 'rb') as f:
            meta = parse_system(f.read())

    title = decode_str(meta.get('title')) or os.path.splitext(os.path.basename(chm))[0]
    default = decode_str(meta.get('default')).lstrip('/')
    toc = decode_str(meta.get('toc')).lstrip('/')
    index = decode_str(meta.get('index')).lstrip('/')

    def pick(candidate, exts):
        if candidate and candidate in files:
            return candidate
        for f in files:
            if f.lower().endswith(exts):
                return f
        return None

    toc = pick(toc, ('.hhc',))
    index = pick(index, ('.hhk',))
    # 有多个 .hhk 时优先用有内容的那个（有些 CHM 会带一个 0 字节的占位文件）
    if index:
        cands = [f for f in files if f.lower().endswith('.hhk')]
        nonempty = [f for f in cands if os.path.getsize(os.path.join(outdir, f)) > 0]
        if index not in nonempty and nonempty:
            index = nonempty[0]

    # 没有 .hhc（或强制）时，尝试从二进制目录 /#TOCIDX 还原树状目录
    toc_source, toc_entries = (None, 0)
    if toc and not prefer_tocidx:
        toc_source = 'hhc'
    else:
        def _load(name):
            p = os.path.join(outdir, name)
            return open(p, 'rb').read() if os.path.isfile(p) else b''

        if _load('#TOCIDX'):
            items = parse_tocidx(_load('#TOCIDX'), _load('#TOPICS'),
                                 _load('#STRINGS'), _load('#URLTBL'), _load('#URLSTR'))
            if items:
                with open(os.path.join(outdir, 'toc.json'), 'w', encoding='utf-8') as f:
                    json.dump(items, f, ensure_ascii=False, indent=2)
                toc_source, toc_entries = 'tocidx', len(items)
                toc = None          # 改用生成目录，不再复制原 .hhc
                print('二进制目录: 还原 %d 项，最深 %d 层'
                      % (len(items), max(i['level'] for i in items)))
            elif toc:
                toc_source = 'hhc'  # 解析失败则回退到 .hhc

    if (not default or default not in files
            or not default.lower().endswith(('.html', '.htm'))):
        html_files = [f for f in files if f.lower().endswith(('.html', '.htm'))]
        if 'index.html' in files:
            default = 'index.html'
        elif html_files:
            default = html_files[0]

    # ---- 关键字索引：把 .hhk 解析成 index.json（CHM 的「索引」页签来源）----
    index_entries = 0
    if index:
        p = os.path.join(outdir, index)
        if os.path.isfile(p) and os.path.getsize(p) > 0:
            items = parse_hhk(p)
            if items:
                with open(os.path.join(outdir, 'index.json'), 'w', encoding='utf-8') as f:
                    json.dump(items, f, ensure_ascii=False, indent=2)
                index_entries = len(items)
                print('关键字索引: 还原 %d 条（%s）' % (len(items), index))
        else:
            print('关键字索引: %s 为空，CHM 里没有可还原的索引条目' % index)

    info = {
        'source': os.path.abspath(chm),
        'workspace': os.path.abspath(outdir),
        'title': title,
        'default_topic': default,
        'toc_file': toc,
        'toc_source': toc_source,
        'toc_entries': toc_entries,
        'index_file': index,
        'index_entries': index_entries,
        'file_count': len(files),
        'files': files,
        'imported_at': datetime.datetime.now().isoformat(timespec='seconds'),
    }
    with open(os.path.join(outdir, 'import.json'), 'w', encoding='utf-8') as f:
        json.dump(info, f, ensure_ascii=False, indent=2)

    print('工作区: %s' % outdir)
    print('  标题    : %s' % title)
    print('  默认页  : %s' % (default or '(未找到)'))
    print('  目录文件: %s' % (toc or '(无 .hhc，将按页面标题生成)'))
    print('  文件数  : %d' % len(files))
    return 0


if __name__ == '__main__':
    sys.exit(main())
