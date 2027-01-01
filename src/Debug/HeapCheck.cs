// Debug build only: [Debug] HeapCheck = true walks the free blocks of the game's own allocator (GameNative.dll carries a
// dlmalloc heap) every frame and reports the first damaged one, with the bytes around it. A write into freed memory
// otherwise crashes the game much later, inside an innocent allocation. Addresses are game 2.2.0's.
#if COOP_DEBUG
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx.Configuration;

namespace EterniaCoop
{
    static class HeapCheck
    {
        const int Allocator = 0x63F9B0;                          // object; +0x18 / +0x20: its two heaps
        const int SmallBins = 0x48, TreeBins = 0x258;            // dlmalloc malloc_state
        static ConfigEntry<bool> hooks, on;
        static readonly byte[] node = new byte[0x40];
        static readonly byte[] table = new byte[TreeBins + 32 * 8];
        static readonly Stack<long> todo = new Stack<long>();
        static bool reported;
        static int walks, blocks;
        static float nextNote;

        [DllImport("kernel32.dll")]
        static extern void GetCurrentThreadStackLimits(out IntPtr low, out IntPtr high);
        [DllImport("kernel32.dll")]
        static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
        static bool Read(long at, byte[] into, int n) { IntPtr got; return ReadProcessMemory(new IntPtr(-1), new IntPtr(at), into, new IntPtr(n), out got) && got.ToInt64() == n; }

        public static void Bind(ConfigFile c)
        {
            hooks = c.Bind("Debug", "HeapHooks", false, "HeapCheck also hooks the game's alloc and free, to name who owned a damaged block. Six Person Battle Expansion doesn't start fully with these (no Party Editor, no Character Add-On). Debug build only.");
            on = c.Bind("Debug", "HeapCheck", false, "Look for damage in the game's free memory every frame (see src/Debug/HeapCheck.cs). Debug build only.");
        }

        public static void Check(string when)
        {
            if (on == null || !on.Value || reported) return;
            lock (gate) CheckNow(when);   // the buffers are shared by the game's threads
        }

        static void CheckNow(string when)
        {
            for (int h = 0; h < 2; h++)
            {
                long heap = Marshal.ReadInt64(Native.At(Allocator + 0x18 + h * 8));
                if (heap == 0 || (h == 1 && heap == Marshal.ReadInt64(Native.At(Allocator + 0x18)))) continue;
                string bad = Walk(heap);
                if (bad == null) continue;
                if (Walk(heap) == null) continue;                // another thread was in the middle of an allocation
                reported = true;
                Plugin.Log.LogError("Heap damage (" + when + "), heap " + h + " at 0x" + heap.ToString("X") + ": " + bad);
                History(damagedAt);
            }
            walks++;
        }

        public static void Update()
        {
            if (on == null || !on.Value) return;
            if (hooks.Value && alloc == null && Native.Base != 0 && Marshal.ReadInt32(Native.At(Rva.Area)) != 0 && TestDriver.SixReady()) Install();   // Six Person checks this code when it starts
            Check("frame, battle " + (CharacterChoice.InBattle ? 1 : 0));
            WatchFiles();
            if (UnityEngine.Time.unscaledTime < nextNote) return;
            nextNote = UnityEngine.Time.unscaledTime + 30;
            Plugin.Log.LogInfo("Heap check: " + walks + " walks, " + blocks + " free blocks in the last one" + (reported ? ", DAMAGED" : ""));
        }

        // Every allocation and release, with the callers found on the stack: the last ones tell who owned a damaged block.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr AllocFn(IntPtr self, IntPtr size, IntPtr align);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void FreeFn(IntPtr self, IntPtr block);
        static AllocFn alloc;
        static FreeFn free;
        struct Op { public long At, Size; public string Who; }
        static readonly Op[] ops = new Op[4096];
        static int count;
        static readonly object gate = new object();

        static void Install()
        {
            alloc = NativeHook.Install<AllocFn>(0x26A410, OnAlloc, "Heap check");
            free = NativeHook.Install<FreeFn>(0x26A4A0, OnFree, "Heap check");
        }

