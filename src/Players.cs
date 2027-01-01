// Which device belongs to which player. The game's C# input (UgxInputManager) gets one UgxInputPlayer per
// player; we tell each one which devices to listen to.
//
// Each device's player comes from the controller manager's saved choice for that device (Settings.DeviceAssignments,
// keyed by device path), else the automatic rule: KeyboardPlayer gets keyboard + mouse, controllers fill the
// players in connection order (player 1 also gets the first controller when it has the keyboard).
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine.InputSystem;

namespace EterniaCoop
{
    static class Players
    {
        public static object InputManager;   // UgxInputManager, captured in its Initialize

        // Input players the mod can create. The game has four party seats; Six Person Battle Expansion adds a 5th and 6th.
        public const int Max = 6;
        // Input players created (Settings.PlayerCount, set in Initialize), and how many of them can play: players 5 and 6
        // only with Six Person, whose members they control. Refreshed with every assignment (main thread).
        public static volatile int Created;
        public static volatile int Usable = 4;

        // Players 2-6 with no device of their own would otherwise listen to every device and mirror player 1,
        // so their input is blanked (see InputPatches) and their party slot falls back to Auto. Replaced whole, never
        // changed in place; the battle hook uses the copy in CharacterChoice.Routing.
        public static bool[] HasDevice { get { return CharacterChoice.Now.Has; } }
        // While the controller manager is open the game gets no input at all.
        public static volatile bool BlockAll;
        // While the battle menu is open, player 1's input comes from the devices of whoever opened it (MenuOwner; from
        // every device when the battle was paused with Start): the remaster's battle menu takes player 1's input only,
        // so this lets the opener use and close it - the closest we get to the PS1, where each player had their own menu.
        public static bool ShareWithPlayer1;
        // Who opened the battle menu (input player 0-5), or -1 when nobody owns it (paused with Start): only the owner's
        // devices drive it, so another player still holding a direction mid-combo can't move the menu cursor.
        public static int MenuOwner = -1;
        // Outside battle the game listens to player 1 only. With FieldPlayer 1-5 (Settings.FieldControl, applied by
        // Plugin while no battle is running), player 1's input takes that player's devices instead.
        public static int FieldPlayer;

        // The player Settings.FieldControl names, or player 1 while that one can't play (5-6 without Six Person): never
        // somebody else, and the saved choice stays.
        public static int FieldChoice()
        {
            int p = Settings.FieldControl.Value;
            return p >= 0 && p < Usable ? p : 0;
        }
#if COOP_DEBUG
        public static volatile bool ForceBlankExtraPlayers;   // research toggle (Numpad 0)
#endif

        // A device set to Off controls nobody (e.g. a Parsec guest's keyboard and mouse, which arrive as the host's).
        public const int Off = -1;

        static string lastAssignment = "", lastNames;
        static readonly Dictionary<string, int> manual = new Dictionary<string, int>();   // device path -> player 0-5 or Off

        static System.Reflection.MethodInfo getInputPlayer, setInputDevices;   // looked up once

        public static object Get(int i)
        {
            if (InputManager == null) return null;
            if (getInputPlayer == null) getInputPlayer = AccessTools.Method(InputManager.GetType(), "GetInputPlayer");
            return getInputPlayer.Invoke(InputManager, new object[] { i });
        }

        // Keyboard (mouse follows it) first, then controllers in connection order.
        public static List<InputDevice> Devices()
        {
            var list = new List<InputDevice>();
            if (Keyboard.current != null) list.Add(Keyboard.current);
            var pads = new List<Gamepad>(Gamepad.all);
            pads.Sort((a, b) => a.deviceId.CompareTo(b.deviceId));   // stable order across hot-plugs
            foreach (var p in pads) list.Add(p);
            return list;
        }

        // ---- saved manual choices ----
        public static void LoadManual(string saved)
        {
            manual.Clear();
            foreach (var part in (saved ?? "").Split(';'))
            {
                int eq = part.LastIndexOf('=');
                int player;
                if (eq > 0 && int.TryParse(part.Substring(eq + 1), out player) && player >= Off && player < Max)
                    manual[part.Substring(0, eq)] = player;
            }
        }

        public static string SaveManual()
        {
            var parts = new List<string>();
            foreach (var kv in manual) parts.Add(kv.Key + "=" + kv.Value);
            return string.Join(";", parts.ToArray());
        }

