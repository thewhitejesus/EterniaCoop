// Debug build only: [Debug] BotPlayers = n adds n virtual gamepads that play on their own, so co-op can be tested with
// more players than there are people. In battle they run back and forth across the field (in opposite directions),
// tapping attack and arte, now and then L3, L2 and R2; while the battle is paused they let go, so they never touch a menu.
// [Debug] BotDropCycle = true unplugs one bot for 8 s of every 24 while a battle's actors exist, and plugs it back in as
// a new device of the same name - like a wireless controller sleeping or a Parsec guest dropping. They take turns:
// players 5, 6, 2.
// [Debug] BotTargets = true has the bots take turns holding the target button (RB) for 2 s of every 5, tapping right
// twice and left once: the log says whose turn it is, who the game lets choose and which actor they aim at.
#if COOP_DEBUG
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EterniaCoop
{
    static class BotPlayers
    {
        const float RunSeconds = 6f, AttackEvery = 0.8f, ArteEvery = 3.5f, TapSeconds = 0.1f;
        static readonly int[] PlayerOfBot = { 1, 3, 4, 5, 2 };   // bots 1-5: players 2, 4, 5, 6, 3
        static ConfigEntry<int> count;
        static ConfigEntry<bool> dropCycle, targets;
        static readonly int[] DropTurns = { 2, 3, 0 };   // bots 3, 4, 1: players 5, 6, 2
        static int rejoined = -1;
        static float letGoUntil;
        static int dropped = -1;   // the bot unplugged now
        public static bool Aiming { get; private set; }   // a bot holds the target button
        static int lastBlock = -1, lastTarget = -1;
        static readonly List<Gamepad> pads = new List<Gamepad>();

        public static void Bind(ConfigFile c)
        {
            count = c.Bind("Debug", "BotPlayers", 0, "Virtual gamepads that play battles on their own, for testing. Debug build only.");
            dropCycle = c.Bind("Debug", "BotDropCycle", false, "In battle, unplug a bot (players 5, 6, 2 in turn) for 8 s of every 24, then plug it back in. Debug build only.");
            targets = c.Bind("Debug", "BotTargets", false, "The bots take turns switching targets in battle. Debug build only.");
        }

        public static void Update()
        {
            if (count == null || count.Value <= 0 || Native.Base == 0) return;
            while (pads.Count < count.Value && pads.Count < PlayerOfBot.Length)
            {
                var pad = InputSystem.AddDevice<Gamepad>("EterniaBot" + (pads.Count + 1));
                // Pinned to a player (in memory only): a real controller reconnecting must not move a bot onto player 1.
                Players.SetManual(pad, PlayerOfBot[pads.Count]);
                pads.Add(pad);
                Plugin.Log.LogMessage("Bot player " + pads.Count + " added: player " + (PlayerOfBot[pads.Count - 1] + 1) + ".");
            }
            bool play = Features.CoopBattle && Battle.Actors() != System.IntPtr.Zero &&
                (System.Runtime.InteropServices.Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) == 0;
            float t = Time.unscaledTime;
            if (dropCycle.Value && pads.Count > 0)
            {
                bool wantOut = Battle.Actors() != System.IntPtr.Zero && Mathf.Repeat(t, 24f) < 8f;
                int turn = DropTurns[(int)(t / 24f) % DropTurns.Length];
                if (wantOut && dropped < 0 && turn < pads.Count) Unplug(turn);
                else if (!wantOut && dropped >= 0) Plug();
                else if (dropped < 0 && Mathf.Repeat(t, 24f) > 12f && Mathf.Repeat(t - Time.unscaledDeltaTime, 24f) <= 12f && play)
                    Plugin.Log.LogMessage("4 s after rejoining: " + Modes());
            }
            int aiming = -1;
            float turnTime = Mathf.Repeat(t, 5f);
            if (targets.Value && Features.CoopBattle && Battle.Actors() != System.IntPtr.Zero)
            {
                if (turnTime < 2f && !Battle.MenuOpen()) aiming = (int)(t / 5f) % pads.Count;
                WatchTarget(aiming);
            }
            Aiming = aiming >= 0;
            for (int i = 0; i < pads.Count; i++)
            {
                if (i == dropped) continue;
                var state = new GamepadState();
                if (pressing != 0) { if (PlayerOfBot[i] == pressing - 1) state = pressed; InputSystem.QueueStateEvent(pads[i], state); continue; }
                // The game ignores a new controller whose stick is held still for its first 0.5 s, until it is let go
                // (UgxInputDeviceWrapper.OnInputEvent, against broken sticks).
                if (i == rejoined && t < letGoUntil) { InputSystem.QueueStateEvent(pads[i], state); continue; }
                if (aiming >= 0)
                {
                    // Everyone else lets go, so only one player asks for a target.
                    if (i == aiming)
                    {
                        state = state.WithButton(GamepadButton.RightShoulder);
                        if ((turnTime > 0.5f && turnTime < 0.6f) || (turnTime > 0.9f && turnTime < 1f)) state = state.WithButton(GamepadButton.DpadRight);
                        if (turnTime > 1.4f && turnTime < 1.5f) state = state.WithButton(GamepadButton.DpadLeft);
                    }
                }
                else if (play)
                {
                    bool right = ((int)(t / RunSeconds) + i) % 2 == 0;
                    state.leftStick = new Vector2(right ? 1f : -1f, 0f);
                    state = state.WithButton(right ? GamepadButton.DpadRight : GamepadButton.DpadLeft);
                    if (Peaceful) { InputSystem.QueueStateEvent(pads[i], state); continue; }
                    if (Mathf.Repeat(t + i * 0.3f, AttackEvery) < TapSeconds) state = state.WithButton(GamepadButton.South);
                    if (Mathf.Repeat(t + i * 1.1f, ArteEvery) < TapSeconds) state = state.WithButton(GamepadButton.East);
                    // L3 (Water's Edition Overlimit), L2 and R2 (Artesphere pages, L2/R2 shortcuts) now and then.
                    if (Mathf.Repeat(t + i * 0.7f, 5f) < TapSeconds) state = state.WithButton(GamepadButton.LeftStick);
                    if (Mathf.Repeat(t + i * 0.9f, 4f) < 0.3f) state.leftTrigger = 1f;
                    if (Mathf.Repeat(t + i * 0.9f + 2f, 4f) < 0.3f) state.rightTrigger = 1f;
                }
                InputSystem.QueueStateEvent(pads[i], state);
            }
        }

        static void Unplug(int bot)
        {
            InputSystem.RemoveDevice(pads[bot]);
            dropped = bot;
            Plugin.Log.LogMessage("Bot unplugged: player " + (PlayerOfBot[bot] + 1) + ". " + Modes());
        }

        static void Plug()
        {
            Plugin.Log.LogMessage("While unplugged: " + Modes());
            var pad = InputSystem.AddDevice<Gamepad>("EterniaBot" + (dropped + 1));
            Players.SetManual(pad, PlayerOfBot[dropped]);
            pads[dropped] = pad;
            Plugin.Log.LogMessage("Bot plugged back in: player " + (PlayerOfBot[dropped] + 1) + ".");
            rejoined = dropped;
            letGoUntil = Time.unscaledTime + 1f;
            dropped = -1;
        }

        // For TestDriver: takes player's (2-6) bot away, or (0) gives the missing one back. False if there is none.
        public static bool Out(int player)
        {
            if (player == 0) { if (dropped < 0) return false; Plug(); return true; }
            int bot = System.Array.IndexOf(PlayerOfBot, player - 1);
            if (bot < 0 || bot >= pads.Count || dropped >= 0) return false;
            Unplug(bot);
            return true;
        }

        static int pressing;
        static GamepadState pressed;
        // For TestDriver: player's bot holds this and the others let go, until called with 0.
        public static bool Press(int player, GamepadState state)
        {
            pressing = player; pressed = state;
            int bot = System.Array.IndexOf(PlayerOfBot, player - 1);
            return player == 0 || bot >= 0 && bot < pads.Count && bot != dropped;
        }

        public static string Ids() { string s = " bots"; foreach (var p in pads) s += " #" + p.deviceId; return s; }

        public static bool Peaceful;   // the bots only run about, so a battle lasts (TestDriver's "peace")

        // Control mode of every party member by command block (0 Auto, 1 Semi-Auto).
        static string Modes()
        {
            System.IntPtr actors = Battle.Actors();
            if (actors == System.IntPtr.Zero) return "";
            string s = "modes";
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                System.IntPtr a = Battle.ActorAt(actors, i);
                int block = Battle.BlockOf(a);
                if (block >= 0) s += " b" + (block + 1) + "=" + System.Runtime.InteropServices.Marshal.ReadByte(a, Actor.Control);
            }
            return s;
        }

        // Logs who is choosing a target and each change of the actor they aim at (actor +0x63, set by FUN_113EA0).
        static void WatchTarget(int aiming)
        {
            int block = Battle.TargetingBlock(), target = -1;
            if (block >= 0)
            {
                System.IntPtr a = Battle.ActorAt(Battle.Actors(), System.Runtime.InteropServices.Marshal.ReadByte(Native.At(Rva.TargetActor)) - 1);
                target = System.Runtime.InteropServices.Marshal.ReadByte(a, 0x63);
            }
            if (block == lastBlock && target == lastTarget) return;
            string who = aiming < 0 ? "nobody's turn" : "player " + (PlayerOfBot[aiming] + 1) + "'s turn";
            if (block < 0) Plugin.Log.LogInfo("Targeting ended (" + who + ").");
            else if (block != lastBlock) Plugin.Log.LogMessage("Targeting: member " + (block + 1) + " (" + who + "), aims at actor " + target + ".");
            else Plugin.Log.LogMessage("Targeting: member " + (block + 1) + " actor " + lastTarget + " -> " + target + ".");
            lastBlock = block; lastTarget = target;
        }
    }
}
#endif
