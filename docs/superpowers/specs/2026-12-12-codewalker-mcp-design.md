# CodeWalker MCP server — design

## Intent
The user runs CodeWalker as usual; Claude (Claude Code) connects to that same running process over MCP
and can *see* and *inspect* what the user sees: take screenshots of the World view / a model window,
move the camera, flip view options, reload the project from disk, read the status bar, and read map/model
files (ymap/ytyp/ydr/ytd...) through `CodeWalker.Core`. Motivation: Claude currently cannot verify
visual results (missing textures, ladders, gtxd.meta chains) and has to ask the user to look.

## Goals
- One process only: no hidden instances, no proxy exe. Claude connects to a URL.
- Screenshots of what is actually open: any DXForm window (World view, ModelForm, Peds, Vehicle).
- File queries run on worker threads inside the same process using `CodeWalker.Core`, never on the UI thread.
- Works with the project overlay (loose files + gtxd.meta) — i.e. answers reflect what the user sees.

## Non-goals / anti-goals
- No editing of map data in v1 (read + view + navigate + reload only).
- No remote access: loopback only. No tokens (user decision) — protected instead by Host/Origin checks.
- Not a general GTA file browser (a separate gtavbrowser MCP exists).

## Approaches considered
1. **HTTP MCP endpoint inside CodeWalker.exe** (chosen). `HttpListener` on 127.0.0.1, hand-written MCP
   streamable-HTTP JSON-RPC (initialize / tools/list / tools/call / ping). `claude mcp add --transport http`.
2. Named pipe + stdio proxy exe: extra process, rejected by the user.
3. Official C# MCP SDK / ASP.NET Core: does not run on net48; would need a second process.

## Design
- `CodeWalker/Mcp/McpServer.cs` — protocol + listener + tool registry (generic, no CodeWalker deps).
  Security: bind 127.0.0.1 only; reject requests whose `Host` is not loopback (DNS rebinding) or that carry
  an `Origin` header (browsers always send one on cross-site POST; MCP clients don't).
  JSON via `System.Web.Extensions` `JavaScriptSerializer` (in the BCL on net48; no new package).
- `CodeWalker/WorldForm.Mcp.cs` — partial class WorldForm: registers UI tools; marshals to the UI thread with
  `BeginInvoke` + timeout (a modal dialog must not hang the server). Enable/disable follows a user setting.
- `CodeWalker/Mcp/McpFileTools.cs` — static, UI-free tools over Core (read-only on files).
- `DXManager.CaptureNextFrame()` — the render loop copies/resolves the back buffer (MSAA resolve → staging
  texture → Bitmap) right after `RenderScene`, before `Present`. 3D-only frames, independent of overlapping
  windows. A second mode captures the whole form (panels + status bar) with `PrintWindow`.
- Settings: `McpEnabled` (default on), `McpPort` (default 8765); checkbox in Options → General.

### Tools (v1)
UI: `get_state`, `list_windows`, `screenshot`, `set_camera`, `list_options`, `set_option`, `open_model`,
`project_open`, `project_reload`.
Files (Core, worker thread): `read_xml`, `list_archetypes`, `list_entities`, `ytd_info`, `find_archetype`,
`txd_chain`, `resolve_textures`.

## Left to the builder / my calls
- Frame capture timeout 5 s (window minimised or not rendering → clear error).
- Port busy → server stays off and says so in the status bar (no silent port hopping, client config is fixed).
- Default-on is my call (user wants "run CodeWalker and Claude connects"); the checkbox turns it off.
- Not committed; user has not asked for a commit.

## Usage
Start CodeWalker (server is on by default; Options → General → "MCP server (port 8765)" turns it off), then once:

    claude mcp add --transport http codewalker http://127.0.0.1:8765/mcp

Settings: `McpEnabled`, `McpPort` (Properties/Settings.settings).

## Implementation status
- Verified in harnesses (no game needed): JSON-RPC layer (initialize, tools/list, tools/call, notifications, Origin/Host rejection,
  405 on GET), file tools on the stalker data, D3D frame capture (MSAA resolve + RGBA→BGRA, colour-exact).
- Compiled but not exercised inside the full app: UI tools (get_state, set_camera, list/set_option, open_model, project_open,
  project_reload), `mode=window` composite, the Options checkbox, find_archetype / txd_chain / resolve_textures (need the game cache).
