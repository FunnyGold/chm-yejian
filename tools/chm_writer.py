#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""CHM 写端 v2：按 FPC chm 包布局 + LZX「未压缩块」帧（不做熵编码）

布局：
  [ITSF 96B][Section0 头 24B][ITSP 84B + PMGL 块][Section0 数据][Section1 数据]
- Section0 数据：未压缩的内部文件（/#SYSTEM）+ ::DataSpace 元数据
- Section1 数据：内容文件，用 LZX block type 3（原样存放）拼成的流

LZX 未压缩块（libmspack lzxd.c）：
  3 bit 块类型(=3) + 24 bit 块长度 + 补齐到字节 + 12 字节 R0/R1/R2 + 原始数据
  若块长为奇数，下个块头之前补 1 字节。
"""
import sys, os, struct

ITSF_GUID1 = bytes.fromhex("10fd017caa7bd0119e0c00a0c922e6ec")
ITSF_GUID2 = bytes.fromhex("11fd017caa7bd0119e0c00a0c922e6ec")
ITSP_GUID = bytes.fromhex("6a92025d2e21d0119df900a0c922e6ec")
TRANSFORM_GUID = ("{7FC28940-9D31-11D0").encode('utf-16-le')[:38]

BLOCK = 0x1000
PMGL_HDR = 20
SEC0_HEADER_LEN = 24
FRAME = 0x8000


def varint(n):
    """CHM 的压缩整数：大端 base-128（除最后一字节外都置 0x80）"""
    groups = []
    while True:
        groups.append(n & 0x7F)
        n >>= 7
        if not n:
            break
    groups.reverse()
    out = bytearray()
    last = len(groups) - 1
    for i, g in enumerate(groups):
        out.append(g | (0x80 if i < last else 0))
    return bytes(out)


def w_u16(v):
    return struct.pack('<H', v)


def w_u32(v):
    return struct.pack('<I', v & 0xFFFFFFFF)


def w_u64(v):
    return struct.pack('<Q', v)


class BitWriter:
    def __init__(self):
        self.buf = bytearray()
        self.cur = 0
        self.n = 0

    def put(self, value, nbits):
        for i in range(nbits - 1, -1, -1):
            self.cur = (self.cur << 1) | ((value >> i) & 1)
            self.n += 1
            if self.n == 8:
                self.buf.append(self.cur)
                self.cur = 0
                self.n = 0

    def align(self):
        while self.n:
            self.put(0, 1)

    def raw(self, data):
        self.align()
        self.buf.extend(data)


def build_lzx_stream(data):
    """把 data 切成 32KB 帧，逐帧写成 LZX 未压缩块；返回 (流字节, 每帧起始偏移)"""
    frames = [data[i:i + FRAME] for i in range(0, len(data), FRAME)] or [b'']
    bw = BitWriter()
    starts = []
    for f in frames:
        starts.append(len(bw.buf) if bw.n == 0 else len(bw.buf) + 1)
        bw.put(3, 3)              # 块类型：未压缩
        bw.put(len(f), 24)        # 块长度
        bw.align()
        bw.raw(struct.pack('<III', 1, 1, 1))   # R0/R1/R2
        bw.raw(f)
        if len(f) & 1:            # 奇数长度补 1 字节
            bw.raw(b'\x00')
    bw.align()
    return bytes(bw.buf), starts


def build_name_list(names=('Uncompressed', 'MSCompressed')):
    size = 2 + 14 * len(names)
    out = bytearray(w_u16(size) + w_u16(len(names)))
    for n in names:
        out += w_u16(12) + (n + '\x00').encode('utf-16-le')
    return bytes(out)


def build_control_data(reset_interval=2, window=2, cache=1):
    return (w_u32(6) + b'LZXC' + w_u32(2) + w_u32(reset_interval)
            + w_u32(window) + w_u32(cache) + w_u32(0))


def build_transform_list():
    return TRANSFORM_GUID


def build_reset_table(frame_starts, total_compressed, total_uncompressed):
    hdr = (w_u32(2) + w_u32(len(frame_starts)) + w_u32(8) + w_u32(0x28)
           + w_u64(total_uncompressed) + w_u64(total_compressed)
           + w_u64(FRAME))
    body = b''.join(w_u64(s) for s in frame_starts)
    return hdr + body


def build_pmgl(entries):
    body = bytearray()
    for name, comp, off, size in entries:
        nb = name.encode('utf-8')
        body += varint(len(nb)) + nb + varint(comp) + varint(off) + varint(size)
    free = BLOCK - PMGL_HDR - len(body)
    if free < 0:
        raise ValueError('目录块溢出：需要多块 PMGL，暂未实现')
    hdr = (b'PMGL' + w_u32(free) + w_u32(0) + w_u32(0xFFFFFFFF) + w_u32(0xFFFFFFFF))
    assert len(hdr) == PMGL_HDR
    return bytes(hdr) + bytes(body) + b'\x00' * free


def build_itsp_header(chunk_count=1, lang=0x409):
    out = bytearray()
    out += b'ITSP' + w_u32(1) + w_u32(0x54) + w_u32(0x0A)
    out += w_u32(BLOCK) + w_u32(2) + w_u32(1) + w_u32(0xFFFFFFFF)
    out += w_u32(0) + w_u32(chunk_count - 1) + w_u32(0xFFFFFFFF)
    out += w_u32(chunk_count) + w_u32(lang)
    out += ITSP_GUID + w_u32(0x54) + w_u32(0xFFFFFFFF) * 3
    assert len(out) == 84, len(out)
    return bytes(out)


def build_system(title, default_topic, contents=None, index=None, lang=0x409,
                 timestamp=0):
    """/#SYSTEM：开头是裸 u32 版本号，之后是 (u16 code, u16 len, data) 记录。

    记录码（来自 FPC WriteSYSTEM）：10=时间戳 9=编译器版本 4=36字节标志 2=默认页 3=标题
    0=目录文件名 1=索引文件名
    """
    def rec(code, data):
        return w_u16(code) + w_u16(len(data)) + data

    def sz(s):
        return s.encode('utf-8') + b'\x00'

    out = bytearray(w_u32(3))
    out += rec(10, w_u32(timestamp))
    out += rec(9, b'HHA Version 4.74.8702\x00')
    flags = (w_u32(lang) + w_u32(0) + w_u32(0) + w_u32(0) + w_u32(0)
             + w_u32(0) + w_u32(0) + w_u32(0) + w_u32(0))
    assert len(flags) == 36
    out += rec(4, flags)
    out += rec(2, sz(default_topic))
    out += rec(3, sz(title))
    if contents:
        out += rec(0, sz(contents))
    if index:
        out += rec(1, sz(index))
    return bytes(out)


class ChmWriter:
    def __init__(self, lang=0x409):
        self.files = []       # (name, data, compressed)
        self.lang = lang

    def add(self, name, data, compressed=True):
        if not name.startswith('/') and not name.startswith('::'):
            name = '/' + name
        self.files.append((name, data, compressed))

    def build(self):
        # ---- Section1：所有 compressed=True 的文件拼成一条流，再包成 LZX 未压缩块
        content = bytearray()
        content_entries = []
        for name, data, comp in sorted(self.files, key=lambda x: x[0].lower()):
            if not comp:
                continue
            content_entries.append((name, 1, len(content), len(data)))
            content.extend(data)
        sec1, frame_starts = build_lzx_stream(bytes(content)) if content else (b'', [])

        # ---- Section0：未压缩内部文件 + ::DataSpace 元数据
        sec0 = bytearray()
        entries = []
        for name, data, comp in sorted(self.files, key=lambda x: x[0].lower()):
            if comp:
                continue
            entries.append((name, 0, len(sec0), len(data)))
            sec0.extend(data)

        def add_meta(path, blob):
            entries.append((path, 0, len(sec0), len(blob)))
            sec0.extend(blob)

        add_meta('::DataSpace/NameList', build_name_list())
        add_meta('::DataSpace/Storage/MSCompressed/ControlData', build_control_data())
        add_meta('::DataSpace/Storage/MSCompressed/SpanInfo', w_u64(len(content)))
        add_meta('::DataSpace/Storage/MSCompressed/Transform/List', build_transform_list())
        add_meta('::DataSpace/Storage/MSCompressed/Transform/'
                 '{7FC28940-9D31-11D0-9B27-00A0C91E9C7C}/InstanceData/ResetTable',
                 build_reset_table(frame_starts, len(sec1), len(content)))
        content_pos = len(sec0)
        entries.append(('::DataSpace/Storage/MSCompressed/Content', 0, content_pos, len(sec1)))

        entries.extend(content_entries)

        # ---- 目录块
        dir_entries = sorted(entries, key=lambda e: e[0].lower())
        pmgl = build_pmgl(dir_entries)
        chunk_count = len(pmgl) // BLOCK

        sec0_hdr_off = 96
        sec1_hdr_off = sec0_hdr_off + SEC0_HEADER_LEN
        dir_len = 84 + len(pmgl)
        sec0_data_off = sec1_hdr_off + dir_len
        total = sec0_data_off + len(sec0) + len(sec1)

        itsf = (b'ITSF' + w_u32(3) + w_u32(96) + w_u32(1) + w_u32(0) + w_u32(self.lang)
                + ITSF_GUID1 + ITSF_GUID2
                + w_u64(sec0_hdr_off) + w_u64(SEC0_HEADER_LEN)
                + w_u64(sec1_hdr_off) + w_u64(dir_len)
                + w_u64(sec0_data_off))
        assert len(itsf) == 96, len(itsf)

        sec0_prefix = (w_u32(0x1FE) + w_u32(0) + w_u64(total) + w_u32(0) + w_u32(0))
        itsp_hdr = build_itsp_header(chunk_count, self.lang)

        return itsf + sec0_prefix + itsp_hdr + pmgl + bytes(sec0) + sec1


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    out = sys.argv[1]
    args = sys.argv[2:]
    w = ChmWriter()
    title = default_topic = None
    for flag in ('--title', '--default'):
        if flag in args:
            i = args.index(flag)
            val = args[i + 1]
            del args[i:i + 2]
            if flag == '--title':
                title = val
            else:
                default_topic = val

    if args and args[0] == '--tree':
        base = args[1]
        for dirpath, _, names in os.walk(base):
            for n in sorted(names):
                p = os.path.join(dirpath, n)
                rel = os.path.relpath(p, base).replace('\\', '/')
                with open(p, 'rb') as f:
                    w.add('/' + rel, f.read(), compressed=True)
    else:
        for p in args:
            with open(p, 'rb') as f:
                w.add('/' + os.path.basename(p), f.read(), compressed=True)

    if title and default_topic:
        w.add('/#SYSTEM', build_system(title, default_topic), compressed=False)
    blob = w.build()
    with open(out, 'wb') as f:
        f.write(blob)
    print('写出 %s  (%d 字节, %d 个文件)' % (out, len(blob), len(w.files)))


if __name__ == '__main__':
    main()
