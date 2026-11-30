#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""构建后校验：把生成的 CHM 解包，与工作区逐文件比对（存在性 + SHA-256）。

用法:
  python verify_chm.py <工作区> <book.chm> [-o report.json] [--7z 7z.exe]

退出码：0 = 全部一致；1 = 有差异；2 = 参数/环境问题。
"""
import sys, os, json, hashlib, subprocess, tempfile, shutil

INTERNAL_PREFIXES = ('#', '$', '::')
PROJECT_FILES = {'book.hhp', 'book.chm'}


def find_7z(explicit=None):
    here = os.path.dirname(os.path.abspath(__file__))
    for cand in (explicit,
                 os.path.join(here, '7z.exe'),
                 os.path.join(os.path.dirname(here), '7z.exe')):
        if cand and os.path.isfile(cand):
            return os.path.abspath(cand)
    return shutil.which('7z') or shutil.which('7z.exe')


def sha256(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()


def expected_files(src):
    out = []
    for dp, _, names in os.walk(src):
        for n in names:
            full = os.path.join(dp, n)
            rel = os.path.relpath(full, src).replace('\\', '/')
            base = n.lower()
            if rel.split('/')[0].startswith(INTERNAL_PREFIXES):
                continue
            if base in PROJECT_FILES:
                continue
            if base.startswith('_print') or base.startswith('_preview'):
                continue
            if base.endswith(('.json', '.log', '.hhp', '.chm')):
                continue
            if base.endswith('.hhc') and base != 'book.hhc':
                continue
            out.append(rel)
    return sorted(out)


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    args = sys.argv[1:]
    if len(args) < 2:
        print(__doc__)
        return 2

    src = args[0]
    chm = args[1]
    out_json = None
    seven = None
    if '-o' in args:
        out_json = args[args.index('-o') + 1]
    if '--7z' in args:
        seven = args[args.index('--7z') + 1]

    if not os.path.isdir(src):
        print('工作区不存在：%s' % src)
        return 2
    if not os.path.isfile(chm):
        print('CHM 不存在：%s' % chm)
        return 2

    exe = find_7z(seven)
    if not exe:
        print('找不到 7z.exe')
        return 2

    tmp = tempfile.mkdtemp(prefix='chmverify_')
    try:
        p = subprocess.run([exe, 'x', chm, '-o' + tmp, '-y'],
                           capture_output=True, text=True)
        if p.returncode != 0:
            print('解包失败：%s' % (p.stderr or p.stdout)[-400:])
            return 2

        extracted = {}
        for dp, _, names in os.walk(tmp):
            for n in names:
                full = os.path.join(dp, n)
                rel = os.path.relpath(full, tmp).replace('\\', '/')
                if rel.split('/')[0].startswith(INTERNAL_PREFIXES):
                    continue
                if rel.lower().endswith('.chm'):
                    continue
                extracted[rel] = full

        expected = expected_files(src)
        missing, mismatch, matched = [], [], 0
        for rel in expected:
            local = os.path.join(src, rel.replace('/', os.sep))
            if rel not in extracted:
                missing.append(rel)
                continue
            if sha256(local) != sha256(extracted[rel]):
                mismatch.append(rel)
            else:
                matched += 1

        extra = sorted(set(extracted) - set(expected))
        ok = not missing and not mismatch

        report = {
            'ok': ok,
            'chm': os.path.abspath(chm),
            'chm_bytes': os.path.getsize(chm),
            'workspace': os.path.abspath(src),
            'expected': len(expected),
            'in_chm': len(extracted),
            'matched': matched,
            'missing': missing,
            'mismatch': mismatch,
            'extra': extra[:50],
            'toc_entries': count_hhc_entries(os.path.join(src, 'book.hhc')),
            'index_entries': count_hhk_entries(os.path.join(src, 'k.hhk')),
        }
        if out_json:
            with open(out_json, 'w', encoding='utf-8') as f:
                json.dump(report, f, ensure_ascii=False, indent=2)

        print('工作区文件 %d，CHM 内 %d，一致 %d' % (len(expected), len(extracted), matched))
        print('目录条目 %d，索引条目 %d' % (report['toc_entries'], report['index_entries']))
        if ok:
            print('校验通过')
            return 0

        if missing:
            print('缺失 %d 个：%s' % (len(missing), ', '.join(missing[:10])))
        if mismatch:
            print('内容不一致 %d 个：%s' % (len(mismatch), ', '.join(mismatch[:10])))
        return 1
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def count_entries(path):
    """数 sitemap 里非空的 Name 条目（.hhc / .hhk 通用）"""
    if not os.path.isfile(path):
        return 0
    import re
    raw = open(path, 'rb').read()
    n = 0
    for m in re.finditer(rb'name\s*=\s*["\']Name["\'][^>]*value\s*=\s*["\']([^"\']*)["\']',
                         raw, re.I):
        if m.group(1).strip():
            n += 1
    return n


def count_hhc_entries(path):
    return count_entries(path)


def count_hhk_entries(path):
    return count_entries(path)


if __name__ == '__main__':
    sys.exit(main())
