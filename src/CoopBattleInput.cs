// Co-op battle input. Each battle party slot reads its commands from its own 0x20-byte block (actor+0xF0 ->
// Rva.CmdBlocks + slot * 0x20) - the PS1's 4-player design - but FUN_1121E0 only ever fills slot 0's block from
// the one PSP pad. After it runs we build a pad for each extra player with the game's own pad builder
// (FUN_19DBC0, pointed at that player's slice of the input object), run FUN_1121E0 again on it, and store the
// result in that slot's block. Slot 0's pad and block are put back exactly as they were.
using System;
using System.Runtime.InteropServices;

namespace EterniaCoop
{
    static class CoopBattleInput
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void BattleCmdFn(IntPtr padHeld);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PadBuildFn(IntPtr pad, byte rate, int flag);

        static BattleCmdFn original;
        static PadBuildFn buildPad;
        static bool installed;
        static readonly IntPtr[] pads = new IntPtr[Players.Max], states = new IntPtr[Players.Max];
        static IntPtr savedPad, savedCmd;
        static bool inHook;

        // Features.CoopBattle has checked both functions and the addresses this uses.
        public static void Install()
        {
            if (installed || Native.Base == 0) return;
            installed = true;

            for (int p = 0; p < Players.Max; p++)
            {
                pads[p] = Native.Alloc(Rva.PadSize);
                states[p] = Native.Alloc(Rva.CmdSize);
            }
            savedPad = Native.Alloc(Rva.PadSize);
            savedCmd = Native.Alloc(Rva.CmdSize);
            buildPad = (PadBuildFn)Marshal.GetDelegateForFunctionPointer(Native.At(Rva.BuildPad), typeof(PadBuildFn));
            FindButtonMap();

            original = NativeHook.Install<BattleCmdFn>(Rva.BattleCommands, Hook, "Co-op battle input");
            Plugin.Log.LogMessage("Co-op battle input hooked.");
            WaterInput.Install();
            if (Features.Camera) BattleGround.Install();   // if Features.Ground
        }

        // The two patches inside the battle function itself (FUN_D2C80: the target switch call, the camera's position
        // read) go in at the first battle frame, the rest of the battle hooks when a save is loaded (Plugin): Six Person
        // Battle Expansion checks these functions' bytes and switches itself off if anything there differs.
        static bool battlePatched;

        static void PatchBattleFunction()
        {
            battlePatched = true;
            InstallTargetSwitch();
            if (targetStub != IntPtr.Zero) Plugin.Log.LogMessage("Target switching for the other players installed.");
            if (Features.Camera) CoopCamera.Install();
        }

        // Command block: +0 held, +4 newly pressed, +8 raw pad bits (the rest is the combo history).
        const int CmdButtons = 0xC;

        // Runs once per battle frame, possibly on the game's own thread: no Unity API in here.
        // Battle frames seen (paused ones too): tells a running battle from a leftover actor list after one.
        public static volatile int Frames;
        // The last battle frame had the battle paused (menu open). Some submenus (Formation...) stop the battle frames
        // altogether: while the pause flag is still set after such a frame, the battle is still on.
        public static volatile bool LastFramePaused;

        static CharacterChoice.Routing route = CharacterChoice.Now;   // who plays whom, taken once per battle frame

