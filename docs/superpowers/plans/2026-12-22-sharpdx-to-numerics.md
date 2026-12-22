# SharpDX → System.Numerics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove SharpDX and SharpDX.Mathematics from every building project of CodeWalker-me and from the user's tools, so that math comes from System.Numerics and Vortice.Mathematics. No game file and no rendered frame may change.

**Architecture:**
1. Baselines first, while everything is still on SharpDX: game-file hashes, tool outputs and screenshots.
2. Add a small compatibility layer (`MathCompat`, `Half`/`Half2`/`Half4`) with SharpDX semantics, proven bit for bit against SharpDX.
3. Convert Core, then the app, then the tools, and check every layer against the baselines.

**Tech Stack:** .NET 8 (`net8.0`, `net8.0-windows`), System.Numerics, Vortice.Mathematics 2.1.0, Vortice.Direct3D11/12 3.9.0, dotnet CLI.

**Spec:** `docs/superpowers/specs/2026-12-22-sharpdx-to-numerics-design.md`

## Global Constraints

**Where the work happens**
- Stay on .NET 8. CodeWalker.Core goes from `netstandard2.0` to `net8.0`; everything else stays on `net8.0-windows`. The user's tools go to `net8.0`.
- Work on branch `numerics` in the main checkout `H:/modding/CodeWalker-me`. No git worktree, no `git stash`.

**Commits**
- Commit by explicit paths. Never commit files you did not change.
- Every commit message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Do not push. Merge to master only when the user says so.

**Builds and processes**
- `CodeWalker/bin/Release` may be locked by the user's Visual Studio. Build tests and the app with `-p:OutDir=C:/Temp/claude/s/528998651586/scratchpad/<name>/`.
- Your own CodeWalker runs use MCP port 8766. Never touch the user's instance (port 8765).
- Stop only processes you started, by PID, with `taskkill //PID <pid>` (no `/F`).

**What must not change**
- XML export, binary re-save and XML→binary import of every corpus file stay byte-identical to the baseline.
- Screenshots pass `tests/RenderLook/compare.py`'s thresholds.
- Each user tool's output stays byte-identical to its baseline.

**The user's tools**
- The tools in `H:/modding/stalker-viewer/tools` are not in git. Copy each tool folder to `<tool>.bak-2026-12-22` next to it before the first edit.
- Never write into the user's real outputs (`H:/modding/stalker-export/...`, `stalker-world`). Tool runs work on copies in the scratchpad.

## Review Focus

1. **Vector/matrix `ToString()` reaching text output.** SharpDX prints `X:1 Y:2 Z:3`, Numerics prints `<1, 2, 3>`. Any XML, MCP JSON, status bar or clipboard text built that way would change. Owner: Task 4, test `VectorTextUnchanged`.
2. **Singular `Matrix.Invert` in camera, picking and widgets.** Numerics' NaN would spread into selection or gizmo positions, where SharpDX's zero matrix was harmless. Owner: Task 2, through `MathCompat.Invert`. Task 4 greps that every `Invert` call site uses it.
3. **Left- vs right-handed projections and views.** Every `PerspectiveFovLH`, `OrthoLH`, `LookAtLH` and `…OffCenterLH` must map to the `LeftHanded` Numerics variant. Shadows and the Ray camera included. Owner: Task 4. Screenshots cover it, and `Projection` tests compare matrices with SharpDX.
4. **Float→half packing outside XML import:** Studio colour/UV edits, the Gen9 converter, vertex editing in the renderer. These paths are not in the corpus. Owner: Task 2. Task 4 greps that all packing goes through our `Half` types.
5. **`BoundingBox`/`Ray` intersection semantics in picking.** Vortice's `Ray.Intersects` may return distance differently from SharpDX's `Collision.RayIntersectsBox` (hit from inside, parallel ray). Owner: Task 2, test `RayBoxParity`.

---

### Task 1: Baselines on today's SharpDX code