        static IntPtr OnAlloc(IntPtr self, IntPtr size, IntPtr align)
        {
            Before("before allocating 0x" + size.ToInt64().ToString("X"));
            IntPtr p = alloc(self, size, align);
            Note(p.ToInt64(), size.ToInt64());
            return p;
        }

        static void OnFree(IntPtr self, IntPtr block)
        {
            Before("before freeing 0x" + block.ToInt64().ToString("X"));
            Note(block.ToInt64(), -1);
            free(self, block);
        }

        // The battle loader (FUN_11B670) reads up to 8 files one after another into one 0x537F0-byte buffer (pointer at
        // 0x8669E8) and moves a cursor (0x12CFBA0, 0 when done) on by each file's size, without checking that they fit.
        // Its requests: 8 x 16 bytes at 0x12CFB10 (state, file, address); each slot's kind: shorts at 0x5952E0.
        static long lastCursor;
        static void WatchFiles()
        {
            if (Native.Base == 0) return;
            long start = Marshal.ReadInt64(Native.At(0x8669E8)), cursor = Marshal.ReadInt64(Native.At(0x12CFBA0));
            if (cursor == lastCursor || start == 0) return;
            lastCursor = cursor;
            if (cursor == 0) return;
            int room = Marshal.ReadInt32(Native.At(0x11CF34));   // the size in the allocating instruction
            var s = new StringBuilder("Battle files: " + (cursor - start) + " of " + room + " bytes" + (cursor - start > room ? " OVERFLOW by " + (cursor - start - room) : "") + ", buffer 0x" + start.ToString("X") + ", slots");
            for (int i = 0; i < 8; i++)
            {
                IntPtr e = Native.At(0x12CFB10 + i * 16);
                long at = Marshal.ReadInt64(e, 8);
                s.Append(" [" + Marshal.ReadInt16(Native.At(0x5952E0 + i * 2)) + " #" + Marshal.ReadInt16(e, 2) + (at == 0 ? "" : " +" + (at - start)) + "]");
            }
            Plugin.Log.LogMessage(s.ToString());
        }

        static void Before(string what)
        {
            if (reported || CharacterChoice.InBattle) return;
            lock (gate) { try { Check(what + " by " + Callers()); } catch (Exception e) { Plugin.Log.LogError(e); } }
        }

        static void Note(long at, long size)
        {
            string who;
            try { who = Callers(); } catch (Exception e) { who = e.Message; }   // never into the game's code
            lock (gate) ops[count++ & 4095] = new Op { At = at, Size = size, Who = who };
        }

        // Return addresses into GameNative on the stack above us (heuristic: the bytes before them are a call).
        static unsafe string Callers()
        {
            long here = 0;
            long* sp = &here;
            var s = new StringBuilder();
            long b = Native.Base;
            IntPtr low, high;
            GetCurrentThreadStackLimits(out low, out high);
            for (int i = 0, n = 0; i < 700 && n < 9 && (long)(sp + i + 1) <= high.ToInt64(); i++)
            {
                long v = sp[i];
                if (v < b + 0x1000 || v >= b + 0x2A8000) continue;
                byte* c = (byte*)v;
                if (c[-5] != 0xE8 && c[-2] != 0xFF && c[-3] != 0xFF && !(c[-3] == 0x41 && c[-2] == 0xFF) && c[-6] != 0xFF) continue;
                if (++n > 2) s.Append((v - b).ToString("X")).Append(' ');
            }
            return s.ToString();
        }

        static void History(long at)
        {
            var s = new StringBuilder("What the memory around 0x" + at.ToString("X") + " was, and the last calls:");
            for (int i = Math.Max(0, count - 4096); i < count; i++)
            {
                Op o = ops[i & 4095];
                bool near = o.Size >= 0 ? o.At <= at + 0x40 && at < o.At + o.Size + 0x40 : at - 0x20 <= o.At && o.At <= at + 0x40;
                if (near || i >= count - 60) s.Append("\r\n    ").Append(near ? "* " : "  ").Append(i).Append(o.Size < 0 ? " free  " : " alloc ").Append(o.At.ToString("X"))
                    .Append(o.Size < 0 ? "" : " size " + o.Size.ToString("X")).Append("  by ").Append(o.Who);
            }
            Plugin.Log.LogError(s.ToString());
        }

