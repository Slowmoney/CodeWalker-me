# SharpDX out, System.Numerics in — design

## Why

SharpDX has not been maintained since 2019. After the move to .NET 8 and Vortice, CodeWalker still keeps it only for math types. Direct3D 11/12, the shader compiler, XAudio2 and XInput are already on Vortice. As a result every project carries two math libraries. The renderer has a translation layer (`Rendering/DirectX/DXCompat.cs`) that converts SharpDX colours and viewports to Vortice on every call. The user wants SharpDX gone from the code: from every project of CodeWalker-me and from their own tools in `H:/modding/stalker-viewer/tools`.

We stay on .NET 8. .NET 10 needs Visual Studio 2026, and the user debugs in Visual Studio 2022.

## Goals

- No SharpDX or SharpDX.Mathematics package or dll reference is left in any project that builds: CodeWalker, CodeWalker.Core, CodeWalker.WinForms, the small launchers, tests/RenderLook, and the user's tools gtabuild, minimapbuild, modelbuild, relbuild and ptxbuild (ptxbuild moves from the `H:/modding/CodeWalkerSource` Core to CodeWalker-me's, decided by the user on 2026-12-22).
- Math comes from System.Numerics (Vector2/3/4, Matrix4x4, Quaternion, Plane) and Vortice.Mathematics 2.1.0 (Color, Color3, Color4, BoundingBox, BoundingSphere, Ray, Viewport, Int2/3/4, Matrix3x3). Vortice.Mathematics is already in the build through Vortice.Direct3D11.
- The `DXCompat` overloads that take SharpDX types are removed. Vortice calls take our types directly.
- CodeWalker.Core moves from netstandard2.0 to net8.0.

## Non-goals

- No .NET version change.
- No refactoring beyond what the type change needs: no renames of members or files, no "while we're here" cleanups.
- No speed work. SIMD gains are a side effect, not a target.
- tests/Studio and tests/Minimap harnesses that already fail to build on .NET 8 (net48 csc/MSBuild scripts) are not ported. Their SharpDX references go away only if a file they share with a building project changes.

## Anti-goals: failure even if it compiles

- **Any game file written differently.** The XML export or the binary re-save of a file must stay byte-for-byte the same as before the change. A rotated bone, a flipped quaternion or a changed float rounding in a ymap, ydr or yft would reach the game silently.
- **Any rendered frame looking different** in the default, game and Ray modes.
- **The user's tools building but producing different output** from the same input.

## Approaches considered

1. **System.Numerics + Vortice.Mathematics (chosen by the user).** SharpDX leaves completely, DXCompat goes, the types match what Vortice expects. This is a large, mostly mechanical edit across 168 files. It carries a few real semantic traps, listed below.
2. Copying the SharpDX.Mathematics source (MIT) into the repo. The package goes and behaviour stays the same, but it is still SharpDX in all but name. Rejected by the user.

## Where SharpDX and Numerics differ

Measured on the live libraries on 2026-12-22, in `scratchpad/mathdiff`.

**Same bit for bit:**
- quaternion `*`;
- `RotationAxis` ↔ `CreateFromAxisAngle`, `RotationYawPitchRoll` ↔ `CreateFromYawPitchRoll`;
- `Matrix.RotationQuaternion` ↔ `Matrix4x4.CreateFromQuaternion`, `Quaternion.RotationMatrix` ↔ `CreateFromRotationMatrix`;
- `Vector3.Transform(v, q)`, matrix `*`, invert of a regular matrix;
- memory layout of Vector2/3/4, Matrix (M11..M44 row-major, 64 bytes), Quaternion (XYZW) and Color (RGBA bytes; `PackedValue` == SharpDX `ToRgba()`).

Struct layouts of resource blocks therefore read and write the same bytes.

**Different, each needs a helper with SharpDX semantics and a test:**

| SharpDX | Numerics | Difference |
|---|---|---|
| `Matrix.Invert(singular)` | `Matrix4x4.Invert` | SharpDX gives zeros, Numerics gives NaN and `false` |
| `Vector3.TransformCoordinate(v, m)` (8 uses) | `Vector3.Transform` | SharpDX divides by w |
| `Matrix.PerspectiveFovLH`, `LookAtLH`, `OrthoLH`… | `Create…LeftHanded` | Numerics' default is right-handed; the LeftHanded variants exist in .NET 8 |
| `v.Normalize()` (9 uses) | `Vector3.Normalize(v)` | in place vs. returned |
| `Half`, `Half2`, `Half4` (~80 uses) | — | no Half2/Half4 in either new library. Packing float→half differs: SharpDX truncates, `System.Half` rounds to nearest (41% of 2M random floats differ by one bit; 65520 → 7BFF vs 7C00; 5.96e-8 → 0000 vs 0001). Unpacking is identical for all 65536 values. Our own `Half`/`Half2`/`Half4` over `ushort` keep SharpDX's truncating pack, tested bit for bit against SharpDX on all edge cases and ≥2M random floats; unpack goes through `System.Half` |
| `Vector3[i]`, `Matrix[r, c]`, named statics (`Vector3.ForwardLH`, `Matrix.Identity`…), `Color` named colours, `Color4` ops, `BoundingBox` methods, `MathUtil` | partly | mapped one by one; a missing member becomes a helper |