**Files:**
- Create:
  - `tests/Parity/Parity.csproj` (net8.0, references `CodeWalker.Core`);
  - `tests/Parity/Program.cs`;
  - `tests/Parity/corpus.txt`;
  - `tests/Parity/baseline.json`;
  - `tests/Parity/shots.txt` (camera list);
  - `tests/Parity/tools-baseline.json`.
- Modify, after backups:
  - `H:/modding/stalker-viewer/tools/{gtabuild,minimapbuild,modelbuild,relbuild,ptxbuild}/*.csproj`: retarget to net8.0, point at CodeWalker-me's Core (project reference, still SharpDX);
  - the five scripts that hardcode `bin/Release/net6.0`: `scripts/export-gta-anomalies.ts`, `scripts/gta/build-roads7-src.sh`, `scripts/pipeline/run.ts`, `tools/minimapbuild/build_minimap.py`, `tools/minimapbuild/build_stkmm.py`.

**Interfaces:**
- Produces `Parity.exe` with these commands:
  - `corpus <gtaDir> <out corpus.txt> [extra files…]`. Takes the first 15 entries of each type (ydr, ydd, yft, ytd, ybn, ymap, ytyp, ynd, ynv, ycd, ypt, awc, rel), sorted by path, plus the extra files.
  - `snapshot <gtaDir> <corpus.txt> <out.json>`. Writes `{ path: { xml, resave, import } }` with SHA-256 hex. `resave` is `null` where the file type has no `Save()`.
  - `compare <gtaDir> <corpus.txt> <expected.json>`. Exits with the number of differing files and prints each difference.
- Later tasks use `compare` as their gate.

**Steps:**
- [ ] Create branch `numerics` from master in `H:/modding/CodeWalker-me`.
- [ ] Write Parity.
  - XML export: `MetaXml.GetXml(entry, data, out _, tmpDir)`.
  - Import: `XmlMeta.GetData(doc, format, tmpDir)`.
  - Re-save: the file type's `Save()`.
- [ ] Build the corpus.
  - Extra files: the yft/ydd of one mutants build and of the bloodsucker build (mutants.py output), and the ymap/ydr/ytyp of the smallest level in `H:/modding/stalker-export/roads7_levels_src`, read in place, never written.
  - Run `snapshot` twice. Both runs must give identical json; this proves the tool is deterministic.
  - Save the result as `baseline.json`.
- [ ] Screenshots: build the app at this commit into the scratchpad and run it with MCP on 8766. Take `shots.txt` (5 cameras: downtown day, downtown night, a ped close-up in the model window, an interior, water) in the default, game and Ray modes. Ray uses `ray_capture` at a fixed sample count. Save the shots to `scratchpad/numerics/shots-before/`.
- [ ] Tools:
  - Back up each tool folder.
  - Retarget to net8.0 against CodeWalker-me Core and update the five scripts' paths.
  - Run every tool on its input, copied into the scratchpad:
    - gtabuild: the smallest level, as `build-roads7-src.sh` runs it;
    - modelbuild: `buildall` plus `skelcheck` on the mutants and bloodsucker builds;
    - minimapbuild: as `build_minimap.py` runs it;
    - ptxbuild: `build` on the anomaly ypt.xml that `export-gta-anomalies.ts` produces;
    - relbuild: its usual input.
  - Record output hashes in `tools-baseline.json`.
  - For minimapbuild and ptxbuild, also run their old net6 binaries. Report to the user any difference caused by the Core switch alone before going on.
- [ ] Commit the Parity tool, corpus, baselines and shot list. The tool edits are not in git, so list them in the commit message.

### Task 2: MathCompat and Half types, proven against SharpDX

**Files:**
- Create:
  - `CodeWalker.Core/Utils/MathCompat.cs`;
  - `CodeWalker.Core/Utils/Half.cs` (`Half`, `Half2`, `Half4`);
  - `tests/MathParity/MathParity.csproj` (net8.0, references Core + SharpDX.Mathematics 4.2.0 + Vortice.Mathematics 2.1.0);
  - `tests/MathParity/Program.cs` (same harness style as RenderLook: `Register`, `Check`, exit code = failures).
