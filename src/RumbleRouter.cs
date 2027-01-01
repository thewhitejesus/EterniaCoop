// Per-player rumble (PS1: each DualShock rumbled for its own character).
// FUN_8E320(type, flags, hit, attacker, victim) applies a hit. At its end it requests rumble (strength 0.6, 6 frames)
// when rumble is on in the game's options and the attacker - else the victim - is the party character in command
// block 0 (actor+0x56 = block index): player 1's. The other players' characters never get one. We leave player
// 1's to the game and apply the same rule to the other blocks, on that player's own controller.
using System;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace EterniaCoop
{
    static class RumbleRouter
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void HitFn(int type, uint flags, IntPtr hit, IntPtr attacker, IntPtr victim);

        static HitFn original;
        static readonly float[] pending = new float[Players.Max], until = new float[Players.Max];

        // Features.Rumble has checked the function and the addresses this uses.
        public static void Install()
        {
            if (original != null || Native.Base == 0) return;
            original = NativeHook.Install<HitFn>(Rva.ApplyHit, Hook, "Per-player rumble");
            Plugin.Log.LogMessage("Per-player rumble hooked.");
        }

        const float Strength = 0.6f;   // the game's own (0x3F19999A, checked by Features.Rumble)

        // Battle thread: decide only; the controllers are driven from Update.
        static void Hook(int type, uint flags, IntPtr hit, IntPtr attacker, IntPtr victim)
        {
            // The game skips the whole hit while the battle is paused, rumble included.
            bool applies = Marshal.ReadByte(Native.At(Rva.BattleFlags)) == 0;
            original(type, flags, hit, attacker, victim);   // player 1's rumble stays the game's
            if (!applies) return;
            try
            {
                IntPtr options = Marshal.ReadIntPtr(Native.At(Rva.GameOptions));
                if (options == IntPtr.Zero || Marshal.ReadByte(options, 0x21) == 0) return;   // rumble off in the options
                // Same priority as the game: the attacker if a party member hit, else the victim.
                // Character choice: the block's input player (a 5th/6th member's too), whose devices are its player's.
                var route = CharacterChoice.Now;
                int block = attacker != IntPtr.Zero ? Battle.BlockOf(attacker) : -1;
                if (block < 0 && victim != IntPtr.Zero) block = Battle.BlockOf(victim);
                int slot = block == 0 ? 0 : route.InputOf(block);
                if (slot >= 1 && slot < Players.Max && route.Has[slot]) pending[slot] = Strength;
#if COOP_DEBUG
                if (block >= 0 && block < 6 && slot >= 0 && slot < Players.Max) debugHits[block * Players.Max + slot]++;
#endif
            }
            catch { }
        }

        static System.Reflection.MethodInfo setVibration, stopVibration;   // UgxInputManager's, looked up once
#if COOP_DEBUG
        // Hits that asked for rumble, by command block and the input player it went to (block * Max + input); input 0 is
        // the game's own rumble (player 1's controller, or the leader's chooser with character choice).
        static readonly int[] debugHits = new int[6 * Players.Max];
        static float debugNext;
#endif

        // Main thread, every frame.
        public static void Update(float seconds)
        {
            if (Players.InputManager == null) return;
#if COOP_DEBUG
            if (Time.unscaledTime >= debugNext)
            {
                debugNext = Time.unscaledTime + 5f;
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < debugHits.Length; i++)
                    if (debugHits[i] > 0) { sb.Append(" block ").Append(i / Players.Max).Append("->input ").Append(i % Players.Max).Append(" x").Append(debugHits[i]); debugHits[i] = 0; }
                if (sb.Length > 0) Plugin.Log.LogInfo("Rumble (5 s):" + sb + "; devices " + string.Join(",", System.Array.ConvertAll(Players.HasDevice, d => d ? "1" : "0")));
            }
#endif
            for (int p = 1; p < Players.Max; p++)
            {
                // Taken in one step: a hit from the battle thread meanwhile stays for the next frame.
                float strength = System.Threading.Interlocked.Exchange(ref pending[p], 0f);
                if (strength > 0)
                {
                    if (setVibration == null)
                        setVibration = AccessTools.Method(Players.InputManager.GetType(), "SetVibration", new[] { typeof(float), typeof(int) });
                    setVibration.Invoke(Players.InputManager, new object[] { strength, p });
                    until[p] = Time.unscaledTime + seconds;
                }
                else if (until[p] > 0 && Time.unscaledTime >= until[p])
                {
                    if (stopVibration == null)
                        stopVibration = AccessTools.Method(Players.InputManager.GetType(), "StopVibration", new[] { typeof(int) });
                    stopVibration.Invoke(Players.InputManager, new object[] { p });
                    until[p] = 0;
                }
            }
        }
    }
}
