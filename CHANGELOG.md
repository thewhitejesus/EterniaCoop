# Changelog

## 2.1.0 - 2026-12-31
- **Up to 6 players, with Six Person Battle Expansion.** Players 5 and 6 control its 5th and 6th party members, with
  their own controllers, rumble, radar number and colour, target switching and battle menu. The controller manager shows
  P5 and P6 while that mod is installed; without it nothing changes. An existing `ForcePlayerCount = 4` (the old
  default) becomes 6. Thanks to KaiKiske for the request.
- Opening the controller manager with L3 + R3 during a battle no longer switches the leader to Auto (R3 is the game's own
  button for that).
- With Six Person Battle Expansion, a fourth party member picked in its Party Editor is now controlled by player 4 (they
  stayed on Auto when the story party has only three members).
- If Six Person Battle Expansion is installed but doesn't support your game version, the log now says so and players 5
  and 6's controllers go back to the other players. Saved choices for them wait until it works again.
- **Works better next to Six Person 3.9 and its Character Add-On 2.8**: the add-on no longer shuts itself off at startup (this needs
  BepInEx 6 Bridge 1.0.3, included), and neither do Six Person's save notice controls.
- Swapping characters mid-battle no longer carries over the last player's held buttons or combo.
- **Character choice:** two people can no longer end up on the same character, and nobody is left without one when the
  party or the number of players changes. Taking someone's character swaps the two of you, and nobody else's saved pick
  changes - also one that can't be played at the moment because the party is smaller.
- If a player's controller drops while they pick a target, the battle carries on instead of staying paused.
- A hit's rumble can no longer get lost when two land at once.
- `AutoAssignControllers = false` is respected when a battle starts or ends too.
- Steadier after game updates: the co-op setup is checked in full before anything is changed and put back if a step fails, and the camera needs every
  address it writes to. Removed two `[Advanced]` switches that could only break the game (`ScaleRemapBuffer`,
  `HelpersPlayer0Only`), and `JoinMode` now only takes 0 or 1.

## 2.0.0 - 2026-11-19
- **The victory pose is framed on the party again.** When the last enemy fell, the co-op camera froze where the fight
  ended - often far to the right, where the enemies were - and the victory pose, which puts the party back in
  formation around the leader, could end up off screen. The camera now glides to the leader for the pose. A win by a
  spell also keeps the game's zoom while the spell's camera finishes. Thanks to TenshioftheRain for the report.

## 1.9.9 - 2026-11-19
- **No more coloured flashes in the side bars during big spells** (with Uncrop, zoomed out). Some spells wash the whole
  screen in one colour (Dragon Swarm's whiteout, grey or green washes); zoomed out, the mod took those frames for a menu
  window and let Uncrop draw them across the whole 16:9 screen. Menu windows only open while the battle is paused, so
  only then does the mod check for one now.

## 1.9.8 - 2026-11-18
- **Big spells no longer cut the co-op camera's zoom for the rest of the battle.** Screen-filling spells (Meteor Swarm,
  and others with their own camera) hide the stage's ground while they play; the ground extension counted every one of
  those frames as "this stage can't be extended" and, after six, kept the camera at zoom 720 until the battle ended.
  Frames under a spell's camera no longer count, and only failures in a row do.

## 1.9.7 - 2026-11-18
- **The co-op camera works in every battle again, not just the first.** 1.9.6 hands the camera back to the game when
  the last enemy falls (for a clean victory screen), and it only took it back when it saw a new battle - but the game
  keeps its battle characters in the same place every battle, so after the first win the camera stayed centred for
  the rest of the session. The mod now recognises a new battle by the battle starting up again. This also fixes the
  camera steering a retried battle's opening. Thanks to CycloBig69 for the report.

## 1.9.6 - 2026-11-17
- **Spells no longer zoom in on one character in co-op.** Some spells and artes (Nurse, Eternal Hammer) move the
  camera themselves and zoomed in close on player 1, leaving the other players off screen. While two or more play,
  the co-op camera now keeps everyone in view during spell cameras; a spell that zooms out further still does. Turn
  it off with `CoopCameraDuringSpells = false`. Thanks to TenshioftheRain for the report.