        public static bool IsManual(InputDevice d) { int player; return Chosen(d, out player); }
        public static void SetManual(InputDevice d, int player) { manual[d.path] = player; }
        public static void ClearManual() { manual.Clear(); }

        // The player a saved choice names. One who can't play now (5-6 without Six Person) doesn't count: the device is
        // assigned automatically meanwhile, so nobody - player 1 least of all - is left with a dead controller.
        static bool Chosen(InputDevice d, out int player)
        {
            return manual.TryGetValue(d.path, out player) && player < Usable;
        }

        // Player (0-5) each listed device goes to, in Devices() order; Off (-1) for none. keyboardPlayer -1 = keyboard off.
        public static int[] PlayerOf(List<InputDevice> devices, int keyboardPlayer)
        {
            if (keyboardPlayer >= Usable) keyboardPlayer = 0;
            var result = new int[devices.Count];
            // Players already spoken for by a saved choice or the keyboard: automatic controllers go around them, so a
            // new controller never ends up sharing a player. (The keyboard on player 1 is the exception: it shares with
            // player 1's controller by default.)
            var taken = new bool[Max];
            int chosen;
            foreach (var d in devices)
            {
                int who = Chosen(d, out chosen) ? chosen : d is Keyboard ? keyboardPlayer : Off;
                if (who > 0 || (who == 0 && !(d is Keyboard))) taken[who] = true;
            }
            int nextAuto = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                if (Chosen(d, out chosen)) { result[i] = chosen; continue; }
                if (d is Keyboard) { result[i] = keyboardPlayer < 0 ? Off : keyboardPlayer; continue; }
                while (nextAuto < Usable && taken[nextAuto]) nextAuto++;
                result[i] = nextAuto < Usable ? nextAuto : Off;
                nextAuto++;
            }
            return result;
        }

        static void CountUsable()
        {
            Usable = System.Math.Min(System.Math.Max(Created, 1), CharacterChoice.SixPersonWorks() ? Max : 4);
        }

        // Per input player, before the battle menu's and the field's sharing: who has the keyboard (-1: nobody), and a number
        // that changes with the player's devices.
        static int keyboardInput = -1;
        static readonly string[] ownDevices = new string[Max];
        static int[] deviceTurn = new int[Max];

        public static List<InputDevice>[] Desired(int keyboardPlayer)
        {
            CountUsable();
            var devices = Devices();
            var players = PlayerOf(devices, keyboardPlayer);
            var result = new List<InputDevice>[Max];
            for (int i = 0; i < Max; i++) result[i] = new List<InputDevice>();
            for (int i = 0; i < devices.Count; i++)
            {
                if (players[i] < 0) continue;
                result[players[i]].Add(devices[i]);
                if (devices[i] is Keyboard && Mouse.current != null) result[players[i]].Add(Mouse.current);
            }
            for (int i = 0; i < Max; i++) playerHasDevice[i] = result[i].Count > 0;
            result = CharacterChoice.Apply(result);   // in battle: slot N's input player gets the devices of whoever chose slot N
            int kb = -1;
            for (int i = 0; i < Max && kb < 0; i++) foreach (var d in result[i]) if (d is Keyboard) { kb = i; break; }
            keyboardInput = kb;
            var turn = (int[])deviceTurn.Clone();   // a new array: the published one never changes
            for (int i = 0; i < Max; i++)
            {
                string own = "";
                foreach (var d in result[i]) own += d.deviceId + ",";
                if (own != ownDevices[i]) { ownDevices[i] = own; turn[i]++; }
            }
            deviceTurn = turn;
            if (ShareWithPlayer1 && MenuOwner > 0 && MenuOwner < Max && result[MenuOwner].Count > 0)
                result[0] = new List<InputDevice>(result[MenuOwner]);   // the owner's devices only
            else if (ShareWithPlayer1 && MenuOwner < 0)
                for (int p = 1; p < Max; p++)
                    foreach (var d in result[p]) if (!result[0].Contains(d)) result[0].Add(d);
            // Field control handed over (only when that player has a device: player 1 must never be left with none).
            if (FieldPlayer > 0 && FieldPlayer < Max && result[FieldPlayer].Count > 0)
                result[0] = new List<InputDevice>(result[FieldPlayer]);
            return result;
        }

        // Whether the player who plays party slot `slot` has a device (SlotModes). Normally player N plays slot N; the
        // CharacterChoice can map them differently, and this follows that mapping in and out of battle so
        // the menu modes don't flip whenever a battle starts.
        static readonly bool[] playerHasDevice = { true, false, false, false, false, false };

