// All user-facing settings (BepInEx\config\eterniacoop.cfg).
using BepInEx.Configuration;

namespace EterniaCoop
{
    static class Settings
    {
        // [Coop]
        public static ConfigEntry<int> PlayerCount, KeyboardPlayer, JoinMode, FieldControl;
        public static ConfigEntry<bool> AutoAssignControllers, KeepSlotModesAfterBattle, MenuModeTabForAll, LiveModeSync, CoopBattle, PerPlayerRumble, CoopCamera, CoopCameraFrameParty, CoopCameraFrameEnemies, CoopCameraDuringSpells, Radar;
        public static ConfigEntry<int> CoopCameraMaxZoom;
        public static ConfigEntry<float> RumbleSeconds;
        public static ConfigEntry<string> DeviceAssignments, ManagerKey, ManagerControllerShortcut;
        // [Display]
        public static ConfigEntry<bool> ShowWatermark;
        // [Advanced]
        public static ConfigEntry<bool> StrictVersionCheck;

        public static void Bind(ConfigFile c)
        {
            PlayerCount = c.Bind("Coop", "ForcePlayerCount", Players.Max,
                "Input players to create (the game itself makes 1). 2-6 enables co-op; 0 turns the mod's co-op off. Players 5 " +
                "and 6 need Six Person Battle Expansion: they play its 5th and 6th party members.");
            AutoAssignControllers = c.Bind("Coop", "AutoAssignControllers", true,
                "Give each controller its own player automatically (checked every second, so plugging in or out works).");
            KeyboardPlayer = c.Bind("Coop", "KeyboardPlayer", 0,
                "Which player (0-5) gets keyboard + mouse. Controllers fill the other players in order. " +
                "0 = normal (player 1 also gets the first controller). 1 = test co-op with the keyboard as player 2. " +
                "-1 = off: keyboard and mouse control nobody (only controllers play - e.g. with Parsec, where guests' " +
                "keyboards act as the host's). The controller manager can also set any single device to Off.");
            FieldControl = c.Bind("Coop", "FieldControl", 0,
                "Which player (0-5) controls the field and the menus outside battle (walking, the camp menu: equipment, " +
                "artes...). The game itself only listens to player 1 there; with 1-5, player 1's controls go to that " +
                "player instead until the next battle starts. Battles are unaffected. Also set in the controller manager.");
            JoinMode = c.Bind("Coop", "JoinMode", 1,
                new ConfigDescription("Control mode set for party slots 2-4 when a player gets a controller (1 = Semi-Auto). " +
                "When a controller disconnects that slot goes back to Auto (0).", new AcceptableValueRange<int>(0, 1)));
            KeepSlotModesAfterBattle = c.Bind("Coop", "KeepSlotModesAfterBattle", true,
                "Stop the game from resetting party slots 2-4 to Auto at the end of every battle.");
            MenuModeTabForAll = c.Bind("Coop", "MenuModeTabForAll", true,
                "Show the Semi-Auto/Auto tab in the Skills menu for every party member, not just the leader.");
            LiveModeSync = c.Bind("Coop", "LiveModeSync", true,
                "Drop in/out mid-battle: slots 2-4 follow the menu setting during battle and go Auto while their player has no controller.");
            CoopBattle = c.Bind("Coop", "CoopBattle", true,
                "Feed players 2-6 into the battle input of their party members when those aren't on Auto.");
            PerPlayerRumble = c.Bind("Coop", "PerPlayerRumble", true,
                "Rumble the controller of the character that hit or got hit (players 2-6), like the PS1. Uses the game's rumble setting.");
            RumbleSeconds = c.Bind("Coop", "RumbleSeconds", 0.15f, "How long a hit rumbles on players 2-6's controllers.");
            CoopCamera = c.Bind("Coop", "CoopCamera", true,
                "With two or more human players in battle, centre the camera between them and zoom out as they spread " +
                "apart (back in as they come together). Off: the game's camera, which follows one character.");
            CoopCameraFrameParty = c.Bind("Coop", "CoopCameraFrameParty", true,
                "Keep the whole party in view, AI-controlled characters too. Off: only the human players' characters.");
            CoopCameraFrameEnemies = c.Bind("Coop", "CoopCameraFrameEnemies", true,
                "Also keep enemies in view, as far as CoopCameraMaxZoom leaves room around the party (the party always " +
                "comes first). Off: the camera frames the party only.");
            CoopCameraDuringSpells = c.Bind("Coop", "CoopCameraDuringSpells", true,
                "Keep everyone in view while spells and artes play their own camera (some, like Nurse or Eternal Hammer, " +
                "zoom in close on one character); a spell that zooms out further still does. Off: spells move the camera " +
                "as in the single-player game.");
            Radar = c.Bind("Coop", "Radar", true,
                "The PS1's battle radar, shown at the top of the screen while two or more people play (as on the PS1): the " +
                "battlefield as a red line with the part on screen in purple, each player's number in their colour, a red E " +
                "for each enemy (fliers higher). Characters on Auto show their slot's number dimmed.");
            CoopCameraMaxZoom = c.Bind("Coop", "CoopCameraMaxZoom", 1040,
                "How far the co-op camera may zoom out: 512 (no zoom), 668 (the game's own farthest, same as zooming out by " +
                "hand), 1040 (default: the whole battlefield). Past about 730 the view reaches below the battle picture; the mod " +
                "continues the ground there, and on a stage whose ground it can't continue the camera stops at 720.");
            DeviceAssignments = c.Bind("Coop", "DeviceAssignments", "",
                "Saved by the in-game controller manager (F1, or hold L3 + R3): device path = player (0-5), separated by ;. " +
                "Devices not listed follow the automatic order. Clear it to go back to fully automatic.");
            ManagerKey = c.Bind("Coop", "ManagerKey", "F1",
                "Keyboard key that opens the controller manager (Unity key name, e.g. F1, F2, Insert, Home). " +
                "F1 becomes F8 automatically while 100% Drop & Steal Rate is installed, since that mod opens its menu with F1.");
            ManagerControllerShortcut = c.Bind("Coop", "ManagerControllerShortcut", "L3+R3",
                "Controller buttons to hold for half a second to open the controller manager: L3+R3, LB+RB+Back, Back+Start or None. " +
                "L3+R3 becomes LB+RB+Back automatically while Guests from Phantasia (which toggles its guest with L3+R3) is installed.");

            ShowWatermark = c.Bind("Display", "ShowWatermark", true,
                "Show a small \"Eternia Co-op\" label in the corner of the main menu so you can tell the mod is running.");

            StrictVersionCheck = c.Bind("Advanced", "StrictVersionCheck", false,
                "Stay off completely unless GameNative.dll is exactly the build this mod was made for. When off (default), " +
                "a game update or another mod that changed GameNative.dll only turns off the features whose game code changed.");
            // 1.6.0: the co-op camera zooms out to the whole field (1040). Configs written by 1.4-1.5 hold their default, 720.
            var version = c.Bind("Advanced", "ConfigVersion", 0, "Settings format version (managed by the mod).");
            if (version.Value < 1)
            {
                if (CoopCameraMaxZoom.Value == 720) CoopCameraMaxZoom.Value = 1040;
                version.Value = 1;
            }
            // Six players: 4 was the default before. Once only, so a 4 chosen later stays.
            if (version.Value < 2)
            {
                if (PlayerCount.Value == 4) PlayerCount.Value = Players.Max;
                version.Value = 2;
            }
        }
    }
}
