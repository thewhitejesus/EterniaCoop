"""Where the game is installed, for the research scripts."""
import os, sys

GAME = "Tales of Eternia Remastered"


def find_game():
    """$TOE_GAME_DIR if set, else every Steam library listed in libraryfolders.vdf."""
    if os.environ.get("TOE_GAME_DIR"):
        return os.environ["TOE_GAME_DIR"]
    import re, winreg
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam") as key:
        steam = winreg.QueryValueEx(key, "SteamPath")[0]
    libraries = [steam]
    vdf = os.path.join(steam, "steamapps", "libraryfolders.vdf")
    if os.path.exists(vdf):
        libraries += [p.replace("\\\\", "\\") for p in re.findall(r'"path"\s+"([^"]+)"', open(vdf, encoding="utf-8").read())]
    for lib in libraries:
        d = os.path.join(lib, "steamapps", "common", GAME)
        if os.path.exists(os.path.join(d, GAME + ".exe")):
            return d
    sys.exit("Couldn't find the game; set TOE_GAME_DIR to its folder.")
