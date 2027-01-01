"""Plays the game through the debug build's test driver (src/Debug/TestDriver.cs lists the commands), in the background.

  python playtest.py "tap start; wait 2; shot title"     commands separated by ; (or a file: python playtest.py @steps.txt)
  python playtest.py -t 300 "battle 60; won 120; state"  give up after 300 s (default 180)

Prints one line per command and exits 0 only if every command worked. Needs [Debug] TestDriver = true and the debug build.
"""
import os, sys, time

def main():
    args, limit = sys.argv[1:], 180.0
    if args and args[0] == "-t":
        limit, args = float(args[1]), args[2:]
    if len(args) != 1:
        print(__doc__); return 2
    if args[0].startswith("@"):
        text = open(args[0][1:], encoding="utf-8").read()
    else:
        text = args[0]
    lines = [s.strip() for line in text.splitlines() for s in line.split("#")[0].split(";")]
    from findgame import find_game
    cache = os.path.join(find_game(), "BepInEx", "cache")
    inp, out = os.path.join(cache, "eterniacoop-test.txt"), os.path.join(cache, "eterniacoop-test-out.txt")
    for f in (inp, out):
        if os.path.exists(f): os.remove(f)
    with open(inp + ".new", "w", encoding="utf-8") as f: f.write("\n".join(lines))
    os.replace(inp + ".new", inp)
    end, text = time.time() + limit, ""
    while time.time() < end:
        time.sleep(0.2)
        try: text = open(out, encoding="utf-8").read()
        except OSError: continue
        if text.rstrip().endswith("done"): break
    else:
        print(text + "FAIL: no answer in time (is the game running with the test driver on?)"); return 1
    print(text.rstrip())
    return 1 if "FAIL" in text else 0

if __name__ == "__main__":
    sys.exit(main())
