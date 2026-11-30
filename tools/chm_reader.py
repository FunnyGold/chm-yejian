#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""CHM 只读解析器：ITSF 头 / ITSP 段头 / PMGL-PMGK 目录 / 文件条目

用法:
  python chm_reader.py <file.chm>                 # 列出结构 + 全部条目
  python chm_reader.py <file.chm> --files         # 只列文件（跳过 ::DataSpace 内部项）
  python chm_reader.py <file.chm> --cat /#SYSTEM  # 打印某个条目的原始字节摘要
  python chm_reader.py <file.chm> --extract <dir> # 导出未压缩条目
"""
import sys, os, struct

ITSF = b'ITSF'
ITSP = b'ITSP'
PMGL = b'PMGL'
PMGK = b'PMGK'


def u32(b, o):
    return struct.unpack_from('<I', b, o)[0]


def u64(b, o):
    return struct.unpack_from('<Q', b, o)[0]


def varint(b, o):
    """CHM 的压缩整数：大端 base-128"""
    total = 0
    while o < len(b):
        c = b[o]
        o += 1
        if c >= 0x80:
            total = (total << 7) + (c & 0x7F)
        else:
            return (total << 7) + c, o
    return total, o


class Chm:
    def __init__(self, data):
        self.d = data
        assert data[:4] == ITSF, '不是 CHM（缺 ITSF 签名）'
        self.version = u32(data, 0x04)
        self.header_len = u32(data, 0x08)
        self.timestamp = u32(data, 0x10)
        self.lang_id = u32(data, 0x14)
        self.sec0_off = u64(data, 0x48)
        self.sec1_off = u64(data, 0x50)
        self.sec1_len_field = u64(data, 0x58)
        self.entries = []
        self.sections = []
        self._parse_sections()

    # ---------------- 段头 ----------------
    def _parse_sections(self):
        for sec_off in (self.sec0_off, self.sec1_off):
            if sec_off + 4 > len(self.d) or self.d[sec_off:sec_off + 4] != ITSP:
                continue
            hdr_len = u32(self.d, sec_off + 0x08)
            block_size = u32(self.d, sec_off + 0x10) or 0x1000
            self.sections.append({'off': sec_off, 'hdr_len': hdr_len,
                                  'block_size': block_size})
            self._parse_chunks(sec_off + hdr_len, block_size)

    def _parse_chunks(self, start, block_size):
        off = start
        while off + 24 <= len(self.d) and self.d[off:off + 4] in (PMGL, PMGK):
            sig = self.d[off:off + 4]
            if sig == PMGL:
                self._parse_pmgl(off, block_size)
            else:
                self._parse_pmgk(off, block_size)
            off += block_size

    def _parse_pmgl(self, off, block_size):
        end = min(off + block_size, len(self.d))
        p = off + 20
        while p < end:
            try:
                nlen, p = varint(self.d, p)
                if nlen == 0 or p + nlen > end:
                    break
                name = self.d[p:p + nlen]
                p += nlen
                sec = self.d[p]; p += 1
                offv, p = varint(self.d, p)
                lenv, p = varint(self.d, p)
                self.entries.append({'name': name.decode('utf-8', 'replace'),
                                     'section': sec, 'offset': offv, 'length': lenv,
                                     'raw_name': name})
            except Exception:
                break

    def _parse_pmgk(self, off, block_size):
        end = min(off + block_size, len(self.d))
        p = off + 20
        while p < end:
            try:
                nlen, p = varint(self.d, p)
                if nlen == 0 or p + nlen + 4 > end:
                    break
                name = self.d[p:p + nlen]
                p += nlen
                chunk = u32(self.d, p)
                p += 4
                self.entries.append({'name': name.decode('utf-8', 'replace'),
                                     'section': -1, 'offset': chunk, 'length': 0,
                                     'raw_name': name, 'pmgk': True})
            except Exception:
                break

    # ---------------- 数据定位 ----------------
    def section_base(self, sec):
        return self.sec0_off if sec == 0 else self.sec1_off

    def read_entry(self, e, base_section_start=True):
        base = self.section_base(e['section'])
        if base_section_start and e['section'] == 0:
            base += self.sections[0]['hdr_len'] if self.sections else 0
        return self.d[base + e['offset']: base + e['offset'] + e['length']]

    def file_entries(self):
        return [e for e in self.entries if not e['name'].startswith('::DataSpace')]

    def dataspace_entries(self):
        return [e for e in self.entries if e['name'].startswith('::DataSpace')]


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    path = sys.argv[1]
    d = open(path, 'rb').read()
    chm = Chm(d)

    print('文件 %s  大小 %d' % (os.path.basename(path), len(d)))
    print('ITSF v%d  header_len=0x%x  lang=0x%04x  ts=0x%08x'
          % (chm.version, chm.header_len, chm.lang_id, chm.timestamp))
    print('段0(目录) 偏移 0x%x   段1(内容) 偏移 0x%x   头字段@0x58=0x%x'
          % (chm.sec0_off, chm.sec1_off, chm.sec1_len_field))
    for i, s in enumerate(chm.sections):
        print('  ITSp#%d offset=0x%x hdr_len=%d block=%d'
              % (i, s['off'], s['hdr_len'], s['block_size']))
    print('目录条目 %d 个（其中 ::DataSpace 内部项 %d 个）'
          % (len(chm.entries), len(chm.dataspace_entries())))

    print('\n--- 文件条目 ---')
    for e in chm.file_entries():
        print('  %-34s sec=%d off=0x%-6x len=%-6d %s'
              % (e['name'], e['section'], e['offset'], e['length'],
                 '' if not e.get('pmgk') else '[PMGK 索引]'))

    print('\n--- ::DataSpace 内部条目 ---')
    for e in chm.dataspace_entries():
        print('  %-46s sec=%d off=0x%-6x len=%d %s'
              % (e['name'], e['section'], e['offset'], e['length'],
                 '[PMGK]' if e.get('pmgk') else ''))

    if '--files' in sys.argv:
        return

    # 取样验证偏移解读
    print('\n--- 条目内容抽样（判断 offset 基准）---')
    for e in chm.entries[:6]:
        for label, base_fix in (('段起+头', True), ('段起', False)):
            try:
                blob = chm.read_entry(e, base_fix)
            except Exception:
                continue
            head = blob[:24]
            print('  %-28s %-7s len=%-5d %s' % (e['name'][:28], label, len(blob),
                                                head.hex()))
            print('  %-28s %-7s ascii: %s' % ('', '', repr(head[:24])))

    if '--cat' in sys.argv:
        want = sys.argv[sys.argv.index('--cat') + 1]
        for e in chm.entries:
            if e['name'] == want:
                blob = chm.read_entry(e)
                print('\n=== %s (len=%d) ===' % (want, len(blob)))
                for i in range(0, min(len(blob), 512), 16):
                    c = blob[i:i + 16]
                    print('  %06x  %-47s  %s' % (i, ' '.join('%02x' % b for b in c),
                                                 ''.join(chr(b) if 32 <= b < 127 else '.'
                                                         for b in c)))
                return


if __name__ == '__main__':
    main()
