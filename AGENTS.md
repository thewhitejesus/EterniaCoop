# Eternia Co-op - technical guide (for AI assistants and developers)

Read this before changing the mod. It explains how Tales of Eternia Remastered handles input, what the mod
patches, every address it uses, and the lessons that cost the most time to learn.

**Design rule:** restore the PS1 version's behavior. Reuse the game's own native systems (pad builder, command
builder, rumble decision) instead of reimplementing them, and keep everything else player 1-only, as the PS1 did.
On-screen player markers were tried and removed: the PS1 had none and they didn't fit. Manual control mode is
deliberately left locked.

## The game

- Unity 6 (6000.0.66f2), **Mono** scripting backend → BepInEx 5 (x64) + HarmonyX work.
- `Assembly-CSharp.dll` is a thin C# shell ("Ugx" framework: input, graphics, sound). The game itself (battle,
  menus, AI) is native C++ in `Tales of Eternia Remastered_Data\Plugins\x86_64\GameNative.dll`, a port of the
  PSP version, which is a port of the 2000 PS1 game.
- C# calls into GameNative via P/Invoke (`UgxGameNative_Initialize/Update`). GameNative calls back into C# through
  function pointers registered by name with `UgxGeneratedUnityFuncExporter_RegisterUnityFunc(name, fn)`, which
  stores each pointer in a global slot (e.g. `UnityInputFunctions_GetInputInfo` → slot `0x85FF78`).