        static void Hook(IntPtr padHeld)
        {
            original(padHeld);   // slot 0 / player 1, exactly as the game does it
            Frames++;
#if COOP_DEBUG
            if (Frames % 600 == 1) Plugin.Log.LogInfo("Battle input hook: frame " + Frames);
#endif
            if (inHook) return;
            inHook = true;
            try
            {
                if (!battlePatched) PatchBattleFunction();
                IntPtr obj = Marshal.ReadIntPtr(Native.At(Rva.InputObject));
                if (obj == IntPtr.Zero) return;
                int players = Marshal.ReadInt32(obj, 0x10);
                route = CharacterChoice.Now;
                CountBlocks();
                ChangedHands();
                if (WaterInput.Installed) WaterInput.BeginFrame(KeyboardBlock());

                // Battle menu open (paused). Like the PS1, the menu belongs to whoever opened it (Rva.MenuOpener): its
                // icon row reads the opener's command block (FUN_10F770: +8 pressed buttons/D-pad, +0 held directions),
                // while the submenus read player 1's pad. The other players' own pads lack the button latches menus need
                // (those helpers run for player 1 only - the spinning-camera fix), but player 1 meanwhile listens to
                // the opener's devices only (Players.ShareWithPlayer1 / MenuOwner; everyone's when paused with Start),
                // so the opener's block gets player 1's, with clean presses. No pad swapping while the menu is up; the
                // other blocks stay empty.
                bool paused = (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) != 0;
                LastFramePaused = paused;
                if (paused)
                {
                    CoopCamera.Paused();
                    // Holding the target button pauses the battle too. When it's another player's, their input keeps
                    // running (or the game sees the button released and ends it) and the target switch reads their pad.
                    int targeting = Battle.TargetingBlock();
                    int targetInput = targeting > 0 ? InputOf(targeting) : -1;
                    bool theirs = targetInput > 0 && targetInput < players && wanted[targeting] && route.Has[targetInput];
                    int opener = Marshal.ReadByte(Native.At(Rva.MenuOpener)) - 1;   // -1: paused with Start, no owner
                    for (int b = 1; b < Blocks(); b++)
                    {
                        if (theirs && b == targeting) RunPlayer(obj, targetInput, b);
                        else if (b == opener) Native.Copy(Battle.CmdBlock(0), Battle.CmdBlock(b), CmdButtons);
                        else Native.Clear(Battle.CmdBlock(b), CmdButtons);
                    }
                    SetTargetPad(theirs ? pads[targetInput] : IntPtr.Zero);
                    return;
                }
                SetTargetPad(IntPtr.Zero);
                LeaderToggle();

                if (CharacterChoice.SixInstalled && Battle.BlocksKnown())
                {
                    CharacterChoice.SixSeen(Battle.SixBlocks());
                    if (!sixNoted) NoteSixPerson();
                }
                ControlledSlots();
                humans[0] = !route.LeaderAuto;   // player 1's character
                for (int b = 1; b < humans.Length; b++) humans[b] = wanted[b] && InputOf(b) < players;
                Radar.Mark(humans);
                if (Features.Camera) CoopCamera.Update(humans);
                for (int b = 1; b < Blocks(); b++)
                {
                    int p = InputOf(b);
                    if (wanted[b] && p > 0 && p < players && p < Players.Max) RunPlayer(obj, p, b);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("Co-op battle input: " + e); }
            finally { inHook = false; }
        }

        // R3 is also the game's own button for the leader's Auto mode, and the controller manager opens with L3 + R3 held for
        // half a second: the game had seen R3 by then, so opening the manager in battle left the leader on Auto. A change
        // of the leader's mode in the second before the manager opened (with the leader's own controller) is taken back.
        static volatile int managerOpened;   // Environment.TickCount, 0 = nothing to do
        static int leaderSeen = -1, leaderBefore, leaderChanged, leaderChecked;
        const int ToggleWindow = 1000;       // ms

        public static void OpenedWithLeadersR3() { managerOpened = Environment.TickCount | 1; }

        static void LeaderToggle()   // once per battle frame that isn't paused
        {
            IntPtr actors = Battle.Actors();
            if (actors == IntPtr.Zero) return;
            IntPtr leader = Battle.ActorAt(actors, 0);
            if (Battle.BlockOf(leader) != 0) return;
            int now = Environment.TickCount, mode = Marshal.ReadByte(leader, Actor.Control), opened = managerOpened;
            if (now - leaderChecked > ToggleWindow) leaderSeen = -1;   // another battle, or the menu was open: start over
            leaderChecked = now;
            if (mode != leaderSeen) { leaderBefore = leaderSeen; leaderSeen = mode; leaderChanged = now; }
            if (opened == 0) return;
            managerOpened = 0;
            int before = opened - leaderChanged;   // the change came this long before the manager opened
            if (now - opened > ToggleWindow || before < 0 || before > ToggleWindow || leaderBefore < 0 || leaderBefore > 2 || mode > 2 || route.LeaderAuto) return;
            Marshal.WriteByte(leader, Actor.Control, (byte)leaderBefore);
            leaderSeen = leaderBefore;
            leaderChanged = now - 2 * ToggleWindow;
        }

        // Command blocks the hook fills: 1-3, and Six Person's 4-5 (players 5-6, or character choice). Only when Six Person has moved the blocks into its own six-block memory: in the game's own memory the four blocks
        // are followed by the battle's heap pointers (0x12CFBE0...), which the battle frees when it ends - clearing
        // "blocks 4-5" there (the paused branch) cut those pointers and the game aborted at the victory pose.
        // Blocks 4-5 count only once a party member uses them: proof that they are there.
        static int blocks = 4;
        static readonly bool[] members = new bool[6];

        static int Blocks() { return blocks; }

        static void CountBlocks()   // once per battle frame
        {
            blocks = 4;
            if (!CharacterChoice.SixPerson || !Battle.SixBlocks()) return;
            Array.Clear(members, 0, members.Length);
            Battle.MarkMembers(members);
            if (members[5]) blocks = 6; else if (members[4]) blocks = 5;
        }

        // Six Person switches itself off on a game version it doesn't know, with nothing on screen to say so.
        static bool sixNoted;

        static void NoteSixPerson()
        {
            sixNoted = true;
            Plugin.Log.LogMessage(Battle.SixBlocks() ? "Six Person Battle Expansion is active: players 5 and 6 can play." :
                "Six Person Battle Expansion is installed but not active in this battle, so players 5 and 6 can't play. Its version " +
                "probably doesn't support this game version: look for an update.");
        }

        // The input player whose commands go into command block b: b itself, or another with character choice.
        static int InputOf(int b)
        {
            return route.InputOf(b);
        }

        // Somebody else plays a member now (character choice), or with another controller: its held buttons and combo history
        // start clean. The leader's block has just been filled by the game: that one frame of input is dropped.
        static readonly long[] playedBy = { -1, -1, -1, -1, -1, -1 };

        static void ChangedHands()
        {
            for (int b = 0; b < Blocks(); b++)
            {
                int p = InputOf(b);
                long who = (route.Person[b] + 1) * 8 + p + 1 + ((long)(p >= 0 ? route.Devices[p] : 0) << 8);
                if (who == playedBy[b]) continue;
                playedBy[b] = who;
                Native.Clear(Battle.CmdBlock(b), Rva.CmdSize);
                if (p > 0) { Native.Clear(pads[p], Rva.PadSize); Native.Clear(states[p], Rva.CmdSize); }
            }
        }

        // The command block played with the keyboard (Water's Edition's F6 Overlimit), -1 if none.
        static int KeyboardBlock()
        {
            int kb = route.Keyboard;
            if (kb < 0) return -1;
            for (int b = 0; b < Blocks(); b++) if (InputOf(b) == kb) return b;
            return -1;
        }

        // Builds player p's pad and runs the command builder on it with p's previous state, into command block `block`
        // (normally p's own); slot 0's pad and block are put back.
        static void RunPlayer(IntPtr obj, int p, int block)
        {
            IntPtr pad = Native.At(Rva.Pad), cmd0 = Battle.CmdBlock(0);
            BuildPad(obj, p);
            Native.Copy(pad, savedPad, Rva.PadSize);
            Native.Copy(cmd0, savedCmd, Rva.CmdSize);
            try
            {
                Native.Copy(pads[p], pad, Rva.PadSize);
                Native.Copy(states[p], cmd0, Rva.CmdSize);
                WaterInput.SetHeld(block, pads[p]);
                original(pads[p]);   // reads held/pressed via the pointer, the rest via the global pad
                Native.Copy(cmd0, states[p], Rva.CmdSize);
                Native.Copy(cmd0, Battle.CmdBlock(block), Rva.CmdSize);
            }
            finally
            {
                Native.Copy(savedCmd, cmd0, Rva.CmdSize);
                Native.Copy(savedPad, pad, Rva.PadSize);
            }
#if COOP_DEBUG
            ResearchTools.OnBattleSlot(p, pads[p], states[p]);
#endif
        }

        // ---- target switching for players 2-6 ----
        // The battle's target selection calls FUN_113EA0(actor) (Sites "TargetSwitchCall"), which reads left/right
        // from the one PSP pad - player 1's. That call goes through a small stub: while a player 2-6 is choosing a
        // target (SetTargetPad), it swaps their pad into the PSP pad for the call and puts player 1's back after.
        static IntPtr targetStub, targetOn, targetSrc;

        static void SetTargetPad(IntPtr pad)
        {
            if (targetStub == IntPtr.Zero) return;
            Marshal.WriteIntPtr(targetSrc, pad);
            Marshal.WriteByte(targetOn, (byte)(pad == IntPtr.Zero ? 0 : 1));
        }

        static void InstallTargetSwitch()
        {
            int site = Sites.Rva("TargetSwitchCall", 0);
            if (Marshal.ReadByte(Native.At(site)) != 0xE8) { Plugin.Log.LogError("Target switching for the other players: unexpected code"); return; }
            long fn = Native.Base + site + 5 + Marshal.ReadInt32(Native.At(site + 1));   // FUN_113EA0
            IntPtr region = Native.AllocNear(0x2000);
            if (region == IntPtr.Zero) { Plugin.Log.LogError("Target switching for the other players: no memory near the game module"); return; }
            long S = region.ToInt64(), padAbs = Native.Base + Rva.Pad;
            // The stub's data sits on its own page, away from the code: it is written every frame.
            targetOn = new IntPtr(S + 0x1000);
            targetSrc = new IntPtr(S + 0x1008);
            long saved = S + 0x1100;

            var c = new System.Collections.Generic.List<byte>();
            Func<long, int, byte[]> rel = (target, end) => BitConverter.GetBytes((int)(target - (S + end)));
            Action<long, long> copy = (to, from) =>   // lea rdi, [to] ; lea rsi, [from] ; mov ecx, PadSize ; rep movsb
            {
                c.AddRange(new byte[] { 0x48, 0x8D, 0x3D }); c.AddRange(rel(to, c.Count + 4));
                c.AddRange(new byte[] { 0x48, 0x8D, 0x35 }); c.AddRange(rel(from, c.Count + 4));
                c.Add(0xB9); c.AddRange(BitConverter.GetBytes(Rva.PadSize));
                c.AddRange(new byte[] { 0xF3, 0xA4 });
            };
            // cmp byte [rip+on], 0 ; je plain
            c.AddRange(new byte[] { 0x80, 0x3D }); c.AddRange(rel(targetOn.ToInt64(), c.Count + 5)); c.Add(0x00);
            int je = c.Count; c.AddRange(new byte[] { 0x0F, 0x84, 0, 0, 0, 0 });
            // push rsi ; push rdi ; push rbx ; push rcx ; sub rsp, 0x28   (keeps the stack 16-aligned for the call)
            c.AddRange(new byte[] { 0x56, 0x57, 0x53, 0x51, 0x48, 0x83, 0xEC, 0x28 });
            copy(saved, padAbs);                                                       // save player 1's pad
            // mov rsi, [rip+src] ; lea rdi, [pad] ; mov ecx, PadSize ; rep movsb      (their pad in)
            c.AddRange(new byte[] { 0x48, 0x8B, 0x35 }); c.AddRange(rel(targetSrc.ToInt64(), c.Count + 4));
            c.AddRange(new byte[] { 0x48, 0x8D, 0x3D }); c.AddRange(rel(padAbs, c.Count + 4));
            c.Add(0xB9); c.AddRange(BitConverter.GetBytes(Rva.PadSize));
            c.AddRange(new byte[] { 0xF3, 0xA4 });
            // mov rcx, [rsp+0x28] ; call FUN_113EA0 ; mov ebx, eax
            c.AddRange(new byte[] { 0x48, 0x8B, 0x4C, 0x24, 0x28 });
            c.Add(0xE8); c.AddRange(rel(fn, c.Count + 4));
            c.AddRange(new byte[] { 0x89, 0xC3 });
            copy(padAbs, saved);                                                       // player 1's pad back
            // mov eax, ebx ; add rsp, 0x28 ; pop rcx ; pop rbx ; pop rdi ; pop rsi ; ret
            c.AddRange(new byte[] { 0x89, 0xD8, 0x48, 0x83, 0xC4, 0x28, 0x59, 0x5B, 0x5F, 0x5E, 0xC3 });
            int plain = c.Count;
            c.Add(0xE9); c.AddRange(rel(fn, c.Count + 4));                              // plain: jmp FUN_113EA0
            var code = c.ToArray();
            BitConverter.GetBytes(plain - (je + 6)).CopyTo(code, je + 2);
            Marshal.Copy(code, 0, region, code.Length);
            Marshal.WriteByte(targetOn, 0);

            var call = new byte[5];
            call[0] = 0xE8;
            BitConverter.GetBytes((int)(S - (Native.Base + site + 5))).CopyTo(call, 1);
            if (Native.Write(site, call)) targetStub = region;
        }

        // Party slots whose actor is player-controlled this frame. With LiveModeSync, slots 2-4 also follow the
        // menu setting mid-battle (the battle copies modes only at its start) and go Auto while their player has
        // no controller - so a dropped Parsec guest's character keeps fighting on AI.
        static readonly bool[] wanted = new bool[6];   // per command block, filled every frame (the hook never runs re-entrantly)
        static readonly bool[] humans = new bool[6];   // command blocks the co-op camera keeps in view

        static void ControlledSlots()
        {
            for (int i = 0; i < wanted.Length; i++) wanted[i] = false;
            IntPtr actors = Battle.Actors();
            if (actors == IntPtr.Zero) return;
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                IntPtr a = Battle.ActorAt(actors, i);
                if (ChosenSlot(a)) continue;
                int slot = Battle.PartySlot(a);
                if (slot < 1) continue;
                byte ctrl = Marshal.ReadByte(a, Actor.Control);
                if (Settings.LiveModeSync.Value && ctrl <= 2)
                {
                    byte menu = Marshal.ReadByte(Native.At(Rva.SlotModes + slot));
                    byte want = route.Has[slot] && menu <= 2 ? menu : (byte)0;
                    if (want != ctrl)
                    {
                        Marshal.WriteByte(a, Actor.Control, want);
                        if (want == 0) ClearPlayer(slot);   // no stale held buttons when they come back
                        ctrl = want;
                    }
                }
                if (ctrl != 0) wanted[slot] = true;
            }
        }

