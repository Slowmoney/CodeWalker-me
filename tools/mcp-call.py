"""Calls a tool of a running CodeWalker's MCP server directly over HTTP.

usage: python tools/mcp-call.py PORT TOOL ['{"json":"args"}'] [image_out.png]

Prints the text parts of the result; image parts are written to image_out.png (the first one).
Useful when two CodeWalker instances run and the MCP client is bound to the other one's port.
"""
import base64
import json
import sys
import urllib.request


def call(port, tool, args):
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/call",
                       "params": {"name": tool, "arguments": args}}).encode("utf-8")
    req = urllib.request.Request("http://127.0.0.1:%d/mcp" % port, data=body,
                                 headers={"Content-Type": "application/json", "Accept": "application/json"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read().decode("utf-8"))


def main():
    port = int(sys.argv[1])
    tool = sys.argv[2]
    args = json.loads(sys.argv[3]) if len(sys.argv) > 3 and sys.argv[3] else {}
    out = sys.argv[4] if len(sys.argv) > 4 else None
    res = call(port, tool, args)
    if "error" in res:
        print("ERROR", json.dumps(res["error"], ensure_ascii=False))
        sys.exit(1)
    result = res.get("result", {})
    saved = False
    for part in result.get("content", []):
        if part.get("type") == "text":
            print(part.get("text"))
        elif part.get("type") == "image" and out and not saved:
            with open(out, "wb") as f:
                f.write(base64.b64decode(part["data"]))
            print("image ->", out)
            saved = True
    if result.get("isError"):
        sys.exit(1)


if __name__ == "__main__":
    main()
