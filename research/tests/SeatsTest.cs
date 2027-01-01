// Tries every combination of saved seats, party members, connected players and input players (src/Seats.cs).
// Run: powershell -ExecutionPolicy Bypass -File research\tests\run.ps1
using System;
using System.Collections.Generic;
using EterniaCoop;

static class SeatsTest
{
    static long cases;

    static void Fail(string what, int[] saved, bool[] exists, bool[] here, int people, int inputs, int[] got)
    {
        Console.WriteLine("FAIL " + what + ": saved " + string.Join(",", saved) + " exists " + Bits(exists) + " here " + Bits(here) +
            " people " + people + " inputs " + inputs + " -> " + string.Join(",", got));
        Environment.Exit(1);
    }
    static string Bits(bool[] b) { string s = ""; foreach (bool x in b) s += x ? "1" : "0"; return s; }
    static bool[] Mask(int m) { var b = new bool[6]; for (int i = 0; i < 6; i++) b[i] = (m >> i & 1) != 0; return b; }

    static void Permute(int[] a, int n, List<int[]> all)
    {
        if (n == 6) { all.Add((int[])a.Clone()); return; }
        for (int i = n; i < 6; i++) { int t = a[n]; a[n] = a[i]; a[i] = t; Permute(a, n + 1, all); t = a[n]; a[n] = a[i]; a[i] = t; }
    }

    static bool Different(int[] s) { int m = 0; foreach (int x in s) { if (x < 0 || x > 5) return false; m |= 1 << x; } return m == 63; }

    static int Main()
    {
        var perms = new List<int[]>();
        Permute(new[] { 0, 1, 2, 3, 4, 5 }, 0, perms);
        for (int inputs = 2; inputs <= 6; inputs++)
            for (int cap = 4; cap <= 6; cap += 2)
            {
                int people = Math.Min(inputs, cap);
                for (int em = 1; em < (1 << cap); em++)
                    for (int hm = 0; hm < (1 << people); hm++)
                    {
                        bool[] exists = Mask(em), here = Mask(hm);
                        foreach (var saved in perms)
                        {
                            cases++;
                            var got = SeatRules.Effective(saved, exists, here, people, inputs);
                            if (!Different(got)) Fail("not a permutation", saved, exists, here, people, inputs, got);
                            int members = 0, connected = 0, playing = 0;
                            bool leader = false, allFine = true;
                            for (int i = 0; i < 6; i++)
                            {
                                if (exists[i]) members++;
                                if (!here[i]) continue;
                                connected++;
                                if (exists[got[i]]) { playing++; if (got[i] == 0) leader = true; }
                                if (!exists[saved[i]]) allFine = false;
                                if (saved[i] == 0) leader = leader || got[i] == 0;
                            }
                            if (playing != Math.Min(members, connected)) Fail("a connected player got nobody", saved, exists, here, people, inputs, got);
                            if (exists[0] && !leader && playing > inputs - 1) Fail("more players than inputs", saved, exists, here, people, inputs, got);
                            if (!exists[0] && playing > inputs) Fail("more players than inputs", saved, exists, here, people, inputs, got);
                            // Nothing in the way: exactly the saved choice.
                            bool savedLeader = false;
                            for (int i = 0; i < people; i++) if (here[i] && saved[i] == 0) savedLeader = true;
                            if (allFine && (savedLeader || connected < inputs))
                                for (int i = 0; i < people; i++) if (here[i] && got[i] != saved[i]) Fail("moved for nothing", saved, exists, here, people, inputs, got);
                        }
                    }
            }
        // The manager's swap: only the two people involved move, also when it is saved and worked out again.
        long swaps = 0;
        var everyone = Mask(63);
        foreach (int cap in new[] { 4, 6 })
            foreach (var saved in perms)
            {
                bool[] exists = Mask((1 << cap) - 1), here = Mask((1 << cap) - 1);
                var shown = SeatRules.Effective(saved, exists, here, cap, 6);
                for (int seat = 0; seat < cap; seat++)
                    for (int who = 0; who < cap; who++)
                    {
                        swaps++;
                        var after = SeatRules.Effective(SeatRules.Swap(shown, seat, who), exists, here, cap, 6);
                        for (int p = 0; p < cap; p++)
                        {
                            int want = p == who ? seat : shown[p] == seat ? shown[who] : shown[p];
                            if (after[p] != want) Fail("swap moved player " + (p + 1), saved, exists, here, cap, 6, after);
                        }
                    }
            }
        // Edits with smaller parties, missing controllers and fewer input players (a random sample, the same every time).
        var random = new Random(1);
        long edits = 0, refused = 0;
        for (int i = 0; i < 40000; i++)
        {
            int inputs = random.Next(2, 7), cap = random.Next(2) * 2 + 4, people = Math.Min(inputs, cap);
            bool[] exists = Mask(random.Next(1, 1 << cap)), here = Mask(random.Next(1, 1 << people));
            int[] saved = perms[random.Next(perms.Count)];
            int who = random.Next(people), seat;
            do seat = random.Next(cap); while (!exists[seat]);
            var shown = SeatRules.Effective(saved, exists, here, people, inputs);
            var choice = SeatRules.Edit(saved, exists, here, people, inputs, seat, who);
            edits++;
            if (choice == null)
            {
                refused++;
                if (here[who] && inputs > people) Fail("edit refused", saved, exists, here, people, inputs, shown);
                continue;
            }
            if (!Different(choice)) Fail("edit isn't a permutation", saved, exists, here, people, inputs, choice);
            var after = SeatRules.Effective(choice, exists, here, people, inputs);
            if (after[who] != seat) Fail("edit without effect", saved, exists, here, people, inputs, after);
            for (int p = 0; p < people; p++)
                if (here[p] && p != who && shown[p] != seat && exists[shown[p]] && after[p] != shown[p]) Fail("edit moved player " + (p + 1), saved, exists, here, people, inputs, after);
        }
        // Players 3 and 4 swap while the party is too small for what players 1 and 2 picked: those picks stay.
        var kept = SeatRules.Edit(new[] { 4, 5, 2, 3, 0, 1 }, Mask(15), Mask(15), 6, 6, 3, 2);
        if (string.Join(",", kept) != "4,5,3,2,0,1") Fail("other picks lost", kept, Mask(15), Mask(15), 6, 6, kept);
        Console.WriteLine("ok: " + edits + " edits (" + refused + " not possible)");
        Console.WriteLine("ok: " + cases + " combinations, " + swaps + " swaps");
        return 0;
    }
}