        // Character choice: a member plays as human exactly when a person picked it and their input player has a
        // device (their mode in the menu if it isn't Auto, else Semi-Auto); every other member plays on Auto. Six
        // Person's members 5-6 are put back to Auto once nobody plays them. Returns false when the choice isn't routing
        // this battle (the normal rules apply) - except for members 5-6, which have no mode in the game's menus: without
        // the choice, players 5 and 6 play them the same way (Semi-Auto while their controller is there).
        static readonly bool[] forced = new bool[6];
        static volatile int leaderMode = -1;   // the leader's mode before character choice put it on Auto
        static float leaderSince = -1;

        // Main thread, every frame. The battle results copy every actor's mode back to the menu (FUN_84210), so a
        // leader that ended the battle on Auto for character choice would stay on Auto: once the battle is over and
        // that copy has written Auto, put the leader's own mode back. Given up after a minute (results never came).
        public static void LeaderAfterBattle(bool inBattle, float now)
        {
            if (inBattle || leaderMode < 0) { leaderSince = -1; return; }
            if (leaderSince < 0) leaderSince = now;
            IntPtr menu = Native.At(Rva.SlotModes);
            if (Marshal.ReadByte(menu) == 0)
            {
                Marshal.WriteByte(menu, (byte)leaderMode);
                Plugin.Log.LogMessage("Character choice: the leader's mode is back to " + (leaderMode == 1 ? "Semi-Auto" : "mode " + leaderMode) + " after the battle.");
                leaderMode = -1;
            }
            else if (now - leaderSince > 60f) leaderMode = -1;
        }