- **No more green flicker at the end of a zoomed-out fight** (with Uncrop): the camera now goes straight back to the
  game's zoom when the last enemy falls, instead of easing back through the slow-motion finish.
- **No camera whip with big parties.** When the whole party doesn't fit on screen, the camera now frames the players
  and fits in as many AI characters as there is room for, smoothly - before, it flipped between the two as players
  crossed the field. And when the last enemy falls, the camera no longer jumps to the leader before the victory pose.

## 1.9.5 - 2026-11-15
- **Menus are no longer cut off with Uncrop's battle view.** After a zoomed-out co-op battle, menus like Skills were
  drawn as if they were the battle - blown up and cut off at both sides - and battle submenus (Skills, Strategy,
  Formation...) opened that way for a moment. The mod now keeps telling Uncrop "this is the battle scene" only while a
  fight is actually on screen. Thanks to zarusama for the screenshot.

## 1.9.4 - 2026-11-15
- **L2, R2 and L3 work for players 2-4 in battle.** The game turns buttons into its own actions in a helper the mod
  keeps to player 1 (it spun the camera otherwise), and L2/R2/L3 come from there - so players 2-4 never had them. The
  mod now does that step for players 2-4 while it builds their battle input. With Water's Edition this brings Overlimit
  (L3, or F6 for the keyboard's player) and the Artesphere pages (L2/R2) to every player: Water's own checks for those
  were player 1-only and now read each character's own player. Thanks to zackFlame2 for the report.
- **Fixed a crash at the end of battles** with Choose characters on and Six Person Battle Expansion not installed.
- **Field control comes back after a battle** (it stayed with player 1's devices until the game was restarted).
- **The co-op camera keeps the people playing on screen.** When the whole party can't fit (some stages' ground can't
  be extended, so the camera stops at 720), it frames the characters people play instead of following a leader on
  Auto. And when only one person still plays and it isn't the leader (Choose characters with the leader on Auto, or
  the others down), the co-op camera follows that player instead of handing back to the game's, which follows the
  leader.
- **The battle menu's submenus (Formation...) no longer hand the controllers back after a second.** The battle stops
  running there, which the mod took for the battle's end; the menu then listened to the wrong player's devices.

## 1.9.3 - 2026-11-15
- **Full co-op zoom with Uncrop's battle view.** 1.9.2 kept the camera at the game's own zoom range while "Uncrop
  battles" was on; now it zooms out to the whole battlefield again, with everyone standing on their shadows and no
  flicker. (Uncrop decides each frame whether it shows the battle scene by the depth characters are drawn at; zoomed
  out, that depth drops and frames were taken for menus. The mod now keeps zoomed-out battle frames counted as scene.)

## 1.9.2 - 2026-11-15
- **Works with Uncrop 1.7's battle view.** With "Uncrop battles" on, zooming out past the game's own limit made
  everyone float high above their shadows: Uncrop no longer recognised the ground as scenery. While its battle view
  is on, the co-op camera now stays within the game's own zoom range. Thanks to zarusama for the report, logs and
  video.
- **No more HarmonyX warnings about Six Person** in the log when Six Person Battle Expansion isn't installed.
- **The 100% Drop & Steal warning only shows for the build that crashes battles.** A newer build kept the version
  number 1.0.0 but supports game 2.1.0; the mod now checks the game code itself instead of the version.

## 1.9.1 - 2026-11-13
- **Fixed the results screen after a zoomed-out co-op battle.** The camera now gives the game its own zoom back the
  moment the last enemy falls; before, the victory pose and results were drawn zoomed out, with the party small and
  high above its shadows. A battle that ended while zoomed out no longer makes the next one start that way.
- **Fixed flashing and striped edges when zoomed far out.** Beside the stage's own ground the mod now continues only a
  texture pattern it can read (repeating, like the forest, or stepping through one wide texture, like the plains);
  before, it guessed, and the guessed strips changed as the camera moved. A stage whose ground can't be continued
  keeps the camera at the closer zoom for the whole battle instead of flipping in and out. Thanks to zarusama for the
  report.