        static string Walk(long heap)
        {
            if (!Read(heap, table, table.Length)) return "heap unreadable";
            long least = BitConverter.ToInt64(table, 0x18);
            blocks = 0;
            for (int i = 0; i < 32; i++)
            {
                long root = BitConverter.ToInt64(table, TreeBins + i * 8);
                if ((BitConverter.ToInt32(table, 4) >> i & 1) == 0 || root == 0) continue;   // a list marked empty keeps old pointers
                todo.Clear();
                todo.Push(root);
                long from = 0;
                while (todo.Count > 0)
                {
                    long c = todo.Pop();
                    if (++blocks > 200000) return "endless list in tree " + i;
                    if (c < least || (c & 15) != 0 || !Read(c, node, node.Length)) return "bad pointer 0x" + c.ToString("X") + " in tree " + i + ", last good block " + Dump(from);
                    long size = BitConverter.ToInt64(node, 8) & ~7L;
                    long next = BitConverter.ToInt64(node, 0x10), prev = BitConverter.ToInt64(node, 0x18);
                    long left = BitConverter.ToInt64(node, 0x20), right = BitConverter.ToInt64(node, 0x28);
                    int index = BitConverter.ToInt32(node, 0x38);
                    if (index != i || size < 0x100 || size > 0x40000000) return "bad header in tree " + i + " " + Dump(c);
                    // Same-sized blocks form a ring; only the one in the tree has a parent or children.
                    long ring = next;
                    long before = c;
                    for (int n = 0; ring != c; n++)
                    {
                        if (n > 100000 || ring < least || (ring & 15) != 0 || !Read(ring, node, 0x20) || BitConverter.ToInt64(node, 0x18) != before)
                            return "bad ring in tree " + i + " at 0x" + ring.ToString("X") + " " + Dump(before) + " and " + Dump(ring);
                        before = ring;
                        ring = BitConverter.ToInt64(node, 0x10);
                        blocks++;
                    }
                    if (prev != before) return "bad ring end in tree " + i + " " + Dump(c);
                    foreach (long child in new[] { left, right })
                        if (child != 0)
                        {
                            if (child < least || (child & 15) != 0 || !Read(child, node, 0x40)) return "bad child in tree " + i + " of " + Dump(c);
                            todo.Push(child);
                        }
                    from = c;
                }
            }
            for (int i = 2; i < 32; i++)                          // small free blocks: rings starting in the table
            {
                if ((BitConverter.ToInt32(table, 0) >> i & 1) == 0) continue;
                long bin = heap + SmallBins + i * 16;
                long c = BitConverter.ToInt64(table, SmallBins + 0x10 + i * 16), before = bin;
                for (int n = 0; c != bin; n++)
                {
                    if (n > 100000 || c < heap || (c & 15) != 0 || !Read(c, node, 0x20) || BitConverter.ToInt64(node, 0x18) != before)
                        return "bad small list " + i + " at 0x" + c.ToString("X") + " " + Dump(c);
                    before = c;
                    c = BitConverter.ToInt64(node, 0x10);
                    blocks++;
                }
            }
            return null;
        }

        static long damagedAt;
        static string Dump(long at)
        {
            damagedAt = at;
            var b = new byte[0x140];
            var s = new StringBuilder("0x" + at.ToString("X") + " (from -0x40):");
            if (!Read(at - 0x40, b, b.Length)) return s + " unreadable";
            for (int i = 0; i < b.Length; i++) { if (i % 16 == 0) s.Append("\r\n    "); s.Append(b[i].ToString("X2")); if (i % 8 == 7) s.Append(' '); }
            return s.ToString();
        }
    }
}
#endif