- Modify: `CodeWalker.Core/CodeWalker.Core.csproj` adds a `Vortice.Mathematics` 2.1.0 package reference. SharpDX stays until Task 3.

**Interfaces:** Namespace `CodeWalker`, static class `MathCompat`:
- `Matrix4x4 Invert(Matrix4x4 m)`: zero matrix if singular.
- `Vector3 TransformCoordinate(Vector3 v, Matrix4x4 m)`: divides by w.
- `Vector3 TransformNormal(Vector3 v, Matrix4x4 m)`.
- `Matrix4x4 PerspectiveFovLH(float fov, float aspect, float zn, float zf)`, plus `OrthoLH`, `OrthoOffCenterLH`, `LookAtLH` and any other LH factory the code uses.
- `bool Intersects(Ray r, BoundingBox b, out float distance)`: SharpDX `Collision.RayIntersectsBox` semantics.
- Index helpers: `float Get(this Vector3 v, int i)`, `Vector3 With(this Vector3 v, int i, float x)`. Matrix `Get(r, c)`, if the code indexes matrices.

`struct Half` (`ushort RawValue`), `Half2` (`X`, `Y`), `Half4` (`X`, `Y`, `Z`, `W`):
- constructors from float use SharpDX's truncating pack;
- explicit conversion to float goes through `System.Half`;
- the same field names and layout as SharpDX (4 and 8 bytes, sequential).

**Steps:**
- [ ] Write the tests first. Each runs on 2,000,000 seeded random inputs plus edge cases: 0, −0, NaN, ±∞, 65504, 65520, 70000, 5.96e-8, 6.1e-5, denormals.
  - `HalfPackParity`: `new Half(f).RawValue == new SharpDX.Half(f).RawValue`.
  - `HalfUnpackParity`: all 65536 bit patterns.
  - `Half2Half4Layout`: `Marshal.SizeOf` and field order match SharpDX's.
  - `InvertParity`: regular, singular and identity matrices.
  - `TransformCoordinateParity`: including w ≠ 1.
  - `ProjectionParity`: each LH factory equals SharpDX's for 50 parameter sets.
  - `RayBoxParity`: hit, miss, ray origin inside the box, parallel ray, compared with `Collision.RayIntersectsBox`.
- [ ] Run them. Expected: FAIL, because the types don't exist yet.
- [ ] Implement `Half` by porting SharpDX's pack tables (MIT; keep the license header). Implement `MathCompat`.
- [ ] Run. Expected: `ALL PASS`.
- [ ] Commit.

### Task 3: CodeWalker.Core on Numerics

**Files:**
- Modify:
  - `CodeWalker.Core/CodeWalker.Core.csproj`: `net8.0`, SharpDX references removed;
  - the 64 Core `.cs` files with `using SharpDX`.

**Interfaces:**
- Core's public API now uses `System.Numerics.Vector2/3/4`, `Matrix4x4`, `Quaternion`, `Plane` and `Vortice.Mathematics.Color/Color3/Color4/BoundingBox/BoundingSphere/Ray/Int2/3/4`.
- Our own types: `CodeWalker.Half`, `Half2`, `Half4`.
- Member renames follow Numerics: `Matrix` → `Matrix4x4`, `Matrix.Identity` stays, `Vector3.Normalize(v)` and the like.

**Steps:**
- [ ] Replace `using SharpDX;` with `using System.Numerics; using Vortice.Mathematics;` and build. Fix each error through the mapping in the spec; anything that differs in semantics goes through `MathCompat`.
- [ ] Grep gate: no `SharpDX` in `CodeWalker.Core`. Every `Invert(`, `TransformCoordinate`, `…LH(` and half pack goes through `MathCompat` or `CodeWalker.Half`.
- [ ] Run `Parity compare` against `baseline.json`. Expected: `0`. Run MathParity. Expected: `ALL PASS`.
- [ ] Commit. CodeWalker and WinForms do not compile at this commit; the spec allows it.