## 1.9.0 - 2026-11-12
- **Choose your character** (optional, off by default). Turn on *Choose characters* in the controller manager and
  each player picks the party member they play in battle - like Symphonia's controller setup - instead of player 2
  always playing the second member. Picking someone else's character swaps the two. Members nobody picks fight on
  Auto, the leader too (its own mode comes back after the battle). With Six Person Battle Expansion every member is
  listed by name in Formation order, the 5th and 6th and its add-on characters included, and can be picked. The
  co-op camera, radar and rumble follow each player's pick; outside battle nothing changes. Settings
  `ChooseCharacters` and `PlayerCharacters`.

## 1.8.0 - 2026-11-11
- **The PS1's battle radar is back.** While two or more people play, a thin line at the top of the screen shows the
  whole battlefield in red with the part on screen in purple, each player's number in their colour (1 blue, 2 green,
  3 yellow, 4 pink) and a red E for each enemy, fliers higher - the PS1's own layout, place on screen and scale, read
  from the original game's code (the PSP version dropped it), drawn as small pixel glyphs. Characters on Auto show
  their slot's number dimmed. Setting `Radar`. Thanks to 7RussiaSushi for the suggestion.

## 1.7.0 - 2026-11-11
- **The co-op camera keeps enemies in view too,** as far as the zoom limit leaves room around the party: the party
  always fits first, and enemies beyond the outermost player are no longer hidden past the edge of the screen.
  Setting `CoopCameraFrameEnemies` (off: party only). Thanks to TenshioftheRain for the suggestion.
- **Six Person Battle Expansion 2.3 works alongside co-op again.** It checks the game's battle code when the game
  starts and switched itself off (no Party Editor) because co-op had already changed two instructions there. Those
  two now go in at the first battle, after its check. Thanks to HatsuneMikuBard for the report.
- **Six Person Battle Expansion no longer costs a third of the frame rate** (59 FPS instead of about 34, measured on the
  title screen). Before every read of the game's memory it asked Windows about each memory region in the range, and
  twice a frame that range was one of the game's 50 MB texture buffers: thousands of system calls a frame. With
  Six Person installed, co-op now answers those checks from a snapshot (the game's own data) or remembers the answer
  for a second (the texture buffers). Nothing in Six Person itself is changed.
- **Lighter on the CPU** (for Steam Deck, older PCs and Android): the zoomed-out ground extension finds its grid with
  one lookup per edge instead of comparing every ground piece with every other, every frame; the title screen no
  longer re-reads every loaded DLL's version information every 5 seconds (a frame hitch), and the controller
  manager only looks for its character art on the title screen, every 2 seconds.
- BepInEx 6 Bridge: an optional `[Diagnostics] Measure` setting logs how much time the bridged plugins spend in their
  Unity methods and in calls through the bridge, for tracking down lag. (Measured with Six Person Battle Expansion
  2.3: the bridge itself costs well under a millisecond a second.)
- **Closing the controller manager with Esc or Enter no longer presses that key in the game** (Esc opened the menu,
  Enter confirmed): the game gets its input back once the key is let go.
- The controller manager's plain window (used when the game's fonts aren't available) now shows the Field control row;
  it could be selected and changed there, but wasn't drawn.
- **Gentler on the game's code (for Android and ARM devices, where battles went black):** the mod's three battle
  hooks used to rewrite the start of the hooked functions several times every battle frame. They are now written
  once, when a save is loaded. The mod also tells the system when it changes code, and keeps the data it updates
  every frame apart from code. Nothing changes on a PC. Not confirmed to fix Android yet: reports welcome.
- BepInEx 6 Bridge 1.0.2 (the diagnostics setting above).
- Small things: controller assignment is applied again if the game sets its input up a second time; the memory used
  to find game code after an update is freed.

## 1.6.2 - 2026-11-03
- **Works with game version 2.1.0** (the 2 November patch). The patch added the Special Skill Shortcut buttons and
  changed the battle command builder, so the mod couldn't find it and turned co-op battle input (and with it the
  camera) and the Skills menu tab off. 2.1.0 is now the supported version, and the mod still finds its code on 2.0.0.
  Thanks to Jenon08, dindinpark and AnnaLulu for the reports.