        static bool ChosenSlot(IntPtr a)
        {
            int block = Battle.BlockOf(a);
            if (!route.Routed)
            {
                if (block == 0 && leaderMode >= 0) { Marshal.WriteByte(a, Actor.Control, (byte)leaderMode); leaderMode = -1; }
                if (block < 4) return false;
            }
            if (block >= Blocks()) return true;
            if (block == 0)
            {
                // Nobody connected plays the leader: Auto until someone does (then its own mode back).
                byte now = Marshal.ReadByte(a, Actor.Control);
                if (route.LeaderAuto && now != 0 && now <= 2) { leaderMode = now; Marshal.WriteByte(a, Actor.Control, 0); }
                else if (!route.LeaderAuto && leaderMode >= 0) { Marshal.WriteByte(a, Actor.Control, (byte)leaderMode); leaderMode = -1; }
                return true;
            }
            if (block < 1) return true;
            byte ctrl = Marshal.ReadByte(a, Actor.Control);
            if (ctrl > 2) return true;
            int p = InputOf(block);
            byte want = 0;
            if (p > 0 && route.Has[p])
            {
                byte menu = block < 4 ? Marshal.ReadByte(Native.At(Rva.SlotModes + block)) : (byte)0;
                want = menu >= 1 && menu <= 2 ? menu : (byte)1;
            }
            if (want == 0 && !route.Routed && !forced[block]) return true;   // nobody plays 5-6 and we never took it over
            if (want != ctrl)
            {
                Marshal.WriteByte(a, Actor.Control, want);
                if (want == 0) { Native.Clear(Battle.CmdBlock(block), Rva.CmdSize); if (p > 0) Native.Clear(states[p], Rva.CmdSize); }
                else if (p > 0) { Native.Clear(pads[p], Rva.PadSize); Native.Clear(states[p], Rva.CmdSize); }
            }
            if (block >= 4) forced[block] = want != 0;
            wanted[block] = want != 0;
            return true;
        }

