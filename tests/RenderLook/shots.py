"""Takes the fixed set of render shots from a running CodeWalker (world view) over its MCP port.

usage: python tests/RenderLook/shots.py PORT OUT_DIR [extra render_look args as json]

Shots: 3 places x 2 hours, weather EXTRASUNNY, time stopped. Files: <place>_<hour>.png.
The same set is the baseline of the "Default" look (tests/RenderLook/baseline) and is retaken to compare.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
CALL = os.path.join(HERE, "..", "..", "tools", "mcp-call.py")

PLACES = {
    "downtown": {"x": -150, "y": -800, "z": 40, "distance": 120, "heading": 20, "pitch": -20},
    "vespucci": {"x": -1600, "y": -1150, "z": 10, "distance": 150, "heading": 250, "pitch": -8},
    "agroprom": {"x": -1000, "y": -1000, "z": 860, "distance": 200, "heading": 45, "pitch": -20},
}
HOURS = [12, 21]


def mcp(port, tool, args, out=None):
    cmd = [sys.executable, CALL, str(port), tool, json.dumps(args)]
    if out:
        cmd.append(out)
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        raise SystemExit("%s failed: %s %s" % (tool, r.stdout, r.stderr))
    return r.stdout


def main():
    port = int(sys.argv[1])
    out_dir = sys.argv[2]
    look = json.loads(sys.argv[3]) if len(sys.argv) > 3 else None
    os.makedirs(out_dir, exist_ok=True)
    if look:
        mcp(port, "render_look", look)
    for place, cam in PLACES.items():
        for hour in HOURS:
            mcp(port, "time_of_day", {"hour": hour, "run": False, "weather": "EXTRASUNNY"})
            mcp(port, "set_camera", cam)
            path = os.path.join(out_dir, "%s_%02d.png" % (place, hour))
            mcp(port, "screenshot", {"mode": "view", "max_width": 984, "wait_ms": 20000}, path)
            print(path)


if __name__ == "__main__":
    main()