- **Crashing in battle on 2.1.0 with 100% Drop & Steal Rate installed?** That mod (1.0.0) patches fixed addresses
  from game version 2.0.0; on 2.1.0 one of its patches breaks the Auto characters' AI, and the first battle crashes,
  with or without Eternia Co-op. The title screen now warns when it's loaded on another game version. Remove it until
  it's updated.
- Finding game code after an update is sturdier: addresses inside instructions (`[r13 + offset]`) no longer break a
  signature, and the battle command builder is found as the function holding its command data.

## 1.6.1 - 2026-11-01
- **The co-op camera keeps the whole party in view,** AI-controlled characters too, not only the human players'. With
  three people and a four-character party, the fourth character could fight off screen. Setting `CoopCameraFrameParty`
  (off: human players only). Thanks to TenshioftheRain for the report.
- **New controllers no longer share a player with a saved choice.** The automatic order ignored players taken in the
  controller manager, so a controller plugged in later could land on the keyboard's player.
- **BepInEx 6 mods without the bridge:** if BepInEx 6 mods are in `BepInEx\plugins` but the BepInEx 6 Bridge isn't
  installed, nothing loads them. The title screen now says which ones and how to get the bridge (also in the log).
- The log now says when, and why, the battle ground extension can't continue a stage's ground (the camera then stops at
  zoom 720 there).

## 1.6.0 - 2026-10-29
- **The co-op camera shows the whole battlefield.** With players at opposite ends of the field, it now zooms out all
  the way instead of stopping at 720. The PS1 never zoomed out that far, so each stage's ground ended above the bottom
  of the screen with an empty band below. The mod now continues the stage's own ground down to the bottom of the
  screen, in the same perspective and with the stage's own texture. A stage whose ground the mod can't continue keeps
  the old limit, so no band shows. `CoopCameraMaxZoom` now defaults to 1040 (the whole field); a config still on the
  old default of 720 is updated.
- **Water's Edition:** its battle camera now hands over to the co-op camera while two or more play, using the
  hand-off Water's Edition provides (its Camera setting switches to Co-op on its own and back for one player). Before,
  its camera eased the zoom and scroll over ours, so players could end up off-screen. With Water's Edition installed,
  per-player rumble stays off (it changes the code that rumble uses); player 1 still has the game's rumble.
- **Six Person Battle Expansion:** co-op works with it. It moves the battle's command blocks into its own memory,
  and the mod now finds them wherever they are, so players 2-4 control their characters and the camera frames them
  again. Players 1-4 control party slots 1-4; slots 5 and 6 fight on AI.

## 1.5.2 - 2026-10-29
- **Control modes stay as chosen.** When a player's controller reconnected (a wireless controller waking up, a
  Parsec hiccup) or the party changed, the mod set that slot back to Semi-Auto - so a Manual choice (where the game
  offers it) was lost again and again. Now a slot that's already Semi-Auto or Manual keeps its mode, and a slot that
  went to Auto because its controller dropped gets its previous mode back when the controller returns. Thanks to
  TenshioftheRain for the report.

## 1.5.1 - 2026-10-25
- **The battle menu only answers to whoever opened it.** Before, every controller could move it, so player 1
  holding a direction mid-combo could drag player 2's menu cursor along. When player 1 opens it, only player 1
  controls it, as in the normal game; when the battle is paused with Start (nobody owns the menu), everyone can still
  use it. Thanks to Jenon08 for the report.

## 1.5.0 - 2026-10-24
- **Field control:** a new row in the controller manager picks which player controls the field and the menus
  outside battle (walking, the camp menu - equipment, artes...). The game only listens to player 1 there; with
  Field control set to another player, player 1's controls go to that player's controller until the next battle
  starts. Battles are unaffected: everyone controls their own character as before. Default: player 1 (setting
  `FieldControl`). Thanks to Seifersythe for the idea.

