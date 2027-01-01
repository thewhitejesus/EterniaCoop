// Harmony patches on the game's C# input layer (Assembly-CSharp).
using System;
using HarmonyLib;

namespace EterniaCoop
{
    // GameNative's input setup calls UnityInputFunctions.InitializeInput -> UgxInputManager.Initialize(1) before it
    // writes its own player count, so this is the moment to create more players and patch the native side.
    [HarmonyPatch("UgxInputManager, Assembly-CSharp", "Initialize")]
    static class Patch_InputManagerInitialize
    {
        static void Prefix(object __instance, ref int playerNum)
        {
            Players.InputManager = __instance;
            Players.Forget();
            int players = Settings.PlayerCount.Value;
            bool wanted = players >= 2 && players <= Players.Max;
            if (Compatibility.Ok && wanted) Features.Check();
            if (!Compatibility.Ok || !Features.Core || !wanted)
            {
                Plugin.Log.LogMessage("UgxInputManager.Initialize(playerNum=" + playerNum + "): co-op not active");
                return;
            }
            players = InputBlanking.Install() ? NativePatches.Apply(players) : 0;
            if (players == 0) { Compatibility.Report(false, null, 0); return; }   // the reason is in the log
            Plugin.Log.LogMessage("UgxInputManager.Initialize(playerNum=" + playerNum + ") -> " + players);
            playerNum = players;
            Players.Created = players;
            // The battle hooks wait until a save is loaded (Plugin.InstallBattleHooks).
            Plugin.CoopActive = true;
        }
    }

    // GameNative calls these every frame for every player. Players 2-6 without a device of their own get
    // all-zero input instead of whatever every unassigned device is doing.
    // Put in by Initialize, once the game sets its input up, not with the other patches when the plugin loads: Six Person
    // Battle Expansion turns its save notice's controls off if these methods are already patched when it starts.
    static class InputBlanking
    {
        static bool done;

        // False (and nothing patched) when it didn't work: without it players would mirror each other, so no co-op then.
        public static bool Install()
        {
            if (done) return true;
            var harmony = new Harmony(Plugin.Guid + ".input");
            try
            {
                Type functions = AccessTools.TypeByName("UnityInputFunctions");
                foreach (var patch in new[] { typeof(Patch_GetInputInfo), typeof(Patch_GetStickInfo) })
                {
                    var post = AccessTools.Method(patch, "Postfix");
                    harmony.Patch(AccessTools.Method(functions, patch.Name.Substring("Patch_".Length)),
                        new HarmonyMethod(AccessTools.Method(patch, "Prefix")), post == null ? null : new HarmonyMethod(post));
                }
                done = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("The players' input can't be kept apart: " + e.Message);
                try { harmony.UnpatchSelf(); } catch (Exception u) { Plugin.Log.LogError("Undoing that: " + u.Message); }
            }
            return done;
        }
    }

    static class Patch_GetInputInfo
    {
        const int EntrySize = 20;   // sizeof(UgxInputParam): 3 bools (+pad), float X, Y, Axis, int id

        static bool Prefix(IntPtr outParamArray, int outParamArraySize, int playerNo)
        {
#if COOP_DEBUG
            ResearchTools.CountInfo(playerNo);
#endif
            if (!Players.ShouldBlank(playerNo) || outParamArray == IntPtr.Zero) return true;
            Native.Clear(outParamArray, outParamArraySize * EntrySize);
            return false;
        }
#if COOP_DEBUG
        static void Postfix(IntPtr outParamArray, int outParamArraySize, int playerNo) { ResearchTools.OnInputInfo(outParamArray, outParamArraySize, playerNo); }
#endif
    }

    static class Patch_GetStickInfo
    {
        static bool Prefix(IntPtr outParam, int playerNo)
        {
#if COOP_DEBUG
            ResearchTools.CountStick(playerNo);
#endif
            if (!Players.ShouldBlank(playerNo) || outParam == IntPtr.Zero) return true;
            Native.Clear(outParam, 20);
            return false;
        }
#if COOP_DEBUG
        static void Postfix(IntPtr outParam, bool bLeftStick, int playerNo) { ResearchTools.OnStickInfo(outParam, bLeftStick, playerNo); }
#endif
    }
}