- Battle code can run on the game's own thread: **no Unity API inside native hooks** (Time, GUI, etc.).
- The game binds **F4** itself (toggles the leader's Auto mode). Don't use F4 for hotkeys.

## How input flows (and where the PSP version cut co-op)

1. **C#:** `UgxInputManager.Initialize(playerNum)` creates one `UgxInputPlayer` per player. The game always passes
   **1** (`UnityInputFunctions.InitializeInput`, IL `ldc.i4.1`).
2. **Native input object** (global pointer `0x6449F8`): `+0x10` player count, `+0x18` remap table (0x1C × 24-byte
   entries per player), `+0x30` buttons (0xAE × 20-byte `UgxInputParam` per player), `+0x48` sticks (2 × 20 per
   player). Setup `FUN_18940` **hardcodes count = 1** (`mov [rdi+0x10], 1` at `0x18A41`) and sizes the stick and
   remap buffers for 1 player.
3. **Poll loop** `FUN_57768` calls `GetInputInfo` / `GetStickInfo` for every player < count, then per-player
   helpers `FUN_57AA0` (button latches) and `FUN_57F20` (Switch A/B remap).
4. **PSP pad:** `FUN_19DBC0(pad, rate, flag)` → `FUN_5D2D0` builds an emulated PSP pad at `0x8C9180` (size 0x144:
   held/pressed/released words, repeat timers, per-button bools) from **player 1's slice** of the input object.
   About 90 functions read this one pad by absolute address. Everything outside battle is player 1-only by design.
5. **Battle commands:** each battle frame `FUN_D2C80` (the battle) calls `FUN_1121E0(&padCopy)`, which turns the pad
   into command bits (attack, artes, guard, left/right...) plus a 15-entry combo history in a 0x20-byte block at
   `0x12CEBA0`. **Each party actor reads its own block through `actor+0xF0`**: slot 0 → `0x12CEBA0`, slot 1 →
   `0x12CEBC0`, slot 2 → `0x12CEBE0`... That is the PS1's 4-player design, intact. The PSP port simply never fills
   blocks 1-3, so a Semi-Auto party member other than the leader stands still.
6. **Control modes:** menu/save byte per party slot at `0x11CAD38 + slot` (0 Auto, 1 Semi-Auto). Battle setup
   copies them into each actor's `+0x57`; the battle dispatches each actor through a handler table at `0x4E8C60`
   indexed by `+0x57`. The battle-results code `FUN_84210` resets slots 1-3 to 0 after every battle.

## What the mod does

| Feature | Where | How |
|---|---|---|
| 6 C# input players | `InputPatches.cs` | Harmony prefix on `UgxInputManager.Initialize` sets `playerNum = 6` (`ForcePlayerCount`). `Players.Usable` says how many can play: 4, or 6 while Six Person Battle Expansion is loaded; the manager, automatic assignment and field control offer only those. GameNative's setup is the caller, so the native patches are applied here, before it writes its own count. |
| Native player count | `NativePatches.cs` | Immediate operands in `FUN_18940`: count 1 → 6, stick buffer 2 → 12, remap table 0x1C → 0xA8 (and its size in bytes). The remap table's two size compares take a signed byte, so 0x8C/0xA8 (5-6 players) read as huge: both then say "too small" and the resize to the full size runs, which is right. |
| Spinning-camera fix | `NativePatches.cs` | `FUN_57AA0`/`FUN_57F20` guards `cmp edx,[rcx+0x10]` → `cmp edx,1` (`0x57AAE`, `0x57F2F`): they share global latch flags and extra players were clearing player 1's. |
| Keep modes after battle | `NativePatches.cs` | NOP the three `mov byte [0x11CAD39/3A/3B], 0` stores at `0x84C91`, `0x84D31`, `0x84DD1`. |
| Menu tab for everyone | `NativePatches.cs` | Skills menu input `FUN_228AD0` and draw `FUN_224920` gate the Control Mode tab on "selected character == 0" (`r10b`/`ecx`): je→jmp ×5, `cmp r10b,1`→4 ×2, one `jae`→NOP, draw `cmp ecx,1`→4. The toggle already uses `mode[selected]`. |
| Co-op battle input | `CoopBattleInput.cs` | Hook (`NativeHook`) on `FUN_1121E0`. After the original runs for slot 0: for each extra player whose party actor isn't Auto, point the input object's three slice pointers at that player, call `FUN_19DBC0` into a private pad, swap it into `0x8C9180` with that player's previous command state, call the original again, copy the result to the player's block, restore slot 0's pad and block. The blocks are found through the party actors (`Battle.CmdBase`: actor `+0xF0` minus block index `+0x56` x 0x20), not assumed at `0x12CEBA0`: Six Person Battle Expansion moves them into its own memory (six blocks, same spacing) and redirects the game's accesses. |
| Target switching for everyone | `CoopBattleInput.cs`, `Battle.cs` | A fresh target-button press (block +4 bit `0x200`) in any party actor's block makes it the targeting actor (`0x12CEB8D` = index + 1); while its block holds the bit, `FUN_D2C80` sets `0x12CEB7A` bit 0 (pause, like the menu) and calls `FUN_113EA0(actor)` (`0xD448D`), which reads left/right from the PSP pad. `Battle.TargetingBlock` tells targeting from the menu (`MenuOpen` excludes it). For a player 2-4, the paused branch keeps running that player (`RunPlayer`), and the call at `0xD448D` goes through a native stub that swaps their pad into `0x8C9180` for the call (`SetTargetPad`). |
| Drop-in/out mid-battle | `CoopBattleInput.cs` | Slots 2-4's actor `+0x57` follows the menu byte, forced to 0 (Auto) while the player has no device. |
| Controller manager | `ControllerManager.cs`, `ManagerView.cs` | Panel (F1 / hold L3+R3; `OpenKey` turns F1 into F8 while 100% Drop & Steal Rate, which uses F1, is loaded). Any controller navigates (D-pad/stick with repeat; A own row, LB/RB move own device, Y automatic, B closes on release). Per-device choice (player 0-5 or `Players.Off` = -1; one above `Players.Usable` falls back to automatic) saved as `path=player;...` in `DeviceAssignments`; `KeyboardPlayer = -1` turns keyboard+mouse off. `Players.PlayerOf` = saved choice else the automatic order. `Players.BlockAll` zeroes every player's input while open. Player 1 may never be left without a device. `ManagerView` draws it on a uGUI canvas with the game's TMP font (`BorderFont_en`, or Font Replacer's `FontOfEternia_Runtime` when loaded) and the game's character art (`face_pic1-4`, copied to RenderTextures while the title screen has them loaded); without the font it falls back to an IMGUI window. Nothing is shipped. |
| Co-op camera | `CoopCamera.cs` | `CamTargetX` (`0xD3BA3`, the battle camera's load of the followed actor's x) becomes a call to a stub returning our centre while `active`. Spring-smoothed centre + zoom (`CamZoom`, capped by `CoopCameraMaxZoom`), framing every standing party character (kind 1), AI ones and slots past the fourth included (`CoopCameraFrameParty`; off: human players only), plus standing enemies (kind 1, side 1) in the room the zoom limit leaves around the party, split between both sides (`CoopCameraFrameEnemies`; the look-ahead and the keep-in-view clamp use the party only). Stands down in camera mode != 0 (mode 2: scripted, e.g. the battle intro; the game's animation scripts can also take over, `FUN_865B9`). `GuardSnap` undoes the menu's snap to actor 0 (closing the battle menu / leaving submenus resets `CamScrollNow` `0x12CEA98` and `CamScroll`): a jump > 32 px landing within 16 px of `FUN_D6420(actor0.x)` is reverted; other jumps (spell targets) pass. Without a usable ground extension (`BattleGround.Usable`) the zoom stops at 720. The battle won (no enemy standing), the game's zoom setting, the zoom target and the shown zoom (`ZoomNow`) are handed back at once - the victory runs in slow motion, and easing kept it zoomed out for seconds (with Uncrop: green flicker); a zoom we left behind (`written`) is undone when the next battle starts. Spell cameras (mode 1: the spell sets the zoom target; 2+: zoom and scroll targets) keep the co-op framing with `CoopCameraDuringSpells` after the battle's first 240 frames (the intro): we write the zoom target (found after `CamTargetX`: `movzx eax, [CamZoom]; mov [target], ax`, raised only) and, mode 2+, `CamScroll`. |
| PS1 battle radar | `Radar.cs` | The PS1's radar (rules in Lessons below), rebuilt on a uGUI canvas: x at the PS1's fraction of the screen width (the remaster stretches its battle HUD layout the same way), y and glyph size by the height. Player colours are the user's choice (blue, green, yellow, pink), not the PS1's. The PS1's 8x8 glyphs came from its HUD texture, which the remaster lacks (game TMP fonts looked wrong: smooth, no edge; the battle HUD has no TMP text to copy - it's drawn natively), so the markers are the mod's own 5x7 pixel glyphs with a dark border, point-filtered at whole-pixel scale. Shown while a player 2-4 plays (`Radar.Mark`, from the battle input hook; stops while paused), camera mode 0 and an enemy is standing. The purple "on screen" segment follows `CamScrollNow` and the zoom shown (`CoopCamera.ViewWidth`). Characters on Auto: their block's number in its colour, dimmed (blocks 4-5, Six Person's, grey). Setting `Radar`. |
| Battle ground extension | `BattleGround.cs`, `ScissorPatch.cs` | Zoomed past the game's 0x29C, the view reaches below the PS1 picture. A hook (`NativeHook`) on `FUN_10D500` (background dispatcher) records every quad `FUN_11E6F0` draws meanwhile (entry stub copies the primitive and the global draw state `DrawStateA`/`B`, which some stages reset when they finish - quads drawn after that never show), skips the stages' low black fills (`FUN_120F70` entry stub, y >= 0x60 while recording), then fits the ground grid with a homography and draws rows below/beside it mirroring the texture strips (one texel inset at the far edge: no seam). `ScissorPatch` turns off the full-width scissor while zoomed out. Side columns copy a drawn column only by a pattern read from the bottom row: a repeating period (`Period`, confirmed by two columns), else a steady u step through one wide texture (`Step`, u shifted on), else the old 256-wrap guess; an unknown column in view fails the frame (repeating the edge column made stripes that changed as the camera moved). Six failed frames latch `failed` for the rest of the battle (reset when the hook hasn't run for a second): the camera keeps to 720 instead of flipping in and out. |
| Battle menu for everyone | `Players.cs`, `Plugin.cs`, `CoopBattleInput.cs` | The menu button (command bit `0x10`) in any slot's block opens the battle menu and records the owner in `0x12CEB8C` (block + 1); `0x12CEB7A` bit 0 = menu open / paused (Start pauses with no owner). The icon row (`FUN_10F770`) reads the owner's block (+8 pressed buttons/D-pad, +0 held dirs), the submenus read player 1's pad. Players 2-4's pads lack menu latches (helpers are player 1-only), so while the menu is open `Players.ShareWithPlayer1` gives player 1's input the owner's devices only (`Players.MenuOwner`; every device when paused with Start, no owner) and the hook copies block 0 into the owner's block (others cleared, no pad swapping). Another player holding a direction mid-combo can't move the owner's cursor. |
| Field control | `Players.cs`, `Plugin.cs`, `ControllerManager.cs` | `Settings.FieldControl` (manager's last row). While no battle runs (input hook not run within 1 s, unless its last frame was paused and the pause flag is still set: battle submenus like Formation stop the battle frames; the actor list outlives the battle), `Plugin.Update` sets `Players.FieldPlayer` and `Desired` gives player 1's input that player's devices (only if they have any); reassigned the moment a battle starts or ends. |
| Character choice | `CharacterChoice.cs`, `Players.cs`, `CoopBattleInput.cs`, `ControllerManager.cs` | Off by default (`ChooseCharacters`). Each person picks a party seat (`PlayerCharacters`); while a battle runs (the input hook ran within 1 s - the actor list outlives the battle) `Players.Desired` hands seat N's input player the chooser's devices, seats 5-6 (Six Person) have their own input players 5-6 (with `ForcePlayerCount` below 6, a free one is routed into block 4/5: `InputOf`), unpicked seats play Auto (`ChosenSlot`; the leader too: input player 1 blanked, `WaitRelease` keeps the battle menu from re-toggling on a held button, `LeaderAfterBattle` restores its mode after the results). Party and names: Six Person's own list (found by its code, `mov r11, imm64` before `movzx edx, word [r11+rcx*2]`) and per-seat name table (0x40 per seat, validated against base-game names), else the game's list by id. Camera, radar, rumble and menu owner follow the routing. |
| Device assignment | `Players.cs` | Once a second: `SetInputDevices` on each `UgxInputPlayer` (keyboard+mouse to `KeyboardPlayer`, controllers in deviceId order). Automatic controllers go around players taken by saved choices or the keyboard (`PlayerOf`). Players without a device get zeroed input (`InputPatches.cs`) - otherwise an empty device list listens to every device and mirrors player 1. |
| Slot modes follow controllers | `SlotModes.cs` | Writes `JoinMode`/0 to `0x11CAD38+slot` when a player gains/loses a device or the party changes (save load). A human slot already on Semi-Auto/Manual is never overwritten; a slot set to Auto because its controller dropped remembers its mode and gets it back on reconnect (forgotten when the slot's character changes). Manual (2) is offered by the game's Skills tab only when the global flag `0x11CAE9A` is set (max choice = flag + 1); the mod doesn't change that. |
| Per-player rumble | `RumbleRouter.cs` | Hook (`NativeHook`) on `FUN_8E320(type, flags, hit, attacker, victim)`. At its end the game requests rumble (strength 0.6, 6 frames, played on player 1) only when the option `[0x6449E0]+0x21` is on and the attacker - else the victim - is the party actor in command block 0 (`+0x56 == 0`): players 2-4's characters never rumble. The hook leaves that alone and applies the same rule to blocks 1-3 (skipped while paused, like the game): `UgxInputManager.SetVibration(0.6, player)` / `StopVibration`, queued for `Update`. |
| Compatibility check | `Compatibility.cs`, `Sites.cs`, `Features.cs` | SHA-256 of `GameNative.dll` vs `KnownSha256` decides the label (and, with `StrictVersionCheck`, whether to stay off). The gate is `Features.Check`, run in the `Initialize` prefix before anything is patched: `Sites.Resolve` finds every site by signature (known address, else cache, else search; on the known build a site whose neighbours another mod hooked is accepted if its own instruction matches), `Rva` takes the found addresses, and each feature (Core, KeepModes, MenuTab, CoopBattle, Rumble, Camera, Ground) is on only if all its sites resolved (plus cross-checks: Pad/PadHeld, BattleFlags/HitPaused). Everything needs Core. Patches re-check their instruction bytes. |
| Uncrop battle view | `UncropCompat.cs` | Uncrop 1.7+ (BepInEx 6, via the bridge) draws battles in the PS1's full view: `BattleView` sorts each primitive-drawer batch by vertex depth and texture, and once a frame (`StartRenderCore`) decides whether it is a "scene frame" - some batch at depth 300-499, where characters sit. Only then do characters and weapons get the scene viewport (scaled); otherwise everything without a stage texture (`^(ef\d|jef0|s\d+_)`) gets the menu viewport. Zoomed out past 0x29C, depths drop, frames came up without that band, and characters were drawn unscaled over the scaled ground: floating, flickering. `UncropCompat` reads `BattleView.Active` (reflection) and postfixes `StartRenderCore` to set `sceneFrame`/`lastSceneFrame` while a battle runs zoomed out; if that can't be patched, `LimitZoom` keeps the co-op camera at 0x29C (1.9.2's behaviour). Frames that look like a menu window (`MenuPanel`: two whole-screen layers or a big window) are left to Uncrop's own verdict - only while the battle is paused: a big spell's full-screen wash looks the same, and left to Uncrop it was drawn over the side bars. Found with the debug build's `Debug/UncropProbe.cs` (`[Debug] UncropFullZoom`: logs `Classify`'s verdict per batch). |
| Water's Edition camera hand-off | `WaterCompat.cs` | Water's Edition (an on-disk GameNative.dll patch) eases and writes the battle scroll/zoom from its hook in `FUN_10D500` (`0x10D515`), over ours. It publishes a block tagged `WATERCOOPCAM-v1` (found by tag in a data section): version 1, RVA of its Camera setting (0 Vanilla, 1 Water, 2 Co-op), RVA of a "co-op active" byte. Its camera stands down while the setting is Co-op and the byte is 1. We set the byte while the co-op camera is enabled and switch Water → Co-op in battles with 2+ players (back when fewer play). Its hook on `FUN_8E320`'s entry turns our per-player rumble off (site not found). |
| L2/R2/L3 for players 2-4 | `CoopBattleInput.cs` | The pad builder takes L2/R2/L3 (`0x40000`/`0x80000`/`0x100000`) from the player's action entries in the remap table (`+0x120`, `+0x150`...: one 24-byte entry per action, bytes held/pressed/released), which `FUN_57AA0`'s second half fills from the physical buttons (list of `{int action; vector<int> buttons}` pointers, `lea rbx`/`lea r9` after `imul r15d, r12d, 0xAE`). That helper is player 1-only (latch fix); letting just its second half run for others spun the field camera again. `MapButtons` fills player p's entries while `BuildPad` runs and restores the slice after. |
| Water's Edition controls for players 2-4 | `WaterInput.cs` | Water's Overlimit (L3 / F6, `.wx156`) and Artesphere page (L2/R2, `.tecode`, hooked into the per-actor command code `0x113BC0`/`0x114AD2`) checks run `cmp byte [actor+0x56], 0 ; jne` and then read the PSP pad: player 1 only. Found by code in Water's sections, each check jumps to a stub: block 0 reads the pad as before, a block a player 2-4 plays this frame reads that player's held word (`SetHeld` from `RunPlayer`), AI blocks skip; the following pad reads (and the F6 byte, GetAsyncKeyState(VK_F6)) are redirected to the stub's scratch word, F6 counting for the keyboard's block. |
| Watermark | `Plugin.cs` | IMGUI label, top-right, main menu only: hidden while the area id at `0x11CAFC4` is non-zero (it is 0 on the title screen; the party list is *not* empty there - it holds Reid). |

## Source layout

```
src/
  Plugin.cs           BepInEx entry, per-frame loop, watermark
  Settings.cs         all config entries
  Native.cs           Rva (every address), Actor (field offsets), Native (module base, safe patching)
  Compatibility.cs    GameNative.dll fingerprint, watermark status text
  OtherMods.cs        other loaded mods for the watermark (BepInEx plugins + native modules in the game folder)
  Sites.cs            finds every GameNative spot by code signature (survives game updates), caches per build
  Sites.Generated.cs  the signatures - generated by research/gen_sigs.py, don't edit by hand
  Features.cs         which sites each feature needs: which features are safe to turn on
  Players.cs          device -> player assignment (automatic order + saved manual choices)
  ControllerManager.cs  in-game controller manager (input, assignment, IMGUI fallback window)
  ManagerView.cs      the manager's game-styled window (uGUI + the game's fonts and character art)
  CoopCamera.cs       co-op battle camera
  InputPatches.cs     Harmony patches on the C# input layer
  NativeHook.cs       function hooks in GameNative, written once (moved first instructions + jump; MonoMod as fallback)
  NativePatches.cs    code patches in GameNative
  Battle.cs           actor helpers (party slot from command block pointer)
  CoopBattleInput.cs  battle input hook
  SlotModes.cs        menu-side control modes
  RumbleRouter.cs     rumble hook
  BattleGround.cs     battle ground extension (zoomed-out co-op camera)
  ScissorPatch.cs     lets the battle picture reach the bottom of the screen while zoomed out
  WaterCompat.cs      Water's Edition camera hand-off
  WaterInput.cs       Water's Edition Overlimit / Artesphere pages for players 2-4
  UncropCompat.cs     Uncrop 1.7+ battle view: zoomed-out battle frames kept as scene frames (full co-op zoom)
  SixPersonCompat.cs  Six Person Battle Expansion: faster answers to its memory checks (its FPS cost)
  Seats.cs            who sits where, as pure logic without Unity (SeatRules.Effective / Swap); tested by research/tests/run.ps1
  CharacterChoice.cs  each player picks the party member they play in battle ([Coop] ChooseCharacters, off = standard; PlayerCharacters = seat per player, e.g. 3,2,1,4; also the controller manager's "Choose characters" row + a P1-P4 row per member). Seats 1-4: Players.Desired hands that seat's input player the chooser's devices; seats 5-6 (Six Person): a free input player is routed into block 4/5 (CoopBattleInput.InputOf); an unpicked seat plays Auto, the leader too (input player 1 blanked, its mode restored after the results). Party and names come from Six Person's own list (found via its code: mov r11, imm64 before movzx edx, word [r11+rcx*2]) and per-seat name table (0x40 per seat), else the game's list by id. "In battle" = the input hook ran within 1 s (the actor list outlives the battle).
  Debug/ResearchTools.cs   debug build only (COOP_DEBUG): memory scan, peek/poke, dumps, verbose logs
  Debug/RosterUnlock.cs    debug build only: [Debug] UnlockRoster adds every playable character to the party list (testing six-person battles)
  Debug/BotPlayers.cs     debug build only: [Debug] BotPlayers adds up to 5 virtual gamepads that play battles by themselves (pinned to players 2, 4, 5, 6, 3)
  Debug/TestDriver.cs     debug build only: [Debug] TestDriver plays from a command file on a virtual pad, in the background (research/playtest.py)
  Debug/HeapCheck.cs      debug build only: [Debug] HeapCheck walks the game's free memory and names who owned a damaged block
  Debug/CameraDiag.cs     debug build only: once a second in battle, camera modes, zoom and party positions
bridge/               BepInEx 6 Bridge (separate plugin, shipped in the same zip): runs BepInEx 6 plugins on BepInEx 5.
  src/Core/           stand-in for BepInEx.Core 6.0 (attributes, config forwarded to BepInEx 5, logging + interpolated handlers)
  src/UnityMono/      stand-in for BepInEx.Unity.Mono 6.0 (BaseUnityPlugin: Config + Logger from [BepInPlugin])
  src/Loader/         the BepInEx 5 plugin: resolves those assemblies to the stand-ins, finds and starts BepInEx 6 plugins
  build.ps1           builds all three (BepInEx 5's BepInEx.dll is referenced under the extern alias BE5)
build.ps1             csc build (release or -DebugBuild), installs into the game
research/             analysis scripts (Capstone/pefile, Ghidra headless); decomp output is not shipped
```

The build uses the .NET Framework `csc.exe` that ships with Windows, so the code is **C# 5**: no `$""`, `?.`,
`nameof`, expression-bodied members or auto-property initializers. References: the game's `Managed\` DLLs plus
`BepInEx\core` (BepInEx, 0Harmony, MonoMod.RuntimeDetour, MonoMod.Utils).

## Address reference (game 2.0.0, GameNative.dll SHA-256 6488BE2C...849B)

The supported build is now 2.1.0 (`ADECC03B...94D8`, the 2 Nov 2026 patch): most of these moved (code by about
+0x7A0..0x8A0, globals by about +0xFC0) - `Rva` and `research/gen_sigs.py` have the 2.1.0 addresses. 2.1.0 added the
Special Skill Shortcut buttons: the command builder now starts at `0x1129C0` (new prologue) and the Auto handler
(`0x722F0`) also reads the command block. Actor size, pad size and the per-player input strides didn't change.

| RVA | Meaning |
|---|---|
| `0x18940` | `FUN_18940` input setup (count, buffer sizes) |
| `0x57768` / `0x57AA0` / `0x57F20` | poll loop / button-latch helper / Switch remap helper |
| `0x5D2D0` / `0x19DBC0` | input → raw PSP pad / pad builder (`pad, rate, flag`) |
| `0x1121E0` | battle command builder (pad → slot 0 block) |
| `0xD2C80` | battle main; actor loop over 13 actors, handler table `0x4E8C60[actor+0x57]` |
| `0x84210` | battle results (writes modes back, resets slots 1-3) |
| `0x8E320` | apply hit (rumble decision at its end, `0x8E895`) |
| `0x228AD0` / `0x224920` | Skills menu input / draw |
| `0xD6420` | battle camera scroll from x: `-(x >> 4)`, clamped to the field; stored at `0x12CEAB8` |
| `0x12CEB78` / `0x12CEB7F` | battle camera zoom setting (0x200 closest .. 0x29C game max) / camera mode (0 normal, >= 2 scripted) |
| `0x12CEAB8` / `0x12CEA98` | camera scroll target / scroll shown now (eases toward the target) |
| `0x11CB80` / `0x1A07D0` | PS1 GTE-style object transform / perspective projection |
| `0x6449F8` | input object pointer |
| `0x8C9180` | PSP pad (0x144 bytes) |
| `0x11CAD10` | party member ids (4 × short) |
| `0x11CAFC4` | current area (2 × short); 0 on the title screen |
| `0x11CAD38` | control mode per party slot (byte) |
| `0x111A674` | Skills menu: selected character |
| `0x12CEBA0` | battle command blocks (0x20 per slot) |
| `0x12CECD8` | pointer to battle actors (13 × 0x248) |
| `0x862E72` / `0x862E78` | rumble request frames / strength (player 1) |
| `0x6449E0` | game options object (pointer); `+0x21` rumble on |
| `0x12CEB7A` / `0x12CEB8C` | battle flags (bit 0 menu open / paused) / battle menu owner (block + 1) |
| `0x12CEB8D` / `0x113EA0` | targeting actor (index + 1) / target switch (`FUN_113EA0(actor)`, called at `0xD448D`) |
| `0x85FF78` / `0x85FF70` / `0x85FF68` | callback slots: GetInputInfo / GetStickInfo / InitializeInput |

Actor fields: `+0x10` x, `+0x12` y (world units = 1/16 PS1 pixel; battle view is 320 px wide), `+0x3C` kind
(1 = character), `+0x51` side (0 party), `+0x56` command block index (0 = player 1's), `+0x57` control mode, `+0xF0` command block.

## Lessons learned (don't repeat these)

- **Don't leave the remap table at 1-player size** with count > 1: the load-save menu reads it per player and crashes.
- **Raising the count without the helper fix spins the battle/field camera**: the per-player helpers share global
  latches. Blanking players 2-4's input does *not* fix it.
- **`0x576F20` (battle mode copy) is not live during battle.** Read control modes from the actors (`+0x57`).
- **The debug-info exports (`DebugInfoFunctions_*`) are all stubs** returning 0 in the release build.
- **`FUN_11CB80(rot, pos)` places an object in front of the camera; it isn't the camera.** Battle drawing is 2D:
  screen x = x/16 + scroll(`0x12CEAB8`) + 160.
- **Don't use the Input System's `wasPressedThisFrame` in plugin code here** - controller presses were missed (keyboard
  presses mostly worked) even with updateMode = ProcessEventsInDynamicUpdate. Compare `isPressed` with the previous
  Update's value instead (`ControllerManager.Pressed`).
- **Native hooks may run off the Unity main thread.** Queue work (as `RumbleRouter` does) for `Update`.
- **MonoMod's `NativeDetour` trampoline is "undo-call-redo"** (MonoMod.RuntimeDetour 22.1, checked in its IL): every
  `original(...)` call restores the function's first bytes, calls it, and writes the jump back. Up to 1.6.2 the three
  detours (`FUN_1121E0` once per player per frame, `FUN_10D500` every frame, `FUN_8E320` per hit) so rewrote game
  code all battle long. Fine on a PC; the prime suspect for the black screen under Android translators (FEX/Box64),
  which retranslate rewritten code (unconfirmed: nobody here can test Android). `NativeHook` replaces it: the
  function's first whole instructions move to a stub once (`Length` knows prologue instructions and refuses anything
  position-dependent; `research/check_hook_len.py` checks it against Capstone on every function, 0 wrong on 2.0.0
  and 2.1.0), MonoMod stays as the fallback. For the same audience: `Native.Write` flushes the instruction cache,
  stub data (written every frame) sits on its own page away from stub code, and the ground patches go in at startup
  with the input hook.
- **Six Person Battle Expansion 2.3 checks the bytes of the whole battle function (`FUN_D2C80`, its log says
  "D2C80..D51E4") at startup** and stops ("NATIVE_DEPENDENCY_REFUSED") if anything differs - the Party Editor then
  never appears. Our two patches inside it (`TargetSwitchCall`, `CamTargetX`) therefore go in at the first battle
  frame (`CoopBattleInput.PatchBattleFunction`), after its check. Don't move them to startup.
- **Six Person Battle Expansion 2.3 alone cost ~25 FPS** (59 -> 34, co-op off): `WindowsTemplateHost.NativeDataRange`
  VirtualQuery'd every region of each checked range, twice a frame over two 50 MB texture buffers - 93% of the main
  thread in `ZwQueryVirtualMemory`. `SixPersonCompat` (Harmony on that method) answers ranges in GameNative's image
  from a region snapshot (2 s) and remembers other answers for 1 s: back to 59. Found with `research/sample_game.ps1`
  (samples the main thread from outside, names ntdll functions and callers) plus the debug build's method lookup
  (`BepInEx\cache\eterniacoop-lookup.txt`, `CodeDiff.cs`). Profile before guessing: the bridge was the first suspect
  and cost nothing.
- **Adding a patch, hook or data address? Add a site to `SITES` in `research/gen_sigs.py`** (for an address, any
  instruction that reaches it RIP-relative - `gn.py refs`), regenerate, and list it in its feature in `Features.cs`.
  Never hardcode an RVA in code: take it from `Sites` / `Rva`, or it won't follow a game update.
- **Game patches move globals referenced through a base register too** (`[r13 + 0x11cad38]` with r13 = module base,
  `[rcx + rsi + 0x12ceba4]`). `gen_sigs.py` wildcards displacements that are module offsets (`module_disp_offset`),
  not only RIP-relative ones - 2.1.0 broke TargetActor and TabConfirm that way. A function whose prologue changes
  (the command builder in 2.1.0) is better found through a site inside it: `Native.FunctionStart` walks `.pdata`.
- **Six Person Battle Expansion switches itself off silently on a game version it doesn't know** (2.4 knows the hashes of
  2.0.0 and 2.1.0 only; on 2.2.0 its log stops after "starting"): the party stays at four and players 5-6 do nothing. The
  mod logs it at the first battle (`NoteSixPerson`). Check its version before testing six players.
- **Working out whether Six Person works:** its assembly being loaded proves nothing (previous point). `CharacterChoice.SixSeen`
  notes every battle frame whether the battle has six command blocks; `SixPerson` (and `Players.Usable`) follow it.
  Six Person 3.9 (game 2.2.0) also stops itself (`NATIVE_DEPENDENCY_REFUSED`, "Equipment draw and frame cleanup") when Artes
  Character Renamer moves the equipment screen's Lv/HP/TP: `EquipmentLvShift = 0` in `CharacterNames.cfg` avoids it. It turns its
  save notice's controls off if `GetInputInfo`/`GetStickInfo` are patched when it starts, so ours go in from `Initialize`
  (`InputBlanking`).
- **`UnityEngine.CoreModule` has no `Location` under BepInEx 5** (its preloader loads a changed copy from memory); SPBE's
  Character Add-On 2.8 stopped with "registration unavailable. Invalid path". The bridge (1.0.3) answers with the file's path.
- **Who plays whom is one object** (`CharacterChoice.Routing`), published after `SetInputDevices`; the battle hook takes it once per
  frame (`route`). Don't read `Players.HasDevice` or the live routing in the middle of a hook.
- **Water's Edition 0.14.217 only installs on game 2.1.0** (`patch.json`, `base_sha256`); no 2.2.0 version as of 31 Dec 2026.
- **A new battle doesn't get a new actor list.** The battle actors stay at the same address from battle to battle (and a
  retried one), so "the pointer changed" never fires after the first battle: 1.9.6 kept the camera handed back to the
  game after the first win (CycloBig69). `CoopCamera` counts a new battle when battle frames resume after 3 s without
  any and the last frame wasn't paused (Formation and other battle submenus stop the frames too, but come from the
  paused battle menu), or when enemies stand again after a win. Testing several battles in a row on an early save:
  `[Debug] UnlockRoster` + `BotPlayers` (six characters win where three die); keyboard = player 1 for menus/field.
- **Character records and learned artes (2.1.0, found 2026-11-18 for testing late-game spells on an early save).**
  0xD0 bytes per character id from 1, starting 0x8F0 before the party list (`0x11CB3E0`): +0 id, +2 level, +4 EXP,
  +8 EXP to next level, +0x34 max HP, +0x38 HP, +0x3A max TP, +0x3E TP; +0x7A the learned artes as a zero-ended list of
  arte ids (the Skills screen counts its non-zero bytes when it opens). Arte ids follow Artes Renamer's config order:
  Reid 0x01-0x18, Farah 0x19-0x2A, Craymel artes from 0x36 (Nurse 0x37, Spread 0x47), Ras 0x66-0x69, Chat 0x6A-0x6F
  (Eternal Throw 0x6F; Six Person shows Chat's list by its own count, so adding to it didn't show). EXP in memory makes
  the next win run the game's own level-ups; the cap is level 250 at 20,000,000 EXP (no per-level table: a formula).
  Debug build: `[Debug] MaxLevels`, `UnlockArtes`, `ExtraArtes` (hex ids per character) do this outside battle. "Retry Battle" restores the records from before the fight. Nurse
  and other spell cameras are camera mode 2 for ~0.4 s. Debug build: `[Debug] HealParty` refills HP/TP outside battle;
  bots also press L3/L2/R2 (Water's Overlimit/Artesphere). `[Debug] BotDropCycle` unplugs a bot (players 5, 6, 2 in turn) for 8 s of every 24 (drop-out/rejoin: the slot goes Auto mid-battle and back); the debug build logs rumble per command block -> input player every 5 s. Tested 2026-11-19: drop-out/rejoin, rumble routing, 60 FPS with six characters + Uncrop + Six Person, Water's Overlimit check reading player 4's L3 on Farah (Water's mages have an EX gauge, no Overlimit).
- **Test in the background, not with computer use:** `python research/playtest.py -t 60 "battle 40; won 60; state; shot x"` with
  `TestDriver = true` (commands listed at the top of `TestDriver.cs`). The game normally stops and drops every button when its
  window isn't active (`UgxFocusManager` / `UgxInputManager.OnApplicationFocus`); the driver switches that off, and disables
  real gamepads. Title: Start leaves the prompt, A confirms, B goes back. Start the exe directly with `SteamAppId=3470960` set,
  not through Steam: Steam Input would take the user's controller. Tutorial windows pause battles (A closes them; the driver does).
- **The game blocks a new controller whose stick is held still** (`UgxInputDeviceWrapper.OnInputEvent`: stick away from neutral and
  unchanged for the first 0.5 s = broken pad; its events are marked handled until 5 neutral ones). Bots let go for 1 s after
  rejoining; a "replugged player doesn't respond" while holding the stick is this, not the mod.
- **Let Six Person finish starting before a test changes anything.** Its setup (3.9) runs in five phases after a save loads; until
  the last, six members can fight but its safety code isn't in yet, the Character Add-On doesn't register and the Party Editor is
  limited. Writing the party list or character records, or hooking the game's alloc/free (`HeapHooks`) during that time stops it at
  phase 3 for good, silently. Dec 2026: this made battles crash (`0x268F30`, the 342,000-byte battle file buffer `0x8669E8`
  overflowing) that never crash for players - started fully, it checks that size and loads in batches. `TestDriver.SixReady` waits;
  the driver's `six` command shows the phase. Its save notice reacts only while the game's window is active (the driver patches that).
- **To test Cress and Arche:** load, answer the notice (right, A, right, A = fresh add-on progress, in memory), Formation, X = Party
  Editor. A member picked there is only in Six Person's own list, not in the game's (`PartyIds`): use `CharacterChoice.Party()`.
- **R3 is the game's Auto toggle for the leader**, so L3 + R3 (controller manager) also switched it: `LeaderToggle` takes that back
  (only for L3 + R3 on the controller that drives the leader; a mode changed by anyone else stays).
- **An edit in the manager starts from what is shown but must not save all of it:** a pick that can't be played right now
  (smaller party) is shown as something else. `SeatRules.Edit` saves the choice closest to the saved one that gives the wanted
  result, or refuses (fewer input players than people: somebody has to play the leader).
- **Testing the release build:** it has no test driver. A throwaway BepInEx plugin with virtual gamepads does it (focus patches
  and the save notice as in `TestDriver`); remove it afterwards.
- **`research/dumpinfo.py <crash.dmp>`** prints a dump's exception, registers and the GameNative addresses on the stack.
- **When a battle crashes, read the crash dump before blaming the mod** (`%TEMP%BANDAI NAMCO Entertainment...Crashes`,
  exception + CONTEXT streams), then compare the code in memory with the file: on 2.1.0 the crash was 100% Drop &
  Steal's NOPs at 2.0.0's `0x72382`, inside the Auto handler.
- **Signatures stay out of a function's first 16 bytes** (`HOOK_ZONE`): other mods hook functions there (something
  hooks `FUN_110120`), and a signature covering a hook stops matching.
- **PowerShell `Set-Content` writes a BOM; BepInEx config tolerates it, other tools might not.**
- **Zooming the battle camera past ~730 reaches below the picture.** The zoom is a real camera distance; each stage's
  background routine (table `0x4E8E90`, 120 entries, dispatched by `FUN_10D500` on the stage number `0x12D0EB2`)
  draws its ground as a perspective grid of quads (`FUN_11E6F0`) only as far as the PS1 screen needed. The viewport
  is the full screen; what looked like a fixed viewport was two things: stages that reset the global draw state
  (`0x594300`, `0x865A10`) when they finish - quads drawn afterwards are bound to the wrong texture and never show
  (the forest) - and the full-width scissor. `BattleGround` draws with the state captured at the stage's last quad.
- **Debug a draw by tinting and gapping it.** Colour modulation `prim+0x50` (0x80 = unchanged) and skipping every
  other column showed at once which rows were ours and whether they reached the screen at all.
- **The PS1 battle radar** (requested by 7RussiaSushi) **has no code left in GameNative** (2.1.0: no function walking
  the actor table `0x12CFC98` draws it; the constants below appear nowhere). It has to be drawn new. **The PS1 original**
  (Tales of Destiny II USA, `SLUS_013.55`, from the user's own disc - battle code is in the main executable, base
  0x80010000; PS1 actors are 0x200 bytes, list pointer at `0x80101B60+0x1CC`, x at +8, height at +0xA, kind at +0x34,
  side at +0x49, controller at +0x4E, controller active at +0x4F) draws it in `0x80060954`, called from the battle HUD at
  `0x80061744`:
  - **Shown only in multiplayer:** each frame `0x80060DA8` clears flag `0x199E` bit 0x80 and sets it if any of the 4
    party actors has a controller other than player 1's (+0x4E != 0) that is active (+0x4F != 0). Also only in battle
    states 0-2 and 6.
  - **Markers** (8x8 sprites from the HUD font strip at v = 0xF8, u = glyph x 8): for each actor of kind 1 or 3,
    left x = `(x >> 7) + 156`, top y = `(height >> 6) + 44` (+48 for glyph 11), so fliers sit higher. Party: glyph =
    controller + 1 (the player's number; glyph 11 for kind 3), colour per player from `0x800B733C`: P1 F0C080 orange,
    P2 80C0F0 blue, P3 90F090 green, P4 C080F0 purple. Enemies: glyph 13 ("E"), F04040 red; with flag bits 2-3 of
    `0x80101B60` set, status 8 / 10 recolour it (C080F0 / 40F0F0).
  - **Lines at y = 51:** the whole field in red (800000), x 140..224; the visible screen in purple (400080), 40 px
    wide, at `160 + v .. 200 + v` with `v = (-scroll(x of the camera's actor) - 160) >> 3` (`0x80062C60` is the PS1
    `FUN_D6420`). Scale: 1/8 of a screen pixel, 1/128 of a world unit.
- **Battle stage selection** (research, unfinished): the two "start a battle" functions store the encounter's stage
  into `0x11CAFC4` (`0x199E7B` field encounters, `0x1AC3E7` scripted), read later at `+0xBA4` of the battle data
  block (`0x11B793`, `0xD6575`). Redirecting all four switched the stage routine but not the background art (still
  the map's), so forcing a stage needs the art loader found too.

## Updating after a game patch

The mod adapts to most updates by itself: every spot it uses has a code signature (`src/Sites.Generated.cs`), and on
an unknown `GameNative.dll` `Sites.Resolve` searches for each one (unique match / exact copy count / constraint,
data addresses decoded from the instruction found). The watermark then says "adapted to a game update"; results are
cached per build in `BepInEx\cache\EterniaCoop-sites-<hash>.txt`. To make the new build the supported one:

1. `LogOutput.log` lists every moved site as `Name: 0xOLD -> 0xNEW` (and sites not found). Sites not found need
   research: re-find them by their old signature / code pattern with `research/gn.py` (`refs` finds RIP-relative
   anchors for a data address) or Ghidra (`research/decomp.ps1`).
2. Put the new addresses (and data targets) into `SITES` in `research/gen_sigs.py`, run `python -I gen_sigs.py`
   (regenerates `src/Sites.Generated.cs`; it fails if any signature isn't unique), then update the defaults in `Rva`
   and `Compatibility.KnownSha256`.
3. Check with `python -I sim_update.py 1` (simulated update) and a debug build (its site self-test searches every
   site from scratch and must report N/N). Retest: menu load (remap crash), field camera (spin), battle with 2+
   players, battle menu as player 2, battle end (modes kept), Skills menu tab for slot 2, save + reload.

## Research workflow

- `build.ps1 -DebugBuild` enables the tools in `src/Debug/ResearchTools.cs` (hotkeys listed at the top of that file),
  e.g. F5/F6/F7 memory scan to find a byte that flips with an in-game toggle, Numpad 1 to dump battle actors.
- `research/gn.py` (Python + Capstone + pefile): `dis`, `func`, `refs` (xref index over .pdata functions), `export`.
- `research/decomp.ps1 <out.c> <rva...>`: Ghidra headless decompile using `research/ghidra_scripts/DecompileAt.java`
  (expects a tools folder - `$env:EC_TOOLS`, default `..\tools` beside the repo - holding Ghidra in `ghidra\`,
  JDK 21 in `jdk\` and the analyzed project in `ghidra_projects\`).
- Scripts find the game through Steam; set `TOE_GAME_DIR` to override (`find-game.ps1`, `research/gn.py`).
- Don't redistribute decompiled game code; `research/decomp/` stays local.

## Testing checklist

One controller + keyboard is enough for most tests (`KeyboardPlayer = 1` makes the keyboard player 2):
title → load save (no crash), field (camera still), battle (player 2 controls slot 2), battle end (Semi kept),
Skills menu (tab visible for slot 2), unplug player 2 mid-battle (character goes Auto), rumble on player 1's hits
only. With real extra controllers or Parsec: players 3-4, rumble on their own controllers.
