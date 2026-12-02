#!/usr/bin/env python3
"""Gives the Windows program its icon and name (what Task Manager and Explorer show) on any system.
The .NET SDK only does that when building on Windows, so the release script runs this on the
single-file host before publishing. The resources go in a new section; the old ones are kept.
Usage: set_resources.py <host.exe in> <host.exe out> <icon.ico> <version> <name>"""
import struct, sys

RT_ICON, RT_GROUP_ICON, RT_VERSION, RT_MANIFEST = 3, 14, 16, 24
LANG = 0x0409

def align(n, a): return (n + a - 1) // a * a

def read_tree(d, raw, off=0):
    """{id or name: subtree or (rva, size, codepage)}"""
    nn, ni = struct.unpack_from("<HH", d, raw + off + 12)
    out = {}
    for i in range(nn + ni):
        name, data = struct.unpack_from("<II", d, raw + off + 16 + i * 8)
        if name & 0x80000000:
            p = raw + (name & 0x7FFFFFFF); n = struct.unpack_from("<H", d, p)[0]
            name = d[p + 2:p + 2 + n * 2].decode("utf-16-le")
        if data & 0x80000000: out[name] = read_tree(d, raw, data & 0x7FFFFFFF)
        else: out[name] = struct.unpack_from("<III", d, raw + data)
    return out

def build(tree, rva, blobs):
    """the resource section: directories, names, data entries, then the new data (blobs: key -> bytes)"""
    dirs, names, entries = [], [], []          # filled in layout order
    def plan(node):
        idx = len(dirs); dirs.append(node)
        for k in sorted([k for k in node if isinstance(k, str)]) + sorted(k for k in node if isinstance(k, int)):
            if isinstance(node[k], dict): plan(node[k])
        return idx
    plan(tree)
    dir_size = sum(16 + 8 * len(n) for n in dirs)
    name_off, pos = {}, dir_size
    for n in dirs:
        for k in n:
            if isinstance(k, str) and k not in name_off: name_off[k] = pos; pos += 2 + 2 * len(k)
    pos = align(pos, 4)
    leaves = []
    def collect(node):
        for k in sorted([k for k in node if isinstance(k, str)]) + sorted(k for k in node if isinstance(k, int)):
            v = node[k]
            if isinstance(v, dict): collect(v)
            else: leaves.append(v)
    collect(tree)
    entry_off = {}
    for v in leaves: entry_off[id(v)] = pos; pos += 16
    data_pos = align(pos, 8); blob_rva = {}
    for k, b in blobs.items(): blob_rva[k] = data_pos; data_pos = align(data_pos + len(b), 8)
    out = bytearray(data_pos)
    dir_off, p = {}, 0
    for n in dirs: dir_off[id(n)] = p; p += 16 + 8 * len(n)
    for n in dirs:
        o = dir_off[id(n)]
        keys = sorted([k for k in n if isinstance(k, str)]) + sorted(k for k in n if isinstance(k, int))
        struct.pack_into("<IIHHHH", out, o, 0, 0, 0, 0, sum(isinstance(k, str) for k in keys), sum(isinstance(k, int) for k in keys))
        for i, k in enumerate(keys):
            name = (0x80000000 | name_off[k]) if isinstance(k, str) else k
            v = n[k]
            data = (0x80000000 | dir_off[id(v)]) if isinstance(v, dict) else entry_off[id(v)]
            struct.pack_into("<II", out, o + 16 + i * 8, name, data)
    for k, o in name_off.items():
        struct.pack_into("<H", out, o, len(k)); out[o + 2:o + 2 + 2 * len(k)] = k.encode("utf-16-le")
    for v in leaves:
        r, size, cp = v
        if isinstance(r, str): r = rva + blob_rva[r]  # one of ours
        struct.pack_into("<IIII", out, entry_off[id(v)], r, size, cp, 0)
    for k, b in blobs.items(): out[blob_rva[k]:blob_rva[k] + len(b)] = b
    return bytes(out)

