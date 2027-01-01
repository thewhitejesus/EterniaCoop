// Co-op camera: in battles with two or more human players, the battle camera centres between the party's characters and
// zooms out as they spread apart (back in as they come together), easing smoothly - so nobody fights off-screen.
//
// The game's normal battle camera (FUN_D2C80) loads the followed actor's x (Sites "CamTargetX": movzx ecx, word
// [actor+0x10]) and passes it to the scroll function FUN_D6420, which clamps to the field using the current zoom;
// then it copies the zoom setting (Rva.CamZoom, 0x200 closest .. 0x29C farthest) to the zoom target when the camera
// mode (Rva.CamMode) is 0. That one 5-byte load becomes a call to a small stub: the original load, then - while the
// mod has a centre for this frame - our x instead. The manual pan path (hold Square in the battle menu) and scripted
// cameras (spells, mystic artes: mode >= 2) never reach it. Everything else - clamping, rendering - stays the game's.
//
// Knocked-out characters (kind 2) aren't framed: with player 1's character down the camera follows the others.
// Standing enemies (kind 1, side 1) are framed in the room the zoom limit leaves around the party, never at its cost.
// Closing the battle menu or coming back from its submenus snaps the camera to the leader (actor 0) before it eases
// back; while we steer, that snap is undone (GuardSnap), so the camera stays where it was.
using System;
using System.Runtime.InteropServices;

namespace EterniaCoop
{
    static class CoopCamera
    {
        // Zoom: 0x200 = the game's closest. FUN_D6420's clamp shows the relation: at zoom z the view is
        // 320 + 2 * (z - 0x200) / 3 PS1 pixels wide, and the field is 0x160 + 320 = 672 wide (the camera centre ranges
        // over 0..0x160 at zoom 0x200). The game's own limit (manual zoom) is 0x29C, a 424-pixel view; 0x410 shows
        // the whole field.
        const short ZoomMin = 0x200, ZoomFullField = 0x410, ZoomNoBand = 720;
        const float Edge = 40f;            // room kept beyond the outermost players, PS1 pixels
        const float DeadZone = 6f;         // ignore spread changes smaller than this (no twitching), PS1 pixels
        const float LeadMax = 20f;         // look-ahead cap, PS1 pixels
        const int SnapLimit = 32;          // PS1 pixels per frame; the camera itself never moves this fast

        internal static float ViewWidth(float z) { return 320f + 2f * (z - ZoomMin) / 3f; }
        static float ZoomFor(float width) { return ZoomMin + 1.5f * (width - 320f); }

        public static int HumanPlayers;   // human players in the current battle
        // The co-op camera wants the battle (two or more players, or one playing someone other than the leader):
        // Water's Edition's camera hands over to it then (WaterCompat).
        public static volatile bool Steering;
        static IntPtr stub, active, centre;   // stub data: active (byte), centre x (ushort, world units = 1/16 px)
        static bool installed;
        static long lastActors;
        static int lastTick;       // Environment.TickCount of the last battle frame (paused ones too)
        static bool lastPaused;    // that frame was paused (battle menu)
        static float zoom, x, baseZoom, zoomVel, xVel, lastSpread, zoomInWait, lastMid, leadVel;
        static bool tracking, resume, haveScroll;
        static short lastScroll;   // the camera's position on the previous frame
#if COOP_DEBUG
        static long victoryLog;
#endif
        static short written;      // the zoom we last wrote into the game's setting (0: none / handed back)

        // FUN_D6420, the game's own scroll function (x -> clamped scroll), called right after CamTargetX.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate short ScrollFn(int x);
        static ScrollFn scrollFor;
        // The zoom target (short) the shown zoom eases toward: the game copies the zoom setting into it in camera mode 0
        // ("mov [rip+target], ax" a few instructions after CamTargetX); spells set it themselves in their camera modes.
        static IntPtr zoomTarget;
        static int battleFrames;
        static bool won;           // this battle's last enemy fell: the camera is the game's until the next battle   // battle frames since this battle began (its first seconds are its intro)

