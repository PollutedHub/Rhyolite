#!/usr/bin/env python3
"""Ad-hoc code signature for a macOS arm64 program, made the same way Go's linker signs its builds
(macOS refuses to run arm64 programs with no signature at all). Works on any system.
Usage: adhoc_sign.py <file> [identifier]"""
import hashlib, os, struct, sys

LC_SEGMENT_64, LC_CODE_SIGNATURE = 0x19, 0x1D
PAGE_BITS = 12
PAGE = 1 << PAGE_BITS

def sign(path, ident):
    data = bytearray(open(path, "rb").read())
    magic, cpu, sub, ftype, ncmds, sizeofcmds, flags, res = struct.unpack_from("<IiiIIIII", data, 0)
    if magic != 0xFEEDFACF:
        raise SystemExit("not a 64-bit Mach-O program")
    off, segs = 32, {}
    for _ in range(ncmds):
        cmd, size = struct.unpack_from("<II", data, off)
        if cmd == LC_CODE_SIGNATURE:
            raise SystemExit("already signed")
        if cmd == LC_SEGMENT_64:
            segs[data[off + 8:off + 24].rstrip(b"\0").decode()] = off
        off += size
    if any(data[off:off + 16]):
        raise SystemExit("no room for the signature's load command")
    link = segs["__LINKEDIT"]
    l_vmaddr, l_vmsize, l_fileoff, l_filesize = struct.unpack_from("<QQQQ", data, link + 24)
    if l_fileoff + l_filesize != len(data):
        raise SystemExit("__LINKEDIT doesn't reach the end of the file")
    t_fileoff, t_filesize = struct.unpack_from("<QQ", data, segs["__TEXT"] + 40)

    sig_off = (len(data) + 15) & ~15
    data += b"\0" * (sig_off - len(data))
    nhashes = (sig_off + PAGE - 1) // PAGE
    id_b = ident.encode() + b"\0"
    cd_size = 88 + len(id_b) + nhashes * 32
    sig_size = 12 + 8 + cd_size

    # the load command, and __LINKEDIT grown to hold the signature
    struct.pack_into("<IIII", data, off, LC_CODE_SIGNATURE, 16, sig_off, sig_size)
    struct.pack_into("<II", data, 16, ncmds + 1, sizeofcmds + 16)
    new_size = sig_off + sig_size - l_fileoff
    struct.pack_into("<QQQQ", data, link + 24, l_vmaddr, new_size, l_fileoff, new_size)

    sig = bytearray()
    sig += struct.pack(">III", 0xFADE0CC0, sig_size, 1)          # SuperBlob, one blob
    sig += struct.pack(">II", 0, 20)                              # CodeDirectory at offset 20
    sig += struct.pack(">IIIIIIIIIBBBBIIIIQQQQ",
                       0xFADE0C02, cd_size, 0x20400, 0x20002,     # version, flags: ad hoc + linker signed
                       88 + len(id_b), 88, 0, nhashes, sig_off,   # hash offset, ident offset, special / code slots, code limit
                       32, 2, 0, PAGE_BITS, 0,                    # SHA-256, page size
                       0, 0, 0, 0,                                # scatter, team, spare, code limit 64
                       t_fileoff, t_filesize, 1)                  # exec segment (__TEXT), main binary
    sig += id_b
    for i in range(nhashes):
        sig += hashlib.sha256(data[i * PAGE:min((i + 1) * PAGE, sig_off)]).digest()
    assert len(sig) == sig_size
    data += sig
    tmp = path + ".signing"
    with open(tmp, "wb") as f:
        f.write(data)
    os.chmod(tmp, os.stat(path).st_mode)
    os.replace(tmp, path)

if __name__ == "__main__":
    sign(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else os.path.basename(sys.argv[1]))