`System.Drawing.Color` and `Rectangle` already clash with SharpDX's in WinForms files. Those files keep their aliases, now pointing at Vortice.Mathematics.

## How it's built

- **Helpers.** `CodeWalker.Core/Utils/MathCompat.cs` keeps SharpDX semantics where they differ (table above), plus `Half2`/`Half4`. Each helper gets a parity test: the same random inputs through SharpDX and through the helper, results equal bit for bit. Mark the near-equal cases explicitly. SharpDX stays referenced only by the parity test project until the last step, then that project drops it too and keeps fixed expected values.
- **Order.** Each step is its own commit on the branch. Core's public types change in step 1, so CodeWalker, WinForms and the tests do not compile again until step 4: no temporary SharpDX↔Numerics shims are written. The gates are: after step 1, Core and the corpus tool build and the corpus matches the baseline; after step 4, the whole solution builds, RenderLook is green, the screenshots match, and the corpus is rerun. The branch is merged only after step 5 passes.
  0. **Baseline before any code change.** Export XML for a fixed corpus and record SHA-256 of each XML, of each binary re-save, and of each XML→binary import of that XML (import is where half packing and quaternions are written). Save that as the expected file. Corpus: the first 15 files of each type (ydr, ydd, yft, ytd metadata, ybn, ymap, ytyp, ynd, ynv, ycd, ypt, awc metadata, rel) in stable path order from the user's `D:/Games/GTAV`. Add the user's own outputs: the stalker map and peds/mutants yft/ydd they build. The tool is a small console project under `tests/`.
  1. CodeWalker.Core: target net8.0, SharpDX → Numerics/Vortice.Mathematics + MathCompat. The corpus must match the baseline exactly.
  2. CodeWalker.WinForms (1 file).
  3. CodeWalker app and renderer:
     - `DXCompat` SharpDX overloads removed;
     - `Utilities.Write/Read` → `MemoryMarshal`/`Unsafe`;
     - `DataStream` → pinned span;
     - RenderLook suite green;
     - screenshots in the app match the pre-change ones in default, game and Ray modes. They are taken through MCP on port 8766 at fixed cameras, compared by pixel difference.
  4. Launchers and tests/RenderLook: no SharpDX left.
  5. User's tools: retarget to net8.0, reference the net8.0 Core, SharpDX types replaced. The tools are not in git, so first copy each tool folder to a dated backup next to it.
     - **Inputs.** gtabuild uses the smallest level's exported XML in `H:/modding/stalker-export/roads7_levels_src`, run the way `scripts/gta/build-roads7-src.sh` runs it. modelbuild uses `buildall` on one mutants build and the bloodsucker build from `scripts/gta-models` (mutants.py output), plus `skelcheck` on the results. minimapbuild uses its usual input. ptxbuild uses the particle dictionaries the user builds with it (YPT XML round trip).
     - **Rule.** Each tool's output must match byte for byte the output of the same tool built against today's CodeWalker-me Core, still on SharpDX.
     - **ptxbuild re-baseline.** Same as minimapbuild: its baseline is ptxbuild built against today's CodeWalker-me Core. A difference from its CodeWalkerSource build is reported before the math change.
     - **minimapbuild re-baseline.** minimapbuild currently links a different, older CodeWalker.Core (from `CalculatorModelCount`), so its baseline is made first by pointing it at today's CodeWalker-me Core. If that alone changes its output, that is reported to the user before the math change.
- **Where.** Branch `numerics` in the main checkout `H:/modding/CodeWalker-me`, with no worktree. Merge to master only after the user says so, and push only on request.

## Left to the builder

- The exact mapping of each SharpDX member not listed above. If it has no Numerics/Vortice equivalent, add it to MathCompat with a parity test.
- How the parity tests sample inputs, as long as they include identity, singular, zero-length and large values.
- The corpus tool's file layout and output format.