        // Critically damped spring (no overshoot, no snap): moves value toward target, settling in about smoothTime
        // seconds. One step per battle frame (60 fps).
        static float Spring(float value, float target, ref float velocity, float smoothTime)
        {
            const float dt = 1f / 60f;
            float omega = 2f / smoothTime, k = omega * dt;
            float exp = 1f / (1f + k + 0.48f * k * k + 0.235f * k * k * k);
            float change = value - target;
            float temp = (velocity + omega * change) * dt;
            velocity = (velocity - omega * temp) * exp;
            return target + (change + temp) * exp;
        }

        // Once, at the first battle frame (CoopBattleInput.PatchBattleFunction); Features.Camera has checked the sites.
        public static void Install()
        {
            if (installed || !Features.Camera) return;
            int site = Sites.Rva("CamTargetX", 0);
            // The load, then the call to FUN_D6420 right after it.
            if (!Native.Matches(site, new byte[] { 0x0F, 0xB7, 0x4C, 0x1A, 0x10 }) || Marshal.ReadByte(Native.At(site + 5)) != 0xE8)
            { Plugin.Log.LogError("Co-op camera: unexpected code, not installed"); return; }
            int scrollRva = site + 10 + Marshal.ReadInt32(Native.At(site + 6));
            // After the call: mov [CamScroll], ax ; cmp r10b, 1 ; jae ; movzx eax, word [CamZoom] ; mov [target], ax
            for (int a = site + 10; a < site + 0x40 && zoomTarget == IntPtr.Zero; a++)
                if (Native.Matches(a, new byte[] { 0x0F, 0xB7, 0x05 }) && Native.Matches(a + 7, new byte[] { 0x66, 0x89, 0x05 }) &&
                    a + 7 + Marshal.ReadInt32(Native.At(a + 3)) == Rva.CamZoom)
                    zoomTarget = Native.At(a + 14 + Marshal.ReadInt32(Native.At(a + 10)));
            if (zoomTarget == IntPtr.Zero) Plugin.Log.LogInfo("Co-op camera: zoom target not found; spells keep their own camera.");
            scrollFor = (ScrollFn)Marshal.GetDelegateForFunctionPointer(Native.At(scrollRva), typeof(ScrollFn));
            stub = Native.AllocNear(0x2000);
            if (stub == IntPtr.Zero) { Plugin.Log.LogError("Co-op camera: no memory near the game module"); return; }
            // The stub's data sits on its own page, away from the code: it is written every frame.
            active = new IntPtr(stub.ToInt64() + 0x1000);
            centre = new IntPtr(stub.ToInt64() + 0x1002);

            // stub: movzx ecx, word [rdx+rbx+0x10]   ; the original load
            //       cmp byte [rip+active], 0
            //       je done
            //       movzx ecx, word [rip+centre]
            // done: ret
            var code = new byte[]
            {
                0x0F, 0xB7, 0x4C, 0x1A, 0x10,
                0x80, 0x3D, 0, 0, 0, 0, 0x00,
                0x74, 0x07,
                0x0F, 0xB7, 0x0D, 0, 0, 0, 0,
                0xC3,
            };
            BitConverter.GetBytes((int)(active.ToInt64() - (stub.ToInt64() + 12))).CopyTo(code, 7);   // rip after cmp = +12
            BitConverter.GetBytes((int)(centre.ToInt64() - (stub.ToInt64() + 21))).CopyTo(code, 17);   // rip after movzx = +21
            Marshal.Copy(code, 0, stub, code.Length);
            Marshal.WriteByte(active, 0);

            long rel = stub.ToInt64() - (Native.Base + site + 5);
            if (rel < int.MinValue || rel > int.MaxValue) { Plugin.Log.LogError("Co-op camera: stub out of reach"); return; }
            var call = new byte[5];
            call[0] = 0xE8;
            BitConverter.GetBytes((int)rel).CopyTo(call, 1);
            if (!Native.Write(site, call)) { Features.Camera = false; return; }
            installed = true;
            Plugin.Log.LogMessage("Co-op camera installed.");
        }

        static bool EnemyStanding(IntPtr actors)
        {
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                IntPtr a = Battle.ActorAt(actors, i);
                if (Marshal.ReadInt16(a, Actor.Kind) == 1 && Marshal.ReadByte(a, Actor.Side) != 0) return true;
            }
            return false;
        }

        // Battle thread, every frame while the battle menu is open (the camera isn't steered then, but it still moves).
        public static void Paused() { if (installed) { lastTick = Environment.TickCount; lastPaused = true; GuardSnap(); } }

