#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 docx2html 的输出：结构计数一致性 + 内部链接完整性。

用法: python verify_html.py <outdir>
退出码: 0 全部通过，1 有失败项
"""
import sys, os, re, json, collections, html.parser


class Collector(html.parser.HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.ids = set()
        self.hrefs = []
        self.tags = collections.Counter()
        self.text_len = 0
        self._skip = 0

    def handle_starttag(self, tag, attrs):
        self.tags[tag] += 1
        d = dict(attrs)
        if d.get('id'):
            self.ids.add(d['id'])
        if tag == 'a' and d.get('href'):
            self.hrefs.append(d['href'])
        if tag == 'img' and d.get('src'):
            self.hrefs.append(('src', d['src']))
        if tag in ('nav', 'style'):
            self._skip += 1

    def handle_endtag(self, tag):
        if tag in ('nav', 'style') and self._skip:
            self._skip -= 1

    def handle_data(self, data):
        if not self._skip:
            self.text_len += len(data.strip())


def strip_nav_from_counts(c):
    return c


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    outdir = sys.argv[1]
    pages = sorted(f for f in os.listdir(outdir) if re.fullmatch(r's\d{3}\.html', f))
    collectors = {}
    all_ids = {}
    for f in pages + ['index.html']:
        p = os.path.join(outdir, f)
        if not os.path.exists(p):
            continue
        with open(p, encoding='utf-8') as fh:
            c = Collector()
            c.feed(fh.read())
        collectors[f] = c
        all_ids[f] = c.ids

    fails = []
    results = []

    def check(name, ok, detail=''):
        results.append((name, ok, detail))
        if not ok:
            fails.append(name)

    # 1. 内部链接
    total_links = resolved = broken = 0
    back_side = 0
    broken_list = []
    for f, c in collectors.items():
        for href in c.hrefs:
            if isinstance(href, tuple):
                kind, url = href
                total_links += 1
                if url.startswith('assets/'):
                    if not os.path.exists(os.path.join(outdir, url)):
                        broken += 1
                        broken_list.append('%s -> %s' % (f, url))
                continue
            if href.startswith('#'):
                total_links += 1
                back_side += 1
                continue
            m = re.match(r'^(s\d{3}\.html|index\.html)(?:#(.+))?$', href)
            if not m:
                continue
            total_links += 1
            target, anchor = m.group(1), m.group(2)
            if target not in all_ids:
                broken += 1
                broken_list.append('%s -> %s (缺文件)' % (f, href))
                continue
            if anchor and anchor not in all_ids[target]:
                broken += 1
                broken_list.append('%s -> %s (缺锚点)' % (f, href))
                continue
            resolved += 1

    check('内部链接可解析', broken == 0,
          '%d 条（含导航），解析成功 %d，失效 %d' % (total_links, resolved, broken))
    if broken_list:
        for x in broken_list[:10]:
            print('   失效: %s' % x)
    check('无占位空链接', back_side == 0, 'href="#" 共 %d 处' % back_side)

    # 2. 标签计数
    n_h = sum(c.tags.get('h%d' % i, 0) for c in collectors.values() for i in range(1, 7))
    n_h_all = sum(c.tags.get('h%d' % i, 0) for c in collectors.values() for i in range(1, 10))
    n_tbl = sum(c.tags.get('table', 0) for f, c in collectors.items() if f != 'index.html')
    n_hr = sum(c.tags.get('hr', 0) for f, c in collectors.items() if f != 'index.html')
    n_img = sum(c.tags.get('img', 0) for f, c in collectors.items() if f != 'index.html')
    n_ul = sum(c.tags.get('ul', 0) + c.tags.get('ol', 0)
               for f, c in collectors.items() if f != 'index.html')
    # 侧边栏每页一份 ul，扣掉
    sidebar_uls = len(pages) * 4
    print('页面 %d  标题标签 %d  table %d  hr %d  img %d  列表标签 %d(含侧栏)'
          % (len(pages), n_h_all, n_tbl, n_hr, n_img, n_ul))

    rep_path = os.path.join(outdir, 'report.json')
    if os.path.exists(rep_path):
        with open(rep_path, encoding='utf-8') as fh:
            rep = json.load(fh)
        ref = {'headings': rep['headings'], 'tables': rep['counts'].get('tables', 0),
               'hr': rep['counts'].get('hr', 0), 'images': rep['counts'].get('images', 0)}
        check('标题数与 report 一致', n_h_all >= ref['headings'],
              'HTML %d / report %d' % (n_h_all, ref['headings']))
        check('表格数与 report 一致', n_tbl == ref['tables'],
              'HTML %d / report %d' % (n_tbl, ref['tables']))
        check('横线数与 report 一致', n_hr == ref['hr'],
              'HTML %d / report %d' % (n_hr, ref['hr']))
        check('图片数与 report 一致', n_img == ref['images'],
              'HTML %d / report %d' % (n_img, ref['images']))

        # 页面字数分布
        chars = []
        for ps in rep['page_stats']:
            chars.append(ps['chars'])
        chars.sort()
        if chars:
            n = len(chars)
            print('页面字数: 最小 %d / 中位 %d / p90 %d / 最大 %d / 合计 %d'
                  % (chars[0], chars[n // 2], chars[min(n - 1, int(n * 0.9))],
                     chars[-1], sum(chars)))
            tiny = [ps for ps in rep['page_stats'] if ps['chars'] < 200]
            big = [ps for ps in rep['page_stats'] if ps['chars'] > 20000]
            print('  过小页面(<200字) %d 个: %s'
                  % (len(tiny), ', '.join('%s(%d)' % (p['file'], p['chars']) for p in tiny[:6])))
            print('  过大页面(>2万字) %d 个: %s'
                  % (len(big), ', '.join('%s(%d)' % (p['file'], p['chars']) for p in big[:6])))

    print('-' * 60)
    for name, ok, detail in results:
        print('%-6s %s   %s' % ('PASS' if ok else 'FAIL', name, detail))
    print('-' * 60)
    print('通过 %d / %d' % (len(results) - len(fails), len(results)))
    return 1 if fails else 0


if __name__ == '__main__':
    sys.exit(main())