        static void ClearPlayer(int p)
        {
            Native.Clear(pads[p], Rva.PadSize);
            Native.Clear(states[p], Rva.CmdSize);
            Native.Clear(Battle.CmdBlock(p), Rva.CmdSize);
        }

        // FUN_19DBC0 reads player 1's slice of the input object; point the three slice starts at player p for the call.
        static void PointAt(IntPtr obj, int p, IntPtr remap, IntPtr buttons, IntPtr sticks)
        {
            Marshal.WriteIntPtr(obj, 0x18, new IntPtr(remap.ToInt64() + p * 0x1C * 24));
            Marshal.WriteIntPtr(obj, 0x30, new IntPtr(buttons.ToInt64() + p * 0xAE * 20));
            Marshal.WriteIntPtr(obj, 0x48, new IntPtr(sticks.ToInt64() + p * 2 * 20));
        }

        // ---- button -> action mapping for players 2-6 ----
        // The pad builder takes L2/R2/L3 (0x40000/0x80000/0x100000) from the player's action entries in the remap
        // table, which FUN_57AA0's second half fills from the physical buttons - for player 1 only, since the helper is
        // kept to player 1 (its first half's global latches spin the camera; running just the second half for others
        // spun it too). So the other players had no L2/R2/L3 in battle (Water's Edition's Overlimit, Artesphere pages). While
        // their pad is built, MapButtons fills their action entries the same way and the slice is put back after.
        // The mapping list (pointers to {int action; vector<int> buttons}) is found from the helper's code:
        // "imul r15d, r12d, 0xAE ; lea rbx, [list] ; lea r9, [list end]".
        const int RemapSlice = 0x1C * 24, Buttons = 0xAE, ButtonSize = 20;
        static long mapFirst, mapEnd;
        static IntPtr remapSaved;