### Task 4: WinForms, the app, the launchers and RenderLook

**Files:**
- Modify:
  - `CodeWalker.WinForms` (1 file: `QuaternionBox` and its neighbours) and `CodeWalker.WinForms.csproj`;
  - the 103 `CodeWalker/**/*.cs` files with SharpDX;
  - `CodeWalker/CodeWalker.csproj` (SharpDX package references out);
  - `CodeWalker/Rendering/DirectX/DXCompat.cs`: SharpDX overloads out;
  - `GpuBuffers.cs`, `PostProcessor.cs` and `DXManager.cs`: `Utilities.Write/Read` → `MemoryMarshal.Write/Read` or `Unsafe`;
  - `Renderable.cs`: `DataStream` → a pinned span;
  - the 14 `tests/RenderLook` files that use SharpDX types.
- Test: `tests/RenderLook/T_MathMigration.cs`.

**Steps:**
- [ ] Write `VectorTextUnchanged` first:
  - find every place that turns a vector, matrix or colour into text for a user or a file: grep for `.ToString()` on those types, string interpolation of them, and `PropertyGrid`-shown types;
  - assert the text for fixed values, captured from the SharpDX build at BASE (Task 1 state).
  - Run on the current tree. Expected: FAIL, because the tree doesn't compile.
- [ ] Convert in the same way as Task 3. Where the app relied on SharpDX `ToString`, format explicitly so the captured text stays the same.
- [ ] Grep gate: no `SharpDX` in any `.cs` or `.csproj` of CodeWalker, CodeWalker.WinForms, the launchers or tests/RenderLook.
- [ ] Build the whole solution into the scratchpad. Expected: 0 errors.
- [ ] Run the RenderLook full suite in the background. Expected: `ALL PASS`, with every earlier test included.
- [ ] Retake `shots.txt` with the new build and compare with `tests/RenderLook/compare.py` against `shots-before`. Expected: every shot passes.
- [ ] Run `Parity compare` again. Expected: `0`.
- [ ] Commit.

### Task 5: The user's tools on the new Core

**Files:**
- Modify `.cs` files in `H:/modding/stalker-viewer/tools/gtabuild` (about 26 math references) and `modelbuild` (about 10), and in minimapbuild, relbuild and ptxbuild wherever they compile against changed types.
- Remove the SharpDX `Reference`/`PackageReference` lines from all five csproj.

**Steps:**
- [ ] Build each tool against the converted Core and fix errors with the same mapping.
- [ ] Rerun every tool exactly as in Task 1 and hash the outputs. Expected: identical to `tools-baseline.json`.
- [ ] Grep gate: no `SharpDX` in the five tool folders (backups excluded).
- [ ] Commit in CodeWalker-me only a note in `tests/Parity/tools-baseline.json`'s sibling `tools-result.json`. The tools themselves are not in git.

### Task 6: Freeze the parity tests and drop the last SharpDX reference

**Files:**
- Modify `tests/MathParity`: replace live SharpDX calls with recorded expected values. Record a hash of all 2M pack results and a table of edge-case results, captured once from SharpDX. Then remove the `SharpDX.Mathematics` package.

**Steps:**
- [ ] Capture the expected values with the current SharpDX-referencing build. Switch the tests to them and remove the package.
- [ ] Run MathParity. Expected: `ALL PASS`.
- [ ] Final gate: `grep -rl SharpDX --include=*.csproj --include=*.cs .` over CodeWalker-me returns only non-building harnesses (`tests/Studio`, `tests/Minimap`) and docs. No `SharpDX*.dll` in the app's output folder.
- [ ] Commit. Report to the user: the branch, the gates' results, and the tool backups that can be deleted after their check.
