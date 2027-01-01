"""Reads a game crash dump (%TEMP%/BANDAI NAMCO Entertainment/.../Crashes/*/crash.dmp): exception, registers with the module
each points into, and the stack words that point into a module. python dumpinfo.py <crash.dmp> [stack words]"""
import struct, sys
d = open(sys.argv[1], "rb").read()
u32 = lambda o: struct.unpack_from("<I", d, o)[0]
u64 = lambda o: struct.unpack_from("<Q", d, o)[0]
streams = {}
for i in range(u32(8)):
    o = u32(12) + i * 12
    streams[u32(o)] = (u32(o + 4), u32(o + 8))
mods = []
o = streams[4][1]
for i in range(u32(o)):
    m = o + 4 + i * 108
    n = u32(m + 20)
    mods.append((u64(m), u32(m + 8), d[n + 4:n + 4 + u32(n)].decode("utf-16le").split("\\")[-1]))
ranges = []
if 5 in streams:
    o = streams[5][1]
    for i in range(u32(o)): ranges.append((u64(o + 4 + i * 16), u32(o + 12 + i * 16), u32(o + 16 + i * 16)))
if 9 in streams:
    o = streams[9][1]; rva = u64(o + 8)
    for i in range(u64(o)):
        a, n = u64(o + 16 + i * 16), u64(o + 24 + i * 16); ranges.append((a, n, rva)); rva += n
def where(a):
    for b, n, name in mods:
        if b <= a < b + n: return "%s+0x%X" % (name, a - b)
    return ""
def mem(a, n):
    for b, l, r in ranges:
        if b <= a and a + n <= b + l: return d[r + a - b:r + a - b + n]
e = streams[6][1]
print("thread %d exception %08X at %s, access %d of %X" % (u32(e), u32(e + 8), where(u64(e + 24)), u64(e + 40), u64(e + 48)))
c = u32(e + 8 + 152 + 4)
names = "rax rcx rdx rbx rsp rbp rsi rdi r8 r9 r10 r11 r12 r13 r14 r15 rip".split()
regs = dict((n, u64(c + 0x78 + i * 8)) for i, n in enumerate(names))
for n in names:
    m = mem(regs[n], 32)
    print("%4s %016X %-34s %s" % (n, regs[n], where(regs[n]), " ".join("%016X" % x for x in struct.unpack("<4Q", m)) if m else ""))
s, k = regs["rsp"], int(sys.argv[2]) if len(sys.argv) > 2 else 200
for i in range(k):
    m = mem(s + i * 8, 8)
    if not m: break
    w = where(struct.unpack("<Q", m)[0])
    if w: print("  rsp+%04X %s" % (i * 8, w))