        public static bool PlayerHasDevice(int player) { return player >= 0 && player < Max && playerHasDevice[player]; }

        public static bool SlotHasPlayer(int slot)
        {
            int person = CharacterChoice.PersonOfSeat(slot);
            return person >= 0 && playerHasDevice[person];
        }

        // The game made its input players anew (UgxInputManager.Initialize): they listen to every device again until
        // the next AutoAssign, which must not skip them as "unchanged".
        public static void Forget() { lastAssignment = ""; }

        // Applies Desired() when it differs from the last assignment; called once a second and after manager changes.
        public static void AutoAssign(int keyboardPlayer)
        {
            var want = Desired(keyboardPlayer);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Max; i++)
            {
                sb.Append(i).Append(':');
                foreach (var d in want[i]) sb.Append(d.deviceId).Append(',');
                sb.Append(' ');
            }
            string key = sb.ToString();
            if (key == lastAssignment) { lastWant = want; Publish(want); return; }

            lastAssignment = "";   // until every device is in place: if one fails, all are set again next time
            bool complete = true;
            var names = new System.Text.StringBuilder("Controllers:");
            for (int i = 0; i < Created && i < Max; i++)
            {
                object p = Get(i);
                if (p == null) { want[i] = new List<InputDevice>(); complete = false; continue; }   // not there yet: blanked meanwhile
                if (setInputDevices == null) setInputDevices = AccessTools.Method(p.GetType(), "SetInputDevices");
                if (want[i].Count > 0) setInputDevices.Invoke(p, new object[] { want[i].ToArray() });
                names.Append("  P" + (i + 1) + "=");
                if (want[i].Count == 0) names.Append("(none)");
                foreach (var d in want[i]) names.Append(d.displayName + " ");
            }
            if (complete) lastAssignment = key;
            lastWant = want;
            Publish(want);
            string line = names.ToString();
            if (line != lastNames) Plugin.Log.LogMessage(line);
            lastNames = line;
        }

        // Who has a device and who plays whom, in one step once the devices are in place: the battle thread never sees the
        // new characters with the old devices.
        static void Publish(List<InputDevice>[] want)
        {
            var has = new bool[Max];
            has[0] = true;
            for (int i = 1; i < Max; i++) has[i] = want[i].Count > 0;
            CharacterChoice.Publish(has, keyboardInput, deviceTurn);
        }

        // Manual mode (AutoAssignControllers = false): trust whatever assignment exists.
        public static void AssumeAllPresent()
        {
            CountUsable();
            var has = new bool[Max];
            for (int i = 0; i < Max; i++) has[i] = playerHasDevice[i] = i < Usable;
            CharacterChoice.PublishStandard(has);
        }

        public static volatile bool WaitRelease;
        static List<InputDevice>[] lastWant;

        // Whether this device is what the game hears as player 1, the leader in battle.
        public static bool DrivesLeader(InputDevice d) { return lastWant != null && lastWant[0].Contains(d); }

        // Whether any button or key on the devices input player `player` listens to is held down.
        public static bool AnyHeld(int player)
        {
            var want = lastWant;
            if (want == null || player < 0 || player >= Max) return false;
            foreach (var d in want[player])
            {
                if (d is Keyboard) { if (((Keyboard)d).anyKey.isPressed) return true; continue; }
                var pad = d as Gamepad;
                if (pad == null) continue;
                foreach (var c in pad.allControls)
                {
                    var b = c as UnityEngine.InputSystem.Controls.ButtonControl;
                    if (b != null && b.isPressed && !(c.parent is UnityEngine.InputSystem.Controls.StickControl)) return true;
                }
            }
            return false;
        }

        public static bool ShouldBlank(int playerNo)
        {
            if (BlockAll) return true;
            // Character choice with nobody connected on the leader: player 1's input drives only the leader, on Auto now.
            // When the battle menu opens it gets the opener's devices, but only once they've let go of every button:
            // the menu button still held would arrive as a fresh press and close the menu again (and again).
            var now = CharacterChoice.Now;
            if (playerNo == 0 && now.LeaderAuto && (!ShareWithPlayer1 || WaitRelease)) return true;
            if (playerNo < 1 || playerNo >= Max) return false;
#if COOP_DEBUG
            if (ForceBlankExtraPlayers) return true;
#endif
            return !now.Has[playerNo];
        }
    }
}
