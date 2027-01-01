// Character choice: each person picks the party member they play in battle, like Symphonia's controller setup,
// instead of player N always playing party seat N. With Six Person Battle Expansion the 5th and 6th members can be
// picked too.
//
// Input player N drives party seat N (command block N), and input player 1's block is filled by the game itself. So while a battle runs:
//   - a person gets the input player of the seat they picked (Players.Desired hands it their devices);
//   - when fewer input players exist than seats (ForcePlayerCount below 6), a person on a seat without one gets an
//     input player whose own seat nobody picked, and CoopBattleInput writes its commands into the picked seat's block;
//   - a seat nobody picked plays on Auto.
// Outside battle nothing moves, so player 1 keeps the field and the menus.
//
// [Coop] PlayerCharacters = "2,1,3,4" means player 1 plays seat 2 and player 2 plays seat 1 (the leader): different
// seat numbers 1-6, in player order (players left out take the free seats in order); anything else is ignored. ChooseCharacters turns it on (off = standard).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EterniaCoop
{
    static class CharacterChoice
    {
        public const int Seats = 6;
        static ConfigEntry<string> setting;
        static ConfigEntry<bool> enabled;
        static string parsed;
        static readonly int[] seatOf = { 0, 1, 2, 3, 4, 5 };   // person -> party seat 0-5

        // Set by Plugin.Update: true while a battle runs.
        public static bool InBattle;

        public static void Bind(ConfigFile c)
        {
            enabled = c.Bind("Coop", "ChooseCharacters", false,
                "Let each player pick the party member they play in battle (set in the controller manager: Choose characters). " +
                "Off = the standard way: player 1 plays the leader, player 2 the second party member, and so on. Members " +
                "nobody picks fight on Auto, the leader too. Needs AutoAssignControllers.");
            setting = c.Bind("Coop", "PlayerCharacters", "",
                "Party member (1-6, Formation order; 5-6 with Six Person Battle Expansion) each player plays while " +
                "ChooseCharacters is on, in player order, e.g. 2,1,3,4: player 1 plays the second member and player 2 the " +
                "leader. Saved by the controller manager. Empty = player N plays member N.");
        }

        public static bool On { get { return enabled != null && enabled.Value; } }

        public static void Toggle() { if (enabled != null) enabled.Value = !enabled.Value; }

        static void Parse()
        {
            string s = setting == null ? "" : setting.Value ?? "";
            if (s == parsed) return;
            parsed = s;
            for (int p = 0; p < Players.Max; p++) seatOf[p] = p;
            if (s.Trim() == "") return;
            var parts = s.Split(',');
            var seen = new bool[Seats];
            var seats = new int[Players.Max];
            bool ok = parts.Length <= Players.Max;
            for (int p = 0; ok && p < parts.Length; p++)
            {
                int n;
                ok = int.TryParse(parts[p].Trim(), out n) && n >= 1 && n <= Seats && !seen[n - 1];
                if (ok) { seen[n - 1] = true; seats[p] = n - 1; }
            }
            if (!ok) { Plugin.Log.LogWarning("PlayerCharacters \"" + s + "\" ignored: give different seat numbers 1-6 (e.g. 2,1,3,4)."); return; }
            for (int p = parts.Length; p < Players.Max; p++)   // players not listed: the free seats, in order
            {
                int free = 0;
                while (seen[free]) free++;
                seen[free] = true; seats[p] = free;
            }
            for (int p = 0; p < Players.Max; p++) seatOf[p] = seats[p];
            var sb = new System.Text.StringBuilder("Character choice:");
            for (int p = 0; p < Players.Max; p++) sb.Append(" P" + (p + 1) + " -> seat " + (seatOf[p] + 1));
            Plugin.Log.LogMessage(sb.ToString());
        }

        static void Save()
        {
            var sb = new System.Text.StringBuilder();
            for (int p = 0; p < Players.Max; p++) sb.Append(p == 0 ? "" : ",").Append(seatOf[p] + 1);
            setting.Value = sb.ToString();
            Parse();
        }

        // The seats played now: the saved choice, bent to the party, controllers and input players there are (SeatRules).
        // The saved choice itself stays for when it works again.
        static int[] seatNow = { 0, 1, 2, 3, 4, 5 };
        static bool[] seatExists = new bool[Seats];
        static string seatNowFor;

        static int[] SeatsNow()
        {
            Parse();
            seatExists = Members();
            int people = Players.Usable, inputs = Players.Created;
            var here = new bool[Seats];
            var key = new System.Text.StringBuilder(parsed);
            key.Append('/').Append(people).Append('/').Append(inputs).Append('/');
            for (int i = 0; i < Seats; i++)
            {
                here[i] = i < people && Players.PlayerHasDevice(i);
                key.Append(seatExists[i] ? 'm' : '-').Append(here[i] ? 'c' : '-');
            }
            string k = key.ToString();
            if (k == seatNowFor) return seatNow;
            seatNow = SeatRules.Effective(seatOf, seatExists, here, people, inputs);
            seatNowFor = k;
            return seatNow;
        }

        // Which seats have a party member. In battle only those who came along (a scripted fight can leave some out); once
        // seen they count until it ends, whatever happens to them. Without a party yet (title screen): every seat.
        static readonly bool[] fought = new bool[Seats];

        static bool[] Members()
        {
            var party = Party();
            var exists = new bool[Seats];
            int seats = SixPerson ? Seats : 4;
            bool any = false, seen = false;
            for (int s = 0; s < seats; s++) { exists[s] = party[s] > 0; any |= exists[s]; }
            if (!any) for (int s = 0; s < seats; s++) exists[s] = true;
            if (!InBattle) { Array.Clear(fought, 0, Seats); return exists; }
            Battle.MarkMembers(fought);
            for (int s = 0; s < seats; s++) seen |= fought[s];
            if (seen) for (int s = 0; s < seats; s++) exists[s] = fought[s];
            return exists;
        }

        // The person (0-5) who plays `seat`, or -1. With the choice off: the standard (person N plays seat N).
        public static int PersonOfSeat(int seat)
        {
            if (!On) return seat >= 0 && seat < Players.Usable ? seat : -1;
            var seatNow = SeatsNow();
            for (int p = 0; p < Players.Usable; p++) if (seatNow[p] == seat && seatExists[seat]) return p;
            return -1;
        }

        // Controller manager: `person` now plays `seat`; whoever played it takes that person's old seat.
        // False (and nothing changes) if that can't be played right now (SeatRules.Edit).
        public static bool SetSeatPerson(int seat, int person)
        {
            if (setting == null || seat < 0 || seat >= Seats || person < 0 || person >= Players.Usable) return false;
            SeatsNow();   // reads the saved choice and the party
            var here = new bool[Seats];
            for (int i = 0; i < Players.Usable; i++) here[i] = Players.PlayerHasDevice(i);
            var choice = SeatRules.Edit(seatOf, seatExists, here, Players.Usable, Players.Created, seat, person);
            if (choice == null) return false;
            choice.CopyTo(seatOf, 0);
            Save();
            return true;
        }

        // Whether the leader's person has a device (otherwise the choice waits and everyone plays their usual seat).
        public static bool LeaderReady() { int p = PersonOfSeat(0); return p >= 0 && Players.PlayerHasDevice(p); }

        // ---- routing (worked out on the main thread by Apply, read by the battle hook) ----
        // One object replaced whole, never changed in place, so the battle thread always sees a consistent set (the battle
        // hook takes it once per frame). Published by Players once the devices are assigned to match it.
        public sealed class Routing
        {
            // Per command block: the input player (0-5) whose commands go into it and the person playing it; -1: Auto.
            public int[] Input = { 0, 1, 2, 3, 4, 5 }, Person = { 0, 1, 2, 3, 4, 5 };
            public bool[] Has = { true, false, false, false, false, false };   // input players with a device
            public int[] Devices = new int[Players.Max];   // changes when an input player's own devices do (not the menu sharing)
            public int Keyboard;      // the input player with the keyboard, -1: none
            public bool Routed;       // differs from the standard this battle
            public bool LeaderAuto;   // the leader has no connected player and fights on Auto

            public int InputOf(int block) { return block >= 0 && block < Input.Length ? Input[block] : -1; }
        }
        static volatile Routing now = new Routing();
        static Routing next = new Routing();   // worked out by Apply, not published yet

        public static Routing Now { get { return now; } }

        public static void Publish(bool[] has, int keyboard, int[] devices)
        {
            next.Has = has; next.Keyboard = keyboard; next.Devices = devices;
            now = next;
            next = Copy(now);
        }
        public static void PublishStandard(bool[] has) { Standard(); Publish(has, -1, new int[Players.Max]); }
        static Routing Copy(Routing r) { return new Routing { Input = r.Input, Person = r.Person, Has = r.Has, Devices = r.Devices, Keyboard = r.Keyboard, Routed = r.Routed, LeaderAuto = r.LeaderAuto }; }

        public static bool LeaderAuto { get { return now.LeaderAuto; } }
        public static bool Routed { get { return now.Routed; } }

        // The input player (0-5) whose commands go into command block `block` (0-5), or -1 (that member plays on Auto).
        public static int InputOfBlock(int block) { return now.InputOf(block); }

        // The person (0-5) playing command block `block`, or -1: their number and colour on the radar.
        public static int PersonOfBlock(int block) { var a = now.Person; return block >= 0 && block < a.Length ? a[block] : -1; }

        // Rearranges per-person device lists into per-input-player ones (see the top). Called by Players.Desired.
        public static List<InputDevice>[] Apply(List<InputDevice>[] byPerson)
        {
            var seat = SeatsNow();
            if (!On || !InBattle) { Standard(); return byPerson; }
            // Nobody connected plays the leader: it fights on Auto (as the game's own F4 allows) and input player 1, which
            // drives it, listens to nobody (Players.ShouldBlank) except while the battle menu needs it.
            int leader = PersonOfSeat(0);
            bool leaderAuto = leader < 0 || byPerson[leader].Count == 0;
            int people = Players.Usable, inputs = Players.Created;
            var byInput = new List<InputDevice>[Players.Max];
            for (int i = 0; i < Players.Max; i++) byInput[i] = new List<InputDevice>();
            var input = new int[] { -1, -1, -1, -1, -1, -1 };
            var person = new int[] { -1, -1, -1, -1, -1, -1 };
            var used = new bool[Players.Max];
            used[0] = true;   // input player 1 only ever drives the leader (the game fills its block itself)
            if (leaderAuto) input[0] = 0;
            string left = "";
            // People with a controller first, each on their seat's own input player; then those whose seat has none, on a
            // free one; then the seats of people who aren't connected, if theirs is still free.
            for (int pass = 0; pass < 3; pass++)
                for (int p = 0; p < people; p++)
                {
                    int s = seat[p];
                    bool here = byPerson[p].Count > 0, own = s < inputs;
                    if (pass != (!here ? 2 : own ? 0 : 1) || (s == 0 && leaderAuto)) continue;
                    if (!seatExists[s]) { if (here) left += " P" + (p + 1); continue; }   // more players than members
                    if (pass == 2) { if (own && !used[s]) { used[s] = true; input[s] = s; } person[s] = p; continue; }
                    int u = s;
                    if (!own) { u = 1; while (u < inputs && used[u]) u++; }
                    if (u >= inputs) { left += " P" + (p + 1); continue; }
                    byInput[u] = byPerson[p]; used[u] = true; input[s] = u; person[s] = p;
                }
            next = new Routing { Input = input, Person = person, Routed = true, LeaderAuto = leaderAuto };
            var sb = new System.Text.StringBuilder("on:");
            if (leaderAuto) sb.Append(" leader on Auto;");
            for (int b = 0; b < Seats; b++) if (person[b] >= 0) sb.Append(" seat " + (b + 1) + " = P" + (person[b] + 1) + " via input " + (input[b] + 1));
            if (left != "") sb.Append("; no party member or input player left for" + left);
            Report(sb.ToString());
            return byInput;
        }

        static string lastRouting = "";

        static void Report(string routing)
        {
            if (routing == lastRouting) return;
            lastRouting = routing;
            Plugin.Log.LogMessage("Character choice routing: " + routing);
        }

        static void Standard()
        {
            Report("standard (" + (!On ? "off" : "no battle") + ")");
            next = new Routing();
        }

        // ---- the party ----
        // 1 Reid, 2 Farah, 3 Keele, 4 Meredy, 5 Ras, 6 Chat (RosterUnlock's list). Others (guests, add-on characters)
        // show by id until we know theirs.
        static readonly string[] Names = { null, "Reid", "Farah", "Keele", "Meredy", "Ras", "Chat" };

        // The member id in each seat (0 = empty), read live: Six Person's six-member list when it has one, else the
        // game's four.
        public static int[] Party()
        {
            var ids = new int[Seats];
            if (Native.Base == 0) return ids;
            long six = SixPersonList();
            if (six != 0 && Marshal.ReadInt16(new IntPtr(six)) <= 0) six = 0;   // not filled in yet: the game's list
            if (six != 0) for (int s = 0; s < Seats; s++) ids[s] = Marshal.ReadInt16(new IntPtr(six + 2 * s));
            else for (int s = 0; s < 4; s++) ids[s] = Marshal.ReadInt16(Native.At(Rva.PartyIds + 2 * s));
            return ids;
        }

        // A member's name: Six Person's own (the real one, add-on characters like Cress included), else by id with
        // Artes Character Renamer's renames.
        public static string Name(int id, int seat)
        {
            if (id <= 0) return "";
            string label = SixPersonName(seat);
            if (label != null) return label;
            // Without Six Person's names: by id. (Add-on characters only appear through Six Person's list, and while it is
            // filled its names are there; until they're found, an add-on's id would show the character it took over.)
            if (id >= Names.Length) return "Character " + id;
            string renamed;
            return Renames().TryGetValue(Names[id], out renamed) ? renamed : Names[id];
        }

        // Six Person Battle Expansion keeps its own party list (six ids, the Formation order) in its own memory and
        // sends the game's reads there. Its code loads that address with "mov r11, imm64" right before reading an id
        // ("movzx edx, word [r11+rcx*2]; test edx, edx; je"): found by that code (searched every few seconds until found;
        // the address is checked on every use).
        static long sixList;
        static float nextSearch, searchWait = 5f;
        static volatile bool sixLoaded;
        static float nextLoadedCheck;
        static readonly byte[] ListRead = { 0x41, 0x0F, 0xB7, 0x14, 0x4B, 0x85, 0xD2, 0x0F, 0x84 };

        // Six Person is there and, as far as the battles so far tell, working: it switches itself off on a game version it
        // doesn't know, and then the battle has the game's four command blocks. (Any thread; SixPersonWorks looks for it.)
        public static bool SixPerson { get { return sixLoaded && !sixIdle; } }
        public static bool SixInstalled { get { return sixLoaded; } }
        static volatile bool sixIdle;

        // Battle hook, every running battle frame: whether this battle has Six Person's six command blocks.
        public static void SixSeen(bool blocks) { if (sixIdle == blocks) { sixIdle = !blocks; SixChanged = true; } }
        public static volatile bool SixChanged;   // players 5-6 can play now, or can't any more: assign the controllers again

        // Six Person starts through the BepInEx 6 Bridge, possibly after us: looked for during the first minute. Main thread.
        public static bool SixPersonWorks() { return SixPersonLoaded() && !sixIdle; }

        static bool SixPersonLoaded()
        {
            float now = Time.unscaledTime;
            if (sixLoaded || now < nextLoadedCheck || nextLoadedCheck > 60f) return sixLoaded;
            nextLoadedCheck = now + 2f;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "EterniaSixPersonBattle") sixLoaded = true;
            return sixLoaded;
        }

#if COOP_DEBUG
        public static long SixList() { return SixPersonList(); }
#endif
        static long SixPersonList()
        {
            if (!SixPersonWorks()) return 0;
            if (sixList != 0 && Plausible(sixList)) return sixList;
            sixList = 0;
            float now = Time.unscaledTime;
            if (now < nextSearch) return 0;
            // Each search reads a lot of memory on the main thread (a hitch): wait longer after every miss, up to a minute.
            nextSearch = now + searchWait;
            searchWait = Math.Min(60f, searchWait * 2f);
            sixList = Search();
            if (sixList != 0) searchWait = 5f;
            if (sixList != 0) Plugin.Log.LogMessage("Character choice: Six Person's party list at " + sixList.ToString("X") + ".");
            return sixList;
        }

        // Six ids 0-63, no gaps before the last member. All empty is fine too: Six Person fills its list in only after a
        // while (a battle, the Party Editor).
        static bool Plausible(long at)
        {
            try
            {
                var b = new byte[2 * Seats];
                Marshal.Copy(new IntPtr(at), b, 0, b.Length);
                bool ended = false;
                for (int s = 0; s < Seats; s++)
                {
                    int id = BitConverter.ToInt16(b, 2 * s);
                    if (id < 0 || id > 63 || (ended && id != 0)) return false;
                    if (id == 0) ended = true;
                }
                return true;
            }
            catch { return false; }
        }

        // Six Person also keeps the members' names, one 0x40-byte entry per seat in Formation order ("Reid", "Farah",
        // "Shizel(Past)", "Cress"...): the names its add-on characters really have. Found by shape - a zero entry, then
        // as many short printable names as the party has members, then empty entries - and re-checked every use.
        const int NameSize = 0x40;
        static long nameTable;
        static float nextNameSearch, nameWait = 5f;

        static readonly string[] names = new string[Seats];
        static int namesFrame = -1;

        // Read once per frame for all seats (the controller manager asks for each of them, every frame it's open).
        static string SixPersonName(int seat)
        {
            if (namesFrame != Time.frameCount)
            {
                namesFrame = Time.frameCount;
                byte[] table = SixPersonNames();
                for (int s = 0; s < Seats; s++) names[s] = table == null ? null : NameAt(table, NameSize * (s + 1));
            }
            return seat >= 0 && seat < Seats ? names[seat] : null;
        }

        static byte[] SixPersonNames()
        {
            if (SixPersonList() == 0 || Marshal.ReadInt16(new IntPtr(sixList)) <= 0) return null;
            int members = 0;
            var ids = new int[Seats];
            for (int s = 0; s < Seats; s++) { ids[s] = Marshal.ReadInt16(new IntPtr(sixList + 2 * s)); if (ids[s] > 0) members++; }
            if (members < 1) return null;
            byte[] table = nameTable == 0 ? null : ReadNames(nameTable);
            if (!NameTableFits(table, members, ids))
            {
                nameTable = 0;
                float now = Time.unscaledTime;
                if (members < 2 || now < nextNameSearch) return null;
                nextNameSearch = now + nameWait;
                nameWait = Math.Min(60f, nameWait * 2f);
                nameTable = SearchNames(members, ids);
                if (nameTable == 0) return null;
                nameWait = 5f;
                Plugin.Log.LogMessage("Character choice: Six Person's member names at " + nameTable.ToString("X") + ".");
                table = ReadNames(nameTable);
            }
            return table;
        }

        static byte[] ReadNames(long table)
        {
            var b = new byte[NameSize * (Seats + 1)];   // the zero entry before, then six
            try { Marshal.Copy(new IntPtr(table - NameSize), b, 0, b.Length); } catch { return null; }
            return b;
        }

        // The name in the entry at `at`: printable ASCII, 1-47 characters, zeros after; "" for an empty entry; null otherwise.
        static string NameAt(byte[] b, int at)
        {
            if (b == null) return null;
            int n = 0;
            while (n < 48 && b[at + n] != 0) { if (b[at + n] < 0x20 || b[at + n] > 0x7E) return null; n++; }
            if (n == 48) return null;
            for (int i = at + n; i < at + NameSize; i++) if (b[i] != 0) return null;
            return System.Text.Encoding.ASCII.GetString(b, at, n);
        }

        // Same shape as the game's own name table by character id ("Nothing", "Reid", "Farah", "Keele"...), so also: a
        // base-game name (or its Artes Character Renamer name) may only sit in the seat that holds that character.
        static bool NameTableFits(byte[] b, int members, int[] ids)
        {
            if (b == null || NameAt(b, 0) != "") return false;
            var renamed = Renames();
            int matches = 0;   // at least one base-game member must be named in its own seat (other tables: "Slot 1"...)
            for (int s = 0; s < Seats; s++)
            {
                string name = NameAt(b, NameSize * (s + 1));
                if (name == null || (name != "") != (s < members)) return false;
                for (int id = 1; id < Names.Length; id++)
                {
                    string r;
                    bool its = name == Names[id] || (renamed.TryGetValue(Names[id], out r) && name == r);
                    if (its && ids[s] != id) return false;
                    if (its) matches++;
                }
                if (name == "Nothing") return false;
            }
            return matches > 0;
        }

        static long SearchNames(int members, int[] ids)
        {
            long from = Math.Max(0x10000, Native.Base - 0x80000000L), to = Native.Base + 0x80000000L, at = from;
            MemoryInfo m;
            var size = new UIntPtr((uint)Marshal.SizeOf(typeof(MemoryInfo)));
            var window = new byte[NameSize * (Seats + 1)];
            while (at < to && VirtualQuery(new IntPtr(at), out m, size) != UIntPtr.Zero)
            {
                long b = m.Base.ToInt64(), len = m.Size.ToInt64();
                if (len <= 0) break;
                bool rw = (m.Protect & 0x44) != 0 && (m.Protect & 0x100) == 0;
                if (m.State == 0x1000 && m.Type == 0x20000 && rw && len <= (64 << 20))
                {
                    var buf = new byte[len];
                    try { Marshal.Copy(new IntPtr(b), buf, 0, (int)len); }
                    catch { buf = null; }
                    if (buf != null)
                        for (int i = NameSize; i + NameSize * Seats <= buf.Length; i += NameSize)
                        {
                            byte c = buf[i];
                            if (c < 'A' || c > 'Z' || buf[i - NameSize] != 0) continue;
                            Array.Copy(buf, i - NameSize, window, 0, window.Length);
                            if (NameTableFits(window, members, ids)) return b + i;
                        }
                }
                at = b + len;
            }
            return 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryInfo { public IntPtr Base, AllocBase; public uint AllocProtect; public IntPtr Size; public uint State, Protect, Type; }
        [DllImport("kernel32")] static extern UIntPtr VirtualQuery(IntPtr address, out MemoryInfo info, UIntPtr size);

        // Private executable memory within 2 GB of GameNative (where Six Person puts its code, to reach the game's).
        static long Search()
        {
            long from = Math.Max(0x10000, Native.Base - 0x80000000L), to = Native.Base + 0x80000000L, at = from;
            MemoryInfo m;
            var size = new UIntPtr((uint)Marshal.SizeOf(typeof(MemoryInfo)));
            while (at < to && VirtualQuery(new IntPtr(at), out m, size) != UIntPtr.Zero)
            {
                long b = m.Base.ToInt64(), len = m.Size.ToInt64();
                if (len <= 0) break;
                bool exec = (m.Protect & 0xF0) != 0 && (m.Protect & 0x100) == 0;   // executable, not a guard page
                if (m.State == 0x1000 && m.Type == 0x20000 && exec && len <= (16 << 20))
                {
                    var buf = new byte[len];
                    try { Marshal.Copy(new IntPtr(b), buf, 0, (int)len); }
                    catch { buf = null; }
                    if (buf != null)
                        for (int i = 10; i + ListRead.Length <= buf.Length; i++)
                        {
                            if (buf[i] != ListRead[0] || buf[i - 10] != 0x49 || buf[i - 9] != 0xBB) continue;
                            int k = 1;
                            while (k < ListRead.Length && buf[i + k] == ListRead[k]) k++;
                            if (k < ListRead.Length) continue;
                            long list = BitConverter.ToInt64(buf, i - 8);
                            if (Plausible(list)) return list;
                        }
                }
                at = b + len;
            }
            return 0;
        }

        // Artes Character Renamer's [Characters] "Original = New" lines (BepInEx\config\CharacterNames.cfg), re-read
        // when the file changes; empty when it isn't installed or is disabled.
        static Dictionary<string, string> renames = new Dictionary<string, string>();
        static DateTime renamesTime;
        static float renamesCheck;

        static Dictionary<string, string> Renames()
        {
            float now = Time.unscaledTime;
            if (now < renamesCheck) return renames;
            renamesCheck = now + 2f;
            try
            {
                string path = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "CharacterNames.cfg");
                if (!System.IO.File.Exists(path)) { renames.Clear(); return renames; }
                var time = System.IO.File.GetLastWriteTimeUtc(path);
                if (time == renamesTime) return renames;
                renamesTime = time;
                var map = new Dictionary<string, string>();
                bool on = true, inCharacters = false;
                foreach (string raw in System.IO.File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("[")) { inCharacters = line == "[Characters]"; continue; }
                    int eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                    if (key == "Enabled") on = value.ToLowerInvariant() != "false";
                    else if (inCharacters && value != "") map[key] = value;
                }
                renames = on ? map : new Dictionary<string, string>();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Character names: " + e.Message); }
            return renames;
        }
    }
}