## 1.4.1 - 2026-10-24
- **Players 2-4 can switch targets** (hold R1 and press left/right), like on the PS1. Holding the target button
  pauses the battle the same way the battle menu does, and the mod mistook it for the menu and cleared that player's
  buttons, ending it at once; and the game reads the direction from player 1's controller only. The targeting
  player's input now keeps running, and the target switch reads their own controller. Thanks to Jenon08 for the report.

## 1.4.0 - 2026-10-22
- **Co-op camera:** with two or more human players, the battle camera centres between their characters and zooms
  out as they spread apart (back in, after a moment, as they come together), with smooth spring easing and a little
  look-ahead. Player 1's character is kept in view first if everyone can't fit. Knocked-out characters aren't
  framed, so with player 1 down the camera follows the others. Spell cameras and the battle menu's manual pan are
  the game's own. Settings: `CoopCamera`, `CoopCameraMaxZoom` (default 720 - beyond about 730 the view reaches past
  the bottom of the battle picture).
- The camera no longer swings back to player 1 when the battle menu or its submenus close, and still moves to show a
  spell's target.
- **Controller manager, redone:** any controller can now move through the whole list (D-pad or left stick, held
  directions repeat) instead of only moving itself; A jumps to your own controller, Y = automatic, B closes. Drawn
  in Tales of Eternia's own style (the arte-name window, formation arrows, yellow highlights) with the game's font -
  or Font of Eternia (by Jyrakos) when Font Replacer (by vitruvianesse) is installed - and Reid, Farah, Meredy and
  Keele from the game's own character art behind it. Neither the font nor any art is included: both come from your
  installed game and mods while it runs.
- **Devices can be turned Off** (in the manager, or `KeyboardPlayer = -1` for keyboard and mouse): for Parsec, where
  guests' keyboards act as the host's.

## 1.3.0 - 2026-10-22
- **Survives game updates.** Every spot the mod uses in the game's code (46 code spots, 11 data addresses) now has a
  code signature. When a game update moves code, the mod searches for each one and accepts it only if it's found
  exactly (the right number of times, pointing at the right data) - then the main menu says "adapted to a game
  update". Anything it can't find with certainty stays off, as before. Results are remembered per game version, so
  the search happens once (about 0.2 s). Tested by searching every spot from scratch in the running game and against
  simulated updates that move code and data.
- Signatures avoid the first bytes of functions, where other mods hook the game, so mods like Guests from Phantasia
  and Uncropped Backgrounds don't get in the way.
- Faster: no memory allocations in the battle input code, controller-manager shortcuts and mod checks worked out
  once a second instead of every frame, cached lookups for rumble and controller assignment.

## 1.2.2 - 2026-10-22
- **Per-player rumble now works for players 2-4.** The game only ever asks for rumble for player 1's character, so
  the old version had nothing to pass on to players 2-4. The mod now applies the game's own rumble rule (rumble on in
  the options; the character that hit, else the one that got hit; same strength) to players 2-4's characters, on
  their own controllers. Player 1's rumble is left entirely to the game.
- **Steam Deck / Linux:** the release zips use standard "/" paths. The old ones (made with Windows PowerShell)
  unpacked on Linux as files literally named `BepInEx\core\...`.
- BepInEx 6 Bridge 1.0.1: its library-lookup fallback only answers the BepInEx 6 mods it runs, so other mods behave
  exactly as without it.
- Controller manager: no crash path when no input device is present at all.

