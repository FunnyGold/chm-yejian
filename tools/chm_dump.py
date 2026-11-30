import sys, struct

sys.stdout.reconfigure(encoding='utf-8')
path = sys.argv[1]
data = open(path, 'rb').read()
print('文件 %s  大小 %d' % (path, len(data)))


def hexdump(buf, base=0, limit=0x100):
    for i in range(0, min(len(buf), limit), 16):
        chunk = buf[i:i + 16]
        hx = ' '.join('%02x' % b for b in chunk)
        tx = ''.join(chr(b) if 32 <= b < 127 else '.' for b in chunk)
        print('  %08x  %-47s  %s' % (base + i, hx, tx))


def find_all(sig, n=12):
    out, i = [], data.find(sig)
    while i >= 0 and len(out) < n:
        out.append(i)
        i = data.find(sig, i + 1)
    return out


for sig in (b'ITSF', b'ITSP', b'PMGL', b'PMGK', b'LZXC', b'::DataSpace'):
    hits = find_all(sig)
    print('%-12s 出现 %d 次: %s' % (sig.decode(), len(hits),
                                    ', '.join('0x%x' % h for h in hits[:8])))

print('\n--- 文件头 0x00-0x100 ---')
hexdump(data[:0x100])

print('\n--- 前 0x60 字节按 uint32 解读 ---')
for off in range(0, 0x60, 4):
    if off + 4 <= len(data):
        v = struct.unpack('<I', data[off:off + 4])[0]
        mark = ''
        if 0x100 < v < len(data):
            mark = '  (文件内偏移)'
        print('  +0x%02x = %-12d 0x%-8x%s' % (off, v, v, mark))

for i, off in enumerate(find_all(b'ITSP')):
    print('\n--- ITSP #%d @ 0x%x，后续 0x30 字节 ---' % (i, off))
    hexdump(data[off:off + 0x30], off)
    u = [struct.unpack('<I', data[off + k:off + k + 4])[0] for k in range(4, 0x30, 4)]
    print('  字段: ' + ', '.join('%d' % x for x in u))

dir_hits = (find_all(b'PMGL')[:1] + find_all(b'PMGK')[:1])
for i, off in enumerate(dir_hits):
    print('\n--- %s @ 0x%x，后续 0x40 字节 ---'
          % (data[off:off + 4].decode(), off))
    hexdump(data[off:off + 0x40], off)