        static void FindButtonMap()
        {
            try
            {
                int g = Sites.Rva("LatchGuard", 0);
                byte[] imul = { 0x45, 0x69, 0xFC, 0xAE, 0x00, 0x00, 0x00 };
                for (int a = g + 0x40; a < g + 0x200; a++)
                {
                    if (!Native.Matches(a, imul)) continue;
                    if (!Native.Matches(a + 7, new byte[] { 0x48, 0x8D, 0x1D }) || !Native.Matches(a + 14, new byte[] { 0x4C, 0x8D, 0x0D })) break;
                    long first = Native.Base + a + 14 + Marshal.ReadInt32(Native.At(a + 10));
                    long end = Native.Base + a + 21 + Marshal.ReadInt32(Native.At(a + 17));
                    if (end <= first || end - first > 64 * 8) break;
                    mapFirst = first; mapEnd = end;
                    remapSaved = Native.Alloc(RemapSlice);
                    return;
                }
                Plugin.Log.LogInfo("Button mapping list not found: players 2-6 have no L2/R2/L3 in battle.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Button mapping: " + e.Message); }
        }

        static void MapButtons(IntPtr remap, IntPtr buttons)
        {
            for (long e = mapFirst; e < mapEnd; e += 8)
            {
                IntPtr o = Marshal.ReadIntPtr(new IntPtr(e));
                if (o == IntPtr.Zero) continue;
                int action = Marshal.ReadInt32(o);
                if (action < 0 || action >= 0x1C) continue;
                long b = Marshal.ReadIntPtr(o, 8).ToInt64(), bEnd = Marshal.ReadIntPtr(o, 0x10).ToInt64();
                if (bEnd < b || bEnd - b > 64 * 4) continue;
                byte held = 0, pressed = 0, released = 0;
                for (long q = b; q < bEnd; q += 4)
                {
                    int id = Marshal.ReadInt32(new IntPtr(q));
                    if (id < 0 || id >= Buttons) continue;
                    IntPtr be = new IntPtr(buttons.ToInt64() + id * ButtonSize);
                    held |= Marshal.ReadByte(be); pressed |= Marshal.ReadByte(be, 1); released |= Marshal.ReadByte(be, 2);
                }
                IntPtr entry = new IntPtr(remap.ToInt64() + action * 24);
                Marshal.WriteByte(entry, 0, (byte)(held != 0 ? 1 : 0));
                Marshal.WriteByte(entry, 1, (byte)(pressed != 0 ? 1 : 0));
                Marshal.WriteByte(entry, 2, (byte)(released != 0 ? 1 : 0));
            }
        }

        static void BuildPad(IntPtr obj, int p)
        {
            IntPtr remap = Marshal.ReadIntPtr(obj, 0x18), buttons = Marshal.ReadIntPtr(obj, 0x30), sticks = Marshal.ReadIntPtr(obj, 0x48);
            bool mapped = false;
            IntPtr mine = IntPtr.Zero;
            try
            {
                PointAt(obj, p, remap, buttons, sticks);
                mine = Marshal.ReadIntPtr(obj, 0x18);
                if (mapFirst != 0 && remapSaved != IntPtr.Zero)
                {
                    Native.Copy(mine, remapSaved, RemapSlice);
                    mapped = true;
                    MapButtons(mine, Marshal.ReadIntPtr(obj, 0x30));
                }
                buildPad(pads[p], 1, 0);
            }
            finally
            {
                if (mapped) Native.Copy(remapSaved, mine, RemapSlice);
                Marshal.WriteIntPtr(obj, 0x18, remap);
                Marshal.WriteIntPtr(obj, 0x30, buttons);
                Marshal.WriteIntPtr(obj, 0x48, sticks);
            }
        }
    }
}