## 1.2.1 - 2026-10-22
- **Battle menu fixed properly for players 2-4** (GitHub issue #1). Like the PS1, the battle menu belongs to whoever
  opens it, and its icon row reads that player's input - but players 2-4's menu presses never registered (D-pad,
  confirm, cancel), and 1.1.3 also cut off their stick and camera pan. Now the opener's own controller drives the whole
  battle menu: D-pad and stick, confirm/cancel, camera pan (hold Square) and the submenus. Tested with a controller as
  player 2.

## 1.2.0 - 2026-10-22
- **BepInEx 6 mods work alongside co-op.** New, included **BepInEx 6 Bridge**: runs mods built for BepInEx 6 on
  BepInEx 5, so co-op, 100% Drop and Steal Rate, Uncropped Backgrounds, Fast Shutdown and Font Replacer all run
  in one install (all tested together, with Guests from Phantasia). It's a separate plugin folder and does nothing
  when no BepInEx 6 mods are installed. Also released on its own.
- The main menu's "Also running" line shows friendly names for those mods.

## 1.1.3 - 2026-10-22
- **Fixed a soft-lock:** players 2-4 could open the battle menu (Start, or Tab on the keyboard), but the remaster's
  battle menu only takes player 1's input, so they couldn't confirm, cancel or close it (GitHub issue #1). Now every
  controller and the keyboard/mouse count as player 1 while the battle menu is open, so whoever opened it can use it
  and close it; everyone goes back to their own player when it closes.
- Steam Deck / Linux (Proton) instructions: the `WINEDLLOVERRIDES="winhttp=n,b" %command%` launch option BepInEx
  needs there, plus Deck controller notes. The log says when the mod runs under Wine/Proton. Not tested on a Deck yet.

## 1.1.2 - 2026-10-21
- Works with **Guests from Phantasia** without a shortcut clash: it toggles its guest with L3+R3, so while it's
  installed the controller manager's controller shortcut is **LB+RB+Back** instead. The label and manager say so.
- Controller manager: LB / RB now act when released, so closing with LB+RB+Back no longer moves the controller.
- Main-menu label redesigned to match other mods' status lines (small, white, name in bold) and now lists the other
  mods running alongside ("Also running: ..."). Tested with 100% Drop and Steal Rate and Guests from Phantasia.
- Works with **100% Drop and Steal Rate** (tested together): that mod opens its menu with F1, so while it's installed
  the controller manager opens with **F8** instead. The main-menu label and the manager say so.
- Co-op stays off unless the game code check has actually confirmed the input code (it could be skipped before
  in theory).
- The label only reads the game's area id once that address is confirmed, so an unrecognized game version can't
  make it read the wrong memory.

## 1.1.1 - 2026-10-21
- Works with other mods that change the game's code, and with small game updates. Instead of switching off whenever
  `GameNative.dll` differs from the supported build, each feature (co-op players, battle input, rumble, Skills menu
  tab, keeping modes after battle) checks every piece of game code it uses and turns on only if all of it is
  unchanged. Features are all-or-nothing, so none can end up half-applied. The main-menu label says which are off.
- `StrictVersionCheck` setting brings back the old behavior (stay off unless the game file is exactly the supported
  build). It replaces `AllowUnknownGameVersion`.

## 1.1.0 - 2026-10-20
- Controller manager: press F1 (or hold L3 + R3 on any controller) to choose which device controls which player.
  Controllers use LB/RB or the D-pad, the keyboard uses the arrow keys; choices are saved per device.
- The game ignores input while the manager is open.
- `ManagerKey` and `ManagerControllerShortcut` settings to change the manager's shortcuts (e.g. LB+RB+Back for use
  alongside Guests from Phantasia, which also uses L3+R3).
- Main-menu watermark mentions the F1 shortcut.

## 1.0.0 - 2026-10-20
First release.
- Up to 4 players: controllers 2–4 control party slots 2–4 in battle (Semi-Auto), using the battle engine's
  per-character input slots left over from the PS1 version.
- Automatic controller assignment with hot-plug; join or drop out mid-battle (dropped players' characters go Auto).
- Semi-Auto/Auto tab in the Skills menu for every party member.
- Control modes no longer reset to Auto after each battle.
- Per-player rumble for each character's hits.
- Startup compatibility check: the mod only patches the game build it was made for and otherwise stays off.
- Main-menu watermark showing the mod is running (or why it's off); hidden in game.
- Separate debug build with the research tools used to reverse-engineer the game.