        // Undoes the menu's snap to the leader (see the top). Only a jump of more than SnapLimit that lands on the
        // leader's spot (within one easing step) counts: the camera showing a spell's target, easing and the menu's
        // manual pan (hold Square, about 8-12 pixels a frame) pass untouched.
        static void GuardSnap()
        {
            short now = Marshal.ReadInt16(Native.At(Rva.CamScrollNow));
            if (haveScroll && Marshal.ReadByte(active) != 0 && Math.Abs(now - lastScroll) > SnapLimit && OnLeader(now))
            {
                Marshal.WriteInt16(Native.At(Rva.CamScrollNow), lastScroll);
                Marshal.WriteInt16(Native.At(Rva.CamScroll), lastScroll);
                now = lastScroll;
            }
            lastScroll = now;
            haveScroll = true;
        }

        static bool OnLeader(short now)
        {
            IntPtr actors = Battle.Actors();
            if (actors == IntPtr.Zero || scrollFor == null) return false;
            int leaderScroll = scrollFor(Marshal.ReadInt16(actors, Actor.X) & 0xFFFF);
            return Math.Abs(now - leaderScroll) <= 16;   // resuming, the camera has already eased one step from there
        }

        // Battle thread, every battle frame, before the game's camera code runs.
        public static void Update(bool[] humanSlots)
        {
            if (!installed) return;
            IntPtr actors = Battle.Actors();
            if (actors == IntPtr.Zero) { Marshal.WriteByte(active, 0); return; }

            // New battle: start from the game's own camera. The game keeps the actor list at the same address from battle to
            // battle (1.9.6 kept the camera handed back to the game after the first win - reported by CycloBig69), so a new
            // battle is also: enemies standing again after a win, or battle frames resuming after 3 s without any when
            // the last one wasn't paused (a retried battle, or one after a fled/lost one). A battle submenu (Formation)
            // stops the battle frames too, but it's reached from the battle menu: paused frames came last.
            int tick = Environment.TickCount;
            bool gap = unchecked(tick - lastTick) > 3000 && !lastPaused;
            lastTick = tick;
            lastPaused = false;
            bool fresh = actors.ToInt64() != lastActors || (won && EnemyStanding(actors)) || gap;
            if (fresh)
            {
#if COOP_DEBUG
                Plugin.Log.LogInfo("Camera: new battle, actors 0x" + actors.ToInt64().ToString("X") +
                    (actors.ToInt64() == lastActors ? (gap ? " (same list, after a pause in battle frames)" : " (same list, enemies standing after a win)") : ""));
#endif
                lastActors = actors.ToInt64();
                battleFrames = 0;
                won = false;
                tracking = false;
                haveScroll = false;
                Marshal.WriteByte(active, 0);
                // The game's own zoom setting, never one we left behind: a battle that ended while we had it zoomed out
                // (fled, or ended in a way we didn't see) must not make the next one start there.
                short setting = Marshal.ReadInt16(Native.At(Rva.CamZoom));
                if (written != 0 && setting == written && setting != (short)Math.Round(baseZoom))
                {
                    setting = (short)Math.Round(baseZoom);
                    Marshal.WriteInt16(Native.At(Rva.CamZoom), setting);
                }
                written = 0;
                baseZoom = zoom = setting;
            }

            // Won: no enemy standing. The victory pose and results screen are drawn with the zoom setting, so give the
            // game its own zoom back at once (zoomed out, the party was drawn small and high above its shadows and the
            // extended ground showed at the sides).
            bool handBack = true;
#if COOP_DEBUG
            handBack = !UncropProbe.SkipVictoryZoom.Value;
#endif
            if (won)
            {
                // The victory pose puts the party back into formation around the leader (actor 0, whom the game's camera
                // follows), wherever the fight ended. A centre frozen at the last kill - often far right, where the
                // enemies were - left the pose off screen (TenshioftheRain: "goes farther to the right with every
                // battle"). Ease toward the leader instead: no jump, and the pose ends up framed as in the game.
                int c = Marshal.ReadInt16(centre), poseX = Marshal.ReadInt16(actors, Actor.X);
                int step = (poseX - c) / 4;
                Marshal.WriteInt16(centre, (short)(Math.Abs(poseX - c) < 16 ? poseX : c + step));
                // Won by a spell: its camera (mode 1) goes on driving the zoom and undid the one-time hand-back - the
                // victory began zoomed out for a second or two (with Uncrop, the green flicker 1.9.6 fixed). Keep the
                // game's zoom while it plays; the victory pose's own scripted camera (mode 2+) is left alone.
                if (Marshal.ReadByte(Native.At(Rva.CamMode)) == 1)
                {
                    short z = (short)Math.Round(baseZoom);
                    if (zoomTarget != IntPtr.Zero) Marshal.WriteInt16(zoomTarget, z);
                    Marshal.WriteInt16(Native.At(Rva.ZoomNow), z);
                }
#if COOP_DEBUG
                long ts = System.Diagnostics.Stopwatch.GetTimestamp();
                if (ts - victoryLog > System.Diagnostics.Stopwatch.Frequency)
                {
                    victoryLog = ts;
                    Plugin.Log.LogInfo("Victory: active " + Marshal.ReadByte(active) + " centre " + Marshal.ReadInt16(centre) / 16 +
                        " leader x " + Marshal.ReadInt16(actors, Actor.X) / 16 + " scroll " + Marshal.ReadInt16(Native.At(Rva.CamScrollNow)) +
                        " -> " + Marshal.ReadInt16(Native.At(Rva.CamScroll)) + " mode " + Marshal.ReadByte(Native.At(Rva.CamMode)) +
                        " zoom " + Marshal.ReadInt16(Native.At(Rva.ZoomNow)));
                }
#endif
                return;
            }
            if (handBack && tracking && !EnemyStanding(actors))
            {
                // The centre stays where it is (active): handing the position to the game made it jump to the leader
                // for a moment before the victory pose. The victory's own camera (mode 2) isn't touched (won).
                won = true;
                Marshal.WriteInt16(Native.At(Rva.CamZoom), (short)Math.Round(baseZoom));
                // At once, not eased: the victory runs in slow motion (a few battle frames a second), so easing back
                // left the victory zoomed out for about two seconds - drawn by Uncrop as its results screen, with the
                // ground past the picture flickering green at the sides.
                if (zoomTarget != IntPtr.Zero) Marshal.WriteInt16(zoomTarget, (short)Math.Round(baseZoom));
                Marshal.WriteInt16(Native.At(Rva.ZoomNow), (short)Math.Round(baseZoom));
                zoom = baseZoom; zoomVel = 0; tracking = false; resume = true; written = 0;
                return;
            }

            battleFrames++;
            GuardSnap();
#if COOP_DEBUG
            CameraDiag.Frame(actors, Marshal.ReadByte(active) != 0);
#endif

            // A spell's or arte's own camera (mode 1: it sets the zoom; 2+: the zoom and the position). Some zoom in close on
            // one character (Nurse, Eternal Hammer - reported by TenshioftheRain), leaving the other players off screen:
            // with CoopCameraDuringSpells the co-op camera keeps framing everyone, the spell only zooming out further.
            // Not in the battle's first 4 seconds: its intro is a scripted camera too.
            byte mode = Marshal.ReadByte(Native.At(Rva.CamMode));
            bool spell = mode != 0 && Settings.CoopCameraDuringSpells.Value && zoomTarget != IntPtr.Zero && battleFrames > 240 &&
                EnemyStanding(actors);
            bool enabled = Settings.CoopCamera.Value && (mode == 0 || spell) &&
                (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) == 0;
            // Frame every party character still standing (kind 1), AI-controlled ones too, or with CoopCameraFrameParty off
            // only the human players' - as long as two or more people are playing. If player 1's character is down,
            // follow the others.
            int players = 0;
            for (int p = 0; p < humanSlots.Length; p++) if (humanSlots[p]) players++;
            HumanPlayers = players;
            // One player, but not on the leader (character choice left the leader on Auto, or it's someone else's
            // seat): the game's camera would follow the leader, so the co-op camera follows that player instead.
            bool oneOffLeader = players == 1 && humanSlots.Length > 0 && !humanSlots[0];
            Steering = players >= 2 || oneOffLeader;
            bool frameParty = Settings.CoopCameraFrameParty.Value;
            int min = int.MaxValue, max = int.MinValue, humans = 0, leaderX = 0;
            int hMin = int.MaxValue, hMax = int.MinValue, anchorSlot = int.MaxValue;   // the characters people play
            bool leaderUp = false;
            if (enabled && Steering)
                for (int i = 0; i < Rva.ActorCount; i++)
                {
                    IntPtr a = Battle.ActorAt(actors, i);
                    if (Marshal.ReadInt16(a, Actor.Kind) != 1 || Marshal.ReadByte(a, Actor.Side) != 0 ||
                        Marshal.ReadIntPtr(a, Actor.CmdBlock) == IntPtr.Zero) continue;
                    int slot = Battle.BlockOf(a);   // 4-5: Six Person Battle Expansion's, played by someone only with character choice
                    if (!frameParty && (slot < 0 || slot >= humanSlots.Length || !humanSlots[slot])) continue;
                    int ax = Marshal.ReadInt16(a, Actor.X);
                    if (ax < min) min = ax;
                    if (ax > max) max = ax;
                    // The anchor kept in view when not everyone fits: the first character a person plays (player 1's,
                    // or with character choice whoever is first - not a leader left on Auto).
                    bool played = slot >= 0 && slot < humanSlots.Length && humanSlots[slot];
                    if (played)
                    {
                        if (ax < hMin) hMin = ax;
                        if (ax > hMax) hMax = ax;
                        if (slot < anchorSlot) { anchorSlot = slot; leaderX = ax; leaderUp = true; }
                    }
                    humans++;
                }

            // Standing enemies too (CoopCameraFrameEnemies), but only as far as the zoom limit leaves room around the
            // party: the party always fits first, and the room left over is shared between the two sides.
            int partyMin = min, partyMax = max;
            float limit = Math.Max(ZoomMin, Math.Min(ZoomFullField, Settings.CoopCameraMaxZoom.Value));
            // Past ZoomNoBand the view reaches below the battle picture: only while the ground there can be continued.
            if (!BattleGround.Usable) limit = Math.Min(limit, ZoomNoBand);
            // Only if Uncrop's battle view couldn't be patched to keep zoomed-out frames as battle scene (UncropCompat).
            if (UncropCompat.LimitZoom) limit = Math.Min(limit, BattleGround.ZoomGameMax);
            // The whole party doesn't fit even at the limit (e.g. a stage whose ground can't be extended): frame the
            // characters people play, and the AI ones only as far as there is room.
            // Continuous: the players first, then as much of the AI characters on either side as the room left allows (as
            // for enemies) - switching between the two framings made the camera whip as the players crossed over.
            float fit = (ViewWidth(limit) - 2 * Edge) * 16f;
            if (frameParty && hMin <= hMax && max - min > fit)
            {
                float spare = Math.Max(0f, fit - (hMax - hMin));
                float left = Math.Max(0, hMin - min), right = Math.Max(0, max - hMax);
                float takeLeft = Math.Min(left, Math.Max(spare / 2f, spare - right));
                float takeRight = Math.Min(right, spare - takeLeft);
                min = hMin - (int)takeLeft; max = hMax + (int)takeRight;
                partyMin = min; partyMax = max;
            }
            if (humans >= 1 && Settings.CoopCameraFrameEnemies.Value)
            {
                int foeMin = int.MaxValue, foeMax = int.MinValue;
                for (int i = 0; i < Rva.ActorCount; i++)
                {
                    IntPtr a = Battle.ActorAt(actors, i);
                    if (Marshal.ReadInt16(a, Actor.Kind) != 1 || Marshal.ReadByte(a, Actor.Side) == 0) continue;
                    int ax = Marshal.ReadInt16(a, Actor.X);
                    if (ax < foeMin) foeMin = ax;
                    if (ax > foeMax) foeMax = ax;
                }
                if (foeMin <= foeMax)
                {
                    float spare = Math.Max(0f, (ViewWidth(limit) - 2 * Edge) * 16f - (max - min));   // world units
                    float left = Math.Max(0, min - foeMin), right = Math.Max(0, foeMax - max);
                    float takeLeft = Math.Min(left, Math.Max(spare / 2f, spare - right));
                    float takeRight = Math.Min(right, spare - takeLeft);
                    min -= (int)takeLeft;
                    max += (int)takeRight;
                }
            }

            if (humans < 1)
            {
                // One player, everyone down, or a scripted / paused camera: the game's camera. Ease a zoom we changed back first.
                // When we take over again, start from wherever the camera is by then (no jump back after a spell).
                Marshal.WriteByte(active, 0);
                resume = true;
                if (tracking && enabled)
                {
                    zoom = Spring(zoom, baseZoom, ref zoomVel, 0.5f);
                    if (Math.Abs(zoom - baseZoom) < 0.5f) { zoom = baseZoom; tracking = false; }
                    written = (short)Math.Round(zoom);
                    Marshal.WriteInt16(Native.At(Rva.CamZoom), written);
                    if (!tracking) written = 0;
                }
                return;
            }

            float rawMid = (min + max) / 2f, partyMid = (partyMin + partyMax) / 2f;
            if (!tracking || resume)
            {
                // Pick up the camera where it actually is (the game's scroll: -(x >> 4)), so taking over - at the
                // start, after a spell's camera, when a second player joins - glides instead of jumping.
                x = -Marshal.ReadInt16(Native.At(Rva.CamScroll)) * 16f + 8f;
                xVel = 0; lastMid = partyMid; leadVel = 0;
                if (!tracking) { zoom = Marshal.ReadInt16(Native.At(Rva.CamZoom)); zoomVel = 0; lastSpread = (max - min) / 16f; }
                tracking = true; resume = false;
            }

            // Look-ahead: when the players move together, lead a little in that direction (capped, smoothed). Only the
            // party's movement counts, not the enemies'.
            leadVel += ((partyMid - lastMid) * 60f - leadVel) * 0.1f;   // world units per second
            lastMid = partyMid;
            float lead = Math.Max(-LeadMax * 16f, Math.Min(LeadMax * 16f, leadVel * 0.25f));

            // Zoom to fit everyone (plus Edge on both sides), within the allowed range; small spread changes ignored.
            float spread = (max - min) / 16f;
            if (Math.Abs(spread - lastSpread) > DeadZone) lastSpread = spread;
            float wantZoom = Math.Max(baseZoom, Math.Min(limit, ZoomFor(lastSpread + 2 * Edge)));

            // Centre between them. If they can't all fit even at the limit, keep player 1's character in view
            // instead of centring on empty ground between characters who are both off-screen.
            float mid = rawMid + lead;
            float halfView = ViewWidth(Math.Min(limit, Math.Max(zoom, wantZoom))) / 2f * 16f;   // world units
            float room = halfView - Edge * 16f;
            // Never let the lead (or a too-wide spread) push anyone out: keep the party in reach, player 1 above all
            // (enemies only ever get the room the party leaves).
            mid = Math.Max(max - room, Math.Min(min + room, mid));
            mid = Math.Max(partyMax - room, Math.Min(partyMin + room, mid));
            if (leaderUp && Math.Abs(leaderX - mid) > room) mid = leaderX + (mid > leaderX ? room : -room);

            // Zoom out promptly (nobody slips off screen), zoom back in slowly and only after the players have stayed
            // together for a moment - so the camera doesn't breathe in and out with every step.
            x = Spring(x, mid, ref xVel, 0.35f);
            if (wantZoom >= zoom - 1f) { zoomInWait = 0.5f; zoom = Spring(zoom, wantZoom, ref zoomVel, 0.4f); }
            else if (zoomInWait > 0f) { zoomInWait -= 1f / 60f; zoom = Spring(zoom, zoom, ref zoomVel, 0.4f); }
            else zoom = Spring(zoom, wantZoom, ref zoomVel, 0.9f);
            Marshal.WriteInt16(centre, (short)Math.Round(x));
            Marshal.WriteByte(active, 1);
            written = (short)Math.Round(zoom);
            Marshal.WriteInt16(Native.At(Rva.CamZoom), written);
            if (spell)
            {
                // The game doesn't copy the setting into the zoom target in these modes, nor (2+) aim at our centre.
                short target = Marshal.ReadInt16(zoomTarget);
                if (target < written) Marshal.WriteInt16(zoomTarget, written);
                if (mode >= 2 && scrollFor != null) Marshal.WriteInt16(Native.At(Rva.CamScroll), scrollFor((int)Math.Round(x) & 0xFFFF));
            }
        }
    }
}
