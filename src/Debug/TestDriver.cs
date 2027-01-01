// Debug build only: [Debug] TestDriver = true lets a script (or an AI) play and check the game from outside through two
// text files, without touching the mouse, the keyboard or the window focus - the game can sit behind other windows.
//   BepInEx\cache\eterniacoop-test.txt       commands, one per line; read and deleted when it appears (write it under
//                                            another name, then rename it). "#" starts a comment.
//   BepInEx\cache\eterniacoop-test-out.txt   one line per command: "ok <command>", "FAIL <command>: why", then "done".
// Commands run one after the other on a virtual gamepad that is always player 1:
//   tap a            press briefly (buttons: a b x y lb rb lt rt l3 r3 start select up down left right; join with +)
//   hold left+a 2    hold for 2 seconds
//   wait 1.5         do nothing
//   battle 60        walk left and right until a battle starts (fails after 60 s)
//   won 90           let player 1 fight like the bots until the battle ends (fails after 90 s)
//   until text 20    wait for a log line of this mod containing the text (fails after 20 s; "_" stands for a space)
//   shot name        save the picture as BepInEx\cache\test-shots\name.png
//   state            one line: battle, area, party ids, frame rate, and block/mode/HP/target of each party member
//   set Key value    change one of this mod's settings (any section; the first of that name)
//   swap 3 1         player 1 takes the party member in seat 3 (as in the controller manager)
//   unplug 5         take away player 5's bot controller (one at a time); plug brings it back
//   as 5 y           player 5's bot presses a button (also works in menus)
//   party 1,2,4,3,5,6  set the party in Six Person's own list (field only; not saved)
//   six              log Six Person's and its Character Add-On's inner state (why a character isn't offered)
//   pads             per player: its devices (id, stick now) and what the game's input layer has from them
//   peace 1          the bots only run about, so the battle lasts; peace 0: they fight again
//   quit             close the game
#if COOP_DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EterniaCoop
{
    static class TestDriver
    {
        static ConfigEntry<bool> on;
        public static bool On { get { return on != null && on.Value; } }
        static ConfigFile config;
        static Gamepad pad;
        static string inFile, outFile, shots;
        static readonly Queue<string> queue = new Queue<string>();
        static string line;              // the command running now
        static string[] arg;
        static float started, seen, frameTime;
        static bool sawBattle, listening, fighting, beaten;
        static readonly List<string> logged = new List<string>();   // this mod's log lines since the last "until"

        static readonly Dictionary<string, GamepadButton> Buttons = new Dictionary<string, GamepadButton>
        {
            { "a", GamepadButton.South }, { "b", GamepadButton.East }, { "x", GamepadButton.West }, { "y", GamepadButton.North },
            { "lb", GamepadButton.LeftShoulder }, { "rb", GamepadButton.RightShoulder }, { "l3", GamepadButton.LeftStick },
            { "r3", GamepadButton.RightStick }, { "start", GamepadButton.Start }, { "select", GamepadButton.Select },
            { "up", GamepadButton.DpadUp }, { "down", GamepadButton.DpadDown }, { "left", GamepadButton.DpadLeft }, { "right", GamepadButton.DpadRight },
        };

        public static void Bind(ConfigFile c)
        {
            config = c;
            on = c.Bind("Debug", "TestDriver", false, "Play from a command file, in the background (see src/Debug/TestDriver.cs). Debug build only.");
        }

        static void Start()
        {
            string cache = Path.Combine(Paths.BepInExRootPath, "cache");
            inFile = Path.Combine(cache, "eterniacoop-test.txt");
            outFile = Path.Combine(cache, "eterniacoop-test-out.txt");
            shots = Path.Combine(cache, "test-shots");
            Directory.CreateDirectory(shots);
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            pad = InputSystem.AddDevice<Gamepad>("EterniaDriver");
            Players.SetManual(pad, 0);
            // The game stops itself (UgxGameNative.SetSkipUpdate) and lets go of every button when its window isn't active.
            var harmony = new HarmonyLib.Harmony(Plugin.Guid + ".testdriver");
            foreach (string m in new[] { "UgxFocusManager:OnApplicationFocus", "UgxInputManager:OnApplicationFocus" })
                harmony.Patch(HarmonyLib.AccessTools.Method(m), new HarmonyLib.HarmonyMethod(typeof(TestDriver), "StayActive"));
            if (!listening) { listening = true; BepInEx.Logging.Logger.Listeners.Add(new Listener()); }
            InputSystem.onEvent += CountEvent;
            Plugin.Log.LogMessage("Test driver ready: commands in " + inFile);
        }

        static void StayActive(ref bool __0) { __0 = true; }

        sealed class Listener : ILogListener
        {
            public void LogEvent(object sender, LogEventArgs e)
            {
                if (e.Source != Plugin.Log) return;
                lock (logged) { logged.Add(e.Data == null ? "" : e.Data.ToString()); if (logged.Count > 500) logged.RemoveAt(0); }
            }
            public void Dispose() { }
        }

        public static void Update()
        {
            if (on == null || !on.Value) return;
            if (pad == null) Start();
            // The person at the PC may be using their controller for something else: the test game leaves it alone.
            foreach (var d in InputSystem.devices)
                if (d.native && d is Gamepad && d.enabled) { InputSystem.DisableDevice(d); Plugin.Log.LogMessage("Test driver: leaving " + d.displayName + " alone."); break; }
            frameTime = Mathf.Lerp(frameTime, Time.unscaledDeltaTime, 0.05f);
            var state = new GamepadState();
            try
            {
                if (File.Exists(inFile))   // new commands replace whatever is still running
                {
                    lock (logged) logged.Clear();
                    queue.Clear(); line = null; BotPlayers.Press(0, new GamepadState());
                    string[] lines = File.ReadAllLines(inFile);
                    File.Delete(inFile);
                    File.WriteAllText(outFile, "");
                    foreach (string l in lines) if (l.Trim() != "" && !l.TrimStart().StartsWith("#")) queue.Enqueue(l.Trim());
                }
                if (line == null && queue.Count > 0)
                {
                    line = queue.Dequeue();
                    arg = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    started = Time.unscaledTime;
                    sawBattle = fighting = beaten = false;
                }
                if (line != null) Run(ref state);
            }
            catch (Exception e) { End("FAIL " + line + ": " + e.Message); }
            InputSystem.QueueStateEvent(pad, state);
        }

        static void End(string result)
        {
            File.AppendAllText(outFile, result + "\r\n");
            Plugin.Log.LogInfo("Test driver: " + result);
            line = null;
            if (result.StartsWith("FAIL")) queue.Clear();   // later steps would press buttons in the wrong place
            if (queue.Count == 0) File.AppendAllText(outFile, "done\r\n");
        }

        static float Num(int i, float otherwise)
        {
            float v;
            return arg.Length > i && float.TryParse(arg[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : otherwise;
        }

        static bool Press(ref GamepadState state, string names)
        {
            foreach (string n in names.ToLowerInvariant().Split('+'))
            {
                GamepadButton b;
                if (n == "lt") state.leftTrigger = 1f;
                else if (n == "rt") state.rightTrigger = 1f;
                else if (Buttons.TryGetValue(n, out b)) state = state.WithButton(b);
                else return false;
            }
            return true;
        }

        static void Run(ref GamepadState state)
        {
            float t = Time.unscaledTime - started;
            switch (arg[0].ToLowerInvariant())
            {
                case "tap":
                case "hold":
                    float length = arg[0] == "tap" ? 0.12f : Num(2, 1f);
                    if (t < length) { if (arg.Length < 2 || !Press(ref state, arg[1])) End("FAIL " + line + ": unknown button"); }
                    else if (t > length + 0.2f) End("ok " + line);
                    break;
                case "wait":
                    if (t >= Num(1, 1f)) End("ok " + line);
                    break;
                case "battle":
                    if (CharacterChoice.InBattle) { End("ok " + line + " (" + t.ToString("0") + " s)"); break; }
                    if (t > Num(1, 60f)) { End("FAIL " + line + ": no battle"); break; }
                    if (Popup(ref state)) break;
                    Press(ref state, (int)(t / 1.5f) % 2 == 0 ? "left" : "right");
                    break;
                case "won":
                    if (CharacterChoice.InBattle) { sawBattle = true; seen = Time.unscaledTime; if (Enemies() > 0) { fighting = true; beaten = false; } else beaten = fighting; }
                    if (t > Num(1, 90f)) { End("FAIL " + line + ": still fighting"); break; }
                    if (Popup(ref state)) { seen = Time.unscaledTime; break; }
                    if (sawBattle && Time.unscaledTime - seen > 3f) { End((beaten ? "ok " : "FAIL ") + line + (beaten ? "" : ": the battle ended with enemies standing") + " (" + t.ToString("0") + " s)"); break; }
                    if (!sawBattle && t > 5f) { End("FAIL " + line + ": not in a battle"); break; }
                    if (t > Num(1, 90f)) { End("FAIL " + line + ": still fighting"); break; }
                    if (sawBattle && !BotPlayers.Aiming && (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) == 0)
                    {
                        Press(ref state, (int)(t / 3f) % 2 == 0 ? "right" : "left");
                        if (Mathf.Repeat(t, 0.8f) < 0.1f) Press(ref state, "a");
                    }
                    break;
                case "until":
                    string want = arg[1].Replace('_', ' ');
                    bool found = false;
                    lock (logged) { foreach (string l in logged) if (l.Contains(want)) found = true; if (found) logged.Clear(); }
                    if (found) End("ok " + line);
                    else if (t > Num(2, 20f)) End("FAIL " + line + ": not logged");
                    break;
                case "shot":
                    string file = Path.Combine(shots, arg[1] + ".png");
                    if (t < Time.unscaledDeltaTime) { File.Delete(file); ScreenCapture.CaptureScreenshot(file); }
                    else if (File.Exists(file) && t > 0.3f) End("ok " + line);
                    else if (t > 5f) End("FAIL " + line + ": no picture");
                    break;
                case "state":
                    End("ok state " + State());
                    break;
                case "set":
                    foreach (var k in config.Keys)
                        if (k.Key == arg[1]) { config[k].SetSerializedValue(string.Join(" ", arg, 2, arg.Length - 2)); End("ok " + line); return; }
                    End("FAIL " + line + ": no such setting");
                    break;
                case "swap":
                    int toSeat = (int)Num(1, 1) - 1, by = (int)Num(2, 1) - 1;
                    if (t < Time.unscaledDeltaTime)
                    {
                        if (!CharacterChoice.SetSeatPerson(toSeat, by)) { End("FAIL " + line + ": not possible now"); break; }
                        Players.AutoAssign(Settings.KeyboardPlayer.Value);
                    }
                    else if (t > 0.3f)   // what the battle hook really uses, not just the choice
                        End((CharacterChoice.PersonOfSeat(toSeat) == by && (!CharacterChoice.InBattle || CharacterChoice.PersonOfBlock(toSeat) == by && CharacterChoice.InputOfBlock(toSeat) >= 0) ? "ok " : "FAIL ") + line);
                    break;
                case "unplug":
                case "plug":
                    End((BotPlayers.Out(arg[0] == "plug" ? 0 : (int)Num(1, 0)) ? "ok " : "FAIL ") + line);
                    break;
                case "as":
                    var press = new GamepadState();
                    if (t < 0.15f)
                    {
                        if (arg.Length < 3 || !Press(ref press, arg[2]) || !BotPlayers.Press((int)Num(1, 0), press)) End("FAIL " + line);
                    }
                    else { BotPlayers.Press(0, press); if (t > 0.35f) End("ok " + line); }
                    break;
                case "party":   // straight into Six Person's own list, as its Party Editor leaves it
                    if (!SixReady()) { if (t > 60f) End("FAIL " + line + ": Six Person isn't ready"); break; }
                    long list = CharacterChoice.SixList();
                    if (list == 0 || arg.Length < 2) { End("FAIL " + line + ": no list"); break; }
                    string[] ids = arg[1].Split(',');
                    for (int i = 0; i < 6; i++) Marshal.WriteInt16(new IntPtr(list + 2 * i), i < ids.Length ? short.Parse(ids[i]) : (short)0);
                    End("ok " + line);
                    break;
                case "six": Plugin.Log.LogMessage(SixState()); End("ok six: in the log"); break;
                case "pads":
                    End("ok pads " + Pads());
                    break;
                case "peace":
                    BotPlayers.Peaceful = Num(1, 1) > 0;
                    End("ok " + line);
                    break;
                case "quit":
                    End("ok quit");
                    Application.Quit();
                    break;
                default:
                    End("FAIL " + line + ": unknown command");
                    break;
            }
        }

        // The game's tutorial windows pause a battle until A is pressed. True while one (or any other pause) is up.
        // Simple fields of Six Person's plugin, its engine and provider service, and the Add-On's registration.
        static string SixState()
        {
            var sb = new System.Text.StringBuilder("Six Person state:");
            foreach (var plugin in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                string type = plugin.GetType().FullName;
                if (!type.StartsWith("Eternia.SixPerson")) continue;
                sb.Append("\n  enabled=" + plugin.enabled + " active=" + plugin.gameObject.activeInHierarchy);
                Dump(sb, plugin, "  ", 0);
            }
            try { Phase(sb); } catch (Exception e) { sb.Append("\n  phase: " + e); }
            return sb.ToString();
        }

        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        static object Field(object o, string name) { return o.GetType().GetField(name, Any).GetValue(o); }

        // Six Person's save notice only listens while the game's window is active; in a background test it always is, then.
        static bool noticeDone;
        static void NoticeWithoutFocus()
        {
            if (noticeDone) return;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != "EterniaSixPersonBattle") continue;
                noticeDone = true;
                Type notice = asm.GetType("Eternia.SixPersonBattle.V26SaveNotice", false);
                if (notice == null) return;
                foreach (string name in new[] { "Tick", "Draw" })
                    new HarmonyLib.Harmony(Plugin.Guid + ".testdriver").Patch(notice.GetMethod(name, Any),
                        transpiler: new HarmonyLib.HarmonyMethod(typeof(TestDriver).GetMethod("AlwaysFocused", Any)));
            }
        }
        static IEnumerable<HarmonyLib.CodeInstruction> AlwaysFocused(IEnumerable<HarmonyLib.CodeInstruction> code)
        {
            foreach (var c in code)
            {
                var m = c.operand as System.Reflection.MethodInfo;
                if (m != null && m.Name == "get_isFocused") { c.opcode = System.Reflection.Emit.OpCodes.Ldc_I4_1; c.operand = null; }
                yield return c;
            }
        }

        // Whether Six Person has finished its setup (phase 5), or isn't there. Changing the party before that leaves it
        // half started: six characters fight, but its own features and the Character Add-On never come up.
        public static bool SixReady()
        {
            NoticeWithoutFocus();
            foreach (var plugin in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                if (plugin.GetType().Name == "SixPersonBattlePlugin")
                {
                    object engine = Field(plugin, "engine");
                    return (bool)Field(plugin, "failed") || engine != null && Convert.ToInt32(Field(engine, "phase")) == 5;
                }
            return true;
        }

        // What Six Person's setup waits for: its helper's status (2, 8 = done) and the game code it still has to patch.
        static void Phase(System.Text.StringBuilder sb)
        {
            object engine = null;
            foreach (var plugin in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                if (plugin.GetType().Name == "SixPersonBattlePlugin") engine = Field(plugin, "engine");
            if (engine == null) { sb.Append("\n  no engine"); return; }
            object access = Field(engine, "access"), host = Field(engine, "host");
            var status = (byte[])access.GetType().GetMethod("Read", Any, null, new[] { typeof(string), typeof(int), typeof(int) }, null).Invoke(access, new object[] { "provider", 426016, 40 });
            sb.Append("\n  WAIT phase=" + Field(engine, "phase") + " status");
            for (int i = 0; i < 40; i += 4) sb.Append(" " + BitConverter.ToInt32(status, i));
            sb.Append(" boundary=" + host.GetType().GetProperty("AtFieldBoundary", Any).GetValue(host, null));
            foreach (string list in new[] { "early", "dispatch", "late" })
            {
                int same = 0, done = 0;
                foreach (object patch in (System.Collections.IEnumerable)Field(engine, list))
                {
                    long at = (long)Field(patch, "Address");
                    byte[] before = (byte[])Field(patch, "Before"), after = (byte[])Field(patch, "After"), now = new byte[before.Length];
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(at), now, 0, now.Length);
                    string n = BitConverter.ToString(now);
                    long rva = at - Native.Base;
                    if (rva > 0x11B000 && rva < 0x11D400) sb.Append("\n  LOADER " + list + " " + Field(patch, "Name") + " 0x" + rva.ToString("X") + " " + BitConverter.ToString(before) + " > " + BitConverter.ToString(after));
                    if (n == BitConverter.ToString(before)) same++;
                    else if (n == BitConverter.ToString(after)) done++;
                    else sb.Append("\n  WAIT " + list + " " + Field(patch, "Name") + " 0x" + (at - Native.Base).ToString("X") + ": has " + n + ", expects " + BitConverter.ToString(before));
                }
                sb.Append("\n  WAIT " + list + ": " + same + " not yet patched, " + done + " patched");
            }
        }

        static void Dump(System.Text.StringBuilder sb, object o, string pad, int depth)
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            sb.Append("\n" + pad + o.GetType().Name + ":");
            var inner = new List<object>();
            foreach (var f in o.GetType().GetFields(all))
            {
                if (f.IsLiteral) continue;
                object v;
                try { v = f.GetValue(f.IsStatic ? null : o); } catch { continue; }
                if (v == null) { sb.Append(" " + f.Name + "=null"); continue; }
                Type t = v.GetType();
                if (t.IsPrimitive || t.IsEnum || v is string) sb.Append(" " + f.Name + "=" + v);
                else if (v is Delegate) { object target = ((Delegate)v).Target; if (target != null && target != o && depth < 2) inner.Add(target); }
                else if (v is System.Collections.ICollection) sb.Append(" " + f.Name + "[" + ((System.Collections.ICollection)v).Count + "]");
                else if (depth < 2 && (t.FullName ?? "").StartsWith("Eternia.SixPerson") && t.IsClass) inner.Add(v);
            }
            foreach (object v in inner) Dump(sb, v, pad + "  ", depth + 1);
        }

        static bool Popup(ref GamepadState state)
        {
            if (Battle.Actors() == IntPtr.Zero || (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) == 0 || BotPlayers.Aiming) return false;
            if (Mathf.Repeat(Time.unscaledTime, 1f) < 0.12f) Press(ref state, "a");
            return true;
        }

        static readonly Dictionary<int, string> events = new Dictionary<int, string>();
        static void CountEvent(InputEventPtr e, InputDevice d)
        {
            string old;
            int n = 0;
            if (events.TryGetValue(e.deviceId, out old)) n = int.Parse(old.Split(' ')[0]);
            events[e.deviceId] = (n + 1) + " " + e.type + " t=" + e.time.ToString("0.00") + (e.handled ? " HANDLED" : "") + (d == null ? " nodevice" : "");
        }

        static string Pads()
        {
            string s = "now=" + Time.realtimeSinceStartup.ToString("0.00") + BotPlayers.Ids();
            for (int p = 0; p < Players.Created; p++)
            {
                object player = Players.Get(p);
                if (player == null) continue;
                var asset = (InputActionAsset)HarmonyLib.AccessTools.Field(player.GetType(), "mActionAsset").GetValue(player);
                s += " | P" + (p + 1);
                if (asset == null || asset.devices == null) { s += " all"; continue; }
                foreach (var d in asset.devices.Value)
                {
                    var g = d as Gamepad;
                    s += " #" + d.deviceId + (d.added ? "" : " GONE") + (d.enabled ? "" : " OFF") + (g == null ? "" : " x=" + g.leftStick.x.ReadValue().ToString("0.0") + " last=" + d.lastUpdateTime.ToString("0.00") +
                        " events=" + (events.ContainsKey(d.deviceId) ? events[d.deviceId] : "none") + " flags=" + HarmonyLib.AccessTools.Field(typeof(InputDevice), "m_DeviceFlags").GetValue(d));
                }
                int bound = 0, active = 0, on = 0;
                foreach (var map in asset.actionMaps)
                    foreach (var a in map.actions) { bound += a.controls.Count; if (a.enabled) on++; if (a.phase == InputActionPhase.Started || a.phase == InputActionPhase.Performed) active++; }
                s += " enabled=" + on + " controls=" + bound + " active=" + active;
            }
            return s;
        }

        static int Enemies()
        {
            IntPtr actors = Battle.Actors();
            int n = 0;
            for (int i = 0; actors != IntPtr.Zero && i < Rva.ActorCount; i++)
            {
                IntPtr a = Battle.ActorAt(actors, i);
                if (Marshal.ReadInt16(a, Actor.Kind) == 1 && Marshal.ReadByte(a, Actor.Side) == 1) n++;
            }
            return n;
        }

        static string State()
        {
            string s = "battle=" + (CharacterChoice.InBattle ? 1 : 0) + " area=" + Marshal.ReadInt32(Native.At(Rva.Area)).ToString("X") +
                " fps=" + (frameTime > 0 ? 1f / frameTime : 0).ToString("0") + " modes=" + Marshal.ReadInt32(Native.At(Rva.SlotModes)).ToString("X8") + " focused=" + (Application.isFocused ? 1 : 0) + " players=" + Players.Usable + " plays=";
            for (int i = 0; i < 6; i++) s += (i > 0 ? "," : "") + (CharacterChoice.PersonOfSeat(i) + 1);
            s += " party=";
            for (int i = 0; i < 6; i++) s += (i > 0 ? "," : "") + CharacterChoice.Party()[i];
            IntPtr actors = Battle.Actors();
            if (!CharacterChoice.InBattle || actors == IntPtr.Zero) return s;
            s += " paused=" + (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) + " menu=" + Marshal.ReadByte(Native.At(Rva.MenuOpener));
            int enemies = 0;
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                IntPtr a = Battle.ActorAt(actors, i);
                if (Marshal.ReadInt16(a, Actor.Kind) == 1 && Marshal.ReadByte(a, Actor.Side) == 1) enemies++;
                int block = Battle.BlockOf(a);
                if (block >= 0) s += " | member " + (block + 1) + " mode=" + Marshal.ReadByte(a, Actor.Control) + " x=" + Marshal.ReadInt16(a, Actor.X) + " target=" + Marshal.ReadByte(a, 0x63);
            }
            return s + " | enemies=" + enemies;
        }
    }
}
#endif