def version_info(version, name):
    def node(key, value=b"", children=b"", vtype=0, vlen=None):
        k = (key + "\0").encode("utf-16-le")
        head = 6 + len(k); pad1 = align(head, 4) - head
        body = k + b"\0" * pad1 + value
        body += b"\0" * (align(6 + len(body), 4) - 6 - len(body))
        body += children
        vl = len(value) if vlen is None else vlen
        return struct.pack("<HHH", 6 + len(body), vl, vtype) + body
    def text(key, val):
        v = (val + "\0").encode("utf-16-le")
        b = node(key, v, vtype=1, vlen=len(val) + 1)
        return b + b"\0" * (align(len(b), 4) - len(b))
    parts = [int(x) for x in (version.split(".") + ["0", "0", "0"])[:4]]
    ms, ls = parts[0] << 16 | parts[1], parts[2] << 16 | parts[3]
    fixed = struct.pack("<13I", 0xFEEF04BD, 0x10000, ms, ls, ms, ls, 0x3F, 0, 0x40004, 1, 0, 0, 0)
    strings = b"".join(text(k, v) for k, v in [("CompanyName", "PollutedHub"), ("FileDescription", name), ("FileVersion", version),
        ("InternalName", name), ("OriginalFilename", "RhyoliteLoader.exe"), ("ProductName", name), ("ProductVersion", version)])
    sfi = node("StringFileInfo", children=node("040904B0", children=strings, vtype=1), vtype=1)
    vfi = node("VarFileInfo", children=node("Translation", struct.pack("<HH", 0x0409, 0x04B0)), vtype=1)
    return node("VS_VERSION_INFO", fixed, sfi + vfi)

def main(src, dst, ico, version, name):
    d = bytearray(open(src, "rb").read())
    pe = struct.unpack_from("<I", d, 0x3C)[0]
    nsec, optsz = struct.unpack_from("<H", d, pe + 6)[0], struct.unpack_from("<H", d, pe + 20)[0]
    opt = pe + 24
    salign, falign = struct.unpack_from("<II", d, opt + 32)
    size_hdr = struct.unpack_from("<I", d, opt + 60)[0]
    dd = opt + 112
    rsrc_rva, rsrc_size = struct.unpack_from("<II", d, dd + 2 * 8)
    sh = opt + optsz
    secs = [struct.unpack_from("<8sIIII", d, sh + i * 40) for i in range(nsec)]
    if sh + (nsec + 1) * 40 > size_hdr: raise SystemExit("no room for another section")
    last_end_raw = max(s[4] + s[3] for s in secs)
    if last_end_raw != len(d): raise SystemExit("unexpected data after the sections")
    tree = {}
    if rsrc_rva:
        raw = next(s[4] + (rsrc_rva - s[2]) for s in secs if s[2] <= rsrc_rva < s[2] + max(s[1], s[3]))
        tree = read_tree(d, raw)
    for t in (RT_ICON, RT_GROUP_ICON, RT_VERSION): tree.pop(t, None)

    icon = open(ico, "rb").read()
    _, kind, count = struct.unpack_from("<HHH", icon, 0)
    blobs, icons, group = {}, {}, struct.pack("<HHH", 0, 1, count)
    for i in range(count):
        w, h, colors, res, planes, bpp, size, off = struct.unpack_from("<BBBBHHII", icon, 6 + i * 16)
        key = f"icon{i + 1}"; blobs[key] = icon[off:off + size]
        icons[i + 1] = {LANG: (key, size, 0)}
        group += struct.pack("<BBBBHHIH", w, h, colors, res, planes, bpp, size, i + 1)
    blobs["group"] = group; blobs["version"] = version_info(version, name)
    tree[RT_ICON] = icons
    tree[RT_GROUP_ICON] = {1: {LANG: ("group", len(group), 0)}}
    tree[RT_VERSION] = {1: {LANG: ("version", len(blobs["version"]), 0)}}

    new_rva = align(max(s[2] + max(s[1], s[3]) for s in secs), salign)
    sec = build(tree, new_rva, blobs)
    raw_size = align(len(sec), falign)
    struct.pack_into("<8sIIIIIIHHI", d, sh + nsec * 40, b".rsrc2\0\0", len(sec), new_rva, raw_size, len(d), 0, 0, 0, 0, 0x40000040)
    struct.pack_into("<H", d, pe + 6, nsec + 1)
    struct.pack_into("<I", d, opt + 56, align(new_rva + len(sec), salign))        # SizeOfImage
    init = struct.unpack_from("<I", d, opt + 8)[0]
    struct.pack_into("<I", d, opt + 8, init + raw_size)                            # SizeOfInitializedData
    struct.pack_into("<II", d, dd + 2 * 8, new_rva, len(sec))                      # the resource directory
    struct.pack_into("<I", d, opt + 64, 0)                                         # checksum (not needed for programs)
    d += sec + b"\0" * (raw_size - len(sec))
    open(dst, "wb").write(d)

if __name__ == "__main__":
    main(*sys.argv[1:6])
