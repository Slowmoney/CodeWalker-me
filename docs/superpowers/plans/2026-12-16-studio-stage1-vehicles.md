# Studio, stage 1 (vehicles): implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A `StudioForm` window (Tools menu) where the user picks a vehicle from a browser, sees it in 3D, and tries paint, livery, mods, wheels, parts, LOD and render modes, with a read-only Meta panel and MCP access.

**Architecture:** One Form hosting WeifenLuo dock panels. The 3D view is a panel control the renderer draws into (needs a small `DXManager` change, Task 1). Everything the user can toggle lives in one `StudioState` object; UI panels write to it, the render loop and MCP read it. Heavy work (catalog, thumbnails) runs on the shared `DataLoop`; the UI thread only paints finished results. Mod / carcols logic is **extracted** from `VehicleForm` into a shared class, not copied.

**Tech Stack:** C# net48 WinForms, SharpDX (D3D11), WeifenLuo.WinFormsUI.Docking 3.0, `CodeWalker.Core` (`GameFileCache`, `CarColsFile`, `CarVariationsFile`, `VehicleMods`, `DataLoop`).

**Spec:** `docs/superpowers/specs/2026-12-16-studio-design.md` (stage 1 only; weapons = stage 2, meta editing/export = stage 3 get their own plans).

## Global Constraints

- Target `net48`; Core stays `netstandard2.0`. No new NuGet packages.
- Same process as the main window; Studio takes the **shared** `GameFileCache` (no second cache). Legacy game only.
- Nothing is read at window open; list, thumbnails and parts load in the background; changing a variant must not block the UI thread.
- No code or assets from Egorika Vehicle Studio or AddonWeapons Builder.
- Paint finishes (pearl, matte, chrome, worn, metal) are shown approximately and labelled «приближённо»; palette colour + ID are exact.
- Local `.yft` without meta: paint, parts/bones, LOD work; livery and mods panels say «нет меты для этой модели».
- All new files under `CodeWalker/Studio/`; tests are console harnesses under `tests/Studio/` (not part of the csproj; see "How tests run").
- Commits end with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`; commit only the files of the task.

## How tests run

There is no test project. Each `tests/Studio/Txx_*.cs` is a console program with `Main` that prints `PASS`/`FAIL name` lines and sets exit code 1 on any FAIL. Build and run (Git Bash), after a Debug build of `CodeWalker.csproj` into `$O` (use a scratch dir, never `bin/`; the user's CodeWalker locks `bin\Release`):

```
O=/c/Temp/claude/studio-out
P:/VisualStudio/2022/MSBuild/Current/Bin/Roslyn/csc.exe -nologo -out:$O/T.exe -r:$O/CodeWalker.Core.dll -r:$O/CodeWalker.exe -r:$O/SharpDX.dll -r:$O/SharpDX.Mathematics.dll -r:"C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.1/Facades/netstandard.dll" -r:System.Core.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll tests/Studio/Txx_name.cs && $O/T.exe
```

Real-data tests use `D:\Games\GTAV` (read-only) and `GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null)` then `GameFileCacheFactory.Create()`, `SetGTAFolder`, `Init`.
Build command for the app: `MSBuild.exe CodeWalker.csproj -restore -p:Configuration=Debug -p:OutDir=$O/ -v:m -nologo "-clp:ErrorsOnly;Summary"` and expect `Ошибок: 0`.

## Review Focus

1. Vehicle with **no** carcols/carvariations entry or a missing `_hi` yft: panels show a message, window does not throw.
2. **Rapid switching** of vehicles (arrow keys through the browser): old load results must not overwrite the new selection.
3. Mod kit whose `modelName` is a bare hash / part missing from the fragment: warning shown, other slots still work.
4. Studio opened **before** the game cache is ready: list shows progress, fills in later, no exception, no second cache.
5. Closing Studio mid-load / thumbnail render: no crash, loops stop, main window unaffected.

## File structure

| File | Responsibility |
|---|---|
| `CodeWalker/Rendering/DirectX/DXManager.cs` (modify), `IDXHost.cs` (new) | let a Form name a child control as the render surface |
| `CodeWalker/Studio/StudioState.cs` | the one state object: selected vehicle, paint, livery, mods, wheel, part visibility, LOD, render mode; `Changed` event + `Version` counter |
| `CodeWalker/Studio/VehicleCatalog.cs` | list of vehicles (name, make, display name, class, source) built from the cache on the data loop |
| `CodeWalker/Studio/PaintPalette.cs` | game colours (id, name, RGB, kind) from carcols + finish approximation |
| `CodeWalker/Studio/VehicleModApplier.cs` | mod selection / hide-stock / reset logic extracted from `VehicleForm` |
| `CodeWalker/Studio/StudioForm.cs` (+Designer) | Form, dock layout, 3D host, camera, render loop (`DXForm`, `IDXHost`), `Renderer` field |
| `CodeWalker/Studio/Panels/*.cs` | `BrowserPanel`, `PaintPanel`, `LiveryPanel`, `ModsPanel`, `WheelsPanel`, `PartsPanel`, `MetaPanel` (each a `DockContent`) |
| `CodeWalker/Studio/ThumbnailService.cs` | background thumbnail render + disk cache |
| `CodeWalker/Studio/StudioMcp.cs` | MCP tools `studio_state`, `studio_select_vehicle`, `studio_set` |
| `tests/Studio/T*.cs` | harnesses |

---

### Task 1: Render into a child control (`IDXHost`)

**Files:** Create `CodeWalker/Rendering/DirectX/IDXHost.cs`; modify `CodeWalker/Rendering/DirectX/DXManager.cs` (lines using `form.Form.Handle` / `ClientSize`: 57-61, 113, 125-129, 213-214, 255-261, 286-325); test `tests/Studio/T01_dxhost.cs`.

**Interfaces:**
- Produces: `public interface IDXHost { Control RenderControl { get; } }` — optional, implemented by a `DXForm`. `DXManager` uses `(dxform as IDXHost)?.RenderControl ?? dxform.Form` for swap-chain `OutputHandle`, `ClientSize`, `ClientSizeChanged` and viewport. Forms that don't implement it behave exactly as today.

- [ ] **Step 1: Write `T01_dxhost.cs`**: a form with a docked top `Panel` (height 40) and a fill `Panel` implementing `IDXHost`; init `DXManager`, wait for a frame via `CaptureNextFrame()`, assert captured bitmap size == the fill panel's `ClientSize` (not the form's). Also assert a plain `DXForm` still captures at form `ClientSize`. Prints `PASS host-size` / `PASS legacy-size`.
- [ ] **Step 2: Run, expect FAIL** (`IDXHost` undefined).
- [ ] **Step 3: Implement** `IDXHost` and the `DXManager` change: a private `Control Surface => (dxform as IDXHost)?.RenderControl ?? dxform.Form`; replace every `dxform.Form.ClientSize`/`Handle` use with `Surface`. Keep Form-level events (`Load`, `FormClosing`, `ResizeBegin/End`) on the Form; move `ClientSizeChanged` to `Surface`. Minimised check stays on the Form.
- [ ] **Step 4: Build + run, expect both PASS**; also launch the main app via MCP `screenshot` of World view is unchanged (no `IDXHost` there).
- [ ] **Step 5: Commit** `feat: DXManager can render into a child control (IDXHost)`.

### Task 2: `StudioState`

**Files:** Create `CodeWalker/Studio/StudioState.cs`; test `tests/Studio/T02_state.cs`.

**Interfaces:**
- Produces:
  ```csharp
  public enum StudioRenderMode { Solid, Wireframe, Material, Rendered }
  public enum PaintFinish { Classic, Matte, Chrome, Worn, Metal }
  public class StudioState {
    public int Version { get; }                       // ++ on every change
    public event Action<StudioState,string> Changed;  // (state, propertyName), raised on the thread that set it
    public string VehicleName { get; set; }           // lower-case model name or null
    public bool HighDetail { get; set; } = true;      // LOD: _hi or base
    public int? PrimaryColorId, SecondaryColorId, PearlColorId, WheelColorId, InteriorColorId, DashColorId;
    public PaintFinish PrimaryFinish { get; set; }
    public int? LiveryIndex { get; set; }             // index into the model's livery list
    public Dictionary<int,int> ModSelection { get; }  // eVehicleModType -> option index (absent = stock)
    public bool HideStockBody { get; set; }
    public int? WheelIndex { get; set; }
    public HashSet<string> HiddenParts { get; }       // part/bone names
    public string IsolatedPart { get; set; }
    public StudioRenderMode RenderMode { get; set; }
    public void ResetVariant();                       // clears everything except VehicleName/HighDetail/RenderMode
    public Dictionary<string,object> ToDictionary();  // for MCP get_state
    public bool TrySet(string key, string value, out string error); // for MCP studio_set
  }
  ```
  Selecting a different `VehicleName` calls `ResetVariant()` first (variants are per vehicle, session only).

- [ ] **Step 1: Tests** (`T02`): changing `PrimaryColorId` raises `Changed("PrimaryColorId")` and bumps `Version`; setting same value raises nothing; `VehicleName="a"→"b"` clears colour/mods/parts; `TrySet("primary","12")`→`PrimaryColorId==12`, `TrySet("primary","zz")` returns false with an error text; `ToDictionary()` contains key `vehicle`.
- [ ] **Step 2: Run, FAIL. Step 3: Implement** the class (setters compare then raise; `TrySet` keys: `primary, secondary, pearl, wheel, interior, dash, finish, livery, wheelIndex, lod, mode, hideStock, mod:<type>`). **Step 4: PASS. Step 5: Commit** `feat(studio): StudioState`.

### Task 3: `VehicleCatalog`

**Files:** Create `CodeWalker/Studio/VehicleCatalog.cs`; test `tests/Studio/T03_catalog.cs` (real data).

**Interfaces:**
- Consumes: `GameFileCache.VehiclesInitDict : Dictionary<MetaHash,VehicleInitData>`, `GlobalText.TryGetString`, `DataLoop`.
- Produces:
  ```csharp
  public class VehicleEntry { public string Name; public string Make; public string DisplayName; public string VehicleClass; public string Source; /* "game" | "mods" | dlc name */ }
  public class VehicleCatalog {
    public VehicleCatalog(GameFileCache gfc);
    public IReadOnlyList<VehicleEntry> Entries { get; }   // immutable snapshot, replaced atomically
    public bool Ready { get; }
    public event Action Updated;                          // raised when a new snapshot is published (any thread)
    public void BuildAsync(DataLoop loop);                // waits for gfc.IsInited-equivalent, then builds; idempotent
    public static IEnumerable<VehicleEntry> Filter(IEnumerable<VehicleEntry> all, string text, string vehicleClass);
  }
  ```

- [ ] **Step 1: Tests:** `Filter` unit cases on a hand-made list (text matches name, make, display name case-insensitively; class filter; empty = all). Real data: after `Init`, `BuildAsync` then `Ready` within 5 s; `Entries.Count > 400`; entry `adder` exists with non-empty `DisplayName`; `Updated` fired ≥1 time; calling `BuildAsync` twice does not duplicate entries.
- [ ] **Step 2: FAIL. Step 3: Implement.** If the cache is not initialised when `BuildAsync` is called, re-run when `GameFileCache.Inited` event fires (Review Focus 4). **Step 4: PASS. Step 5: Commit.**

### Task 4: `PaintPalette`

**Files:** Create `CodeWalker/Studio/PaintPalette.cs`; test `tests/Studio/T04_palette.cs` (real data).

**Interfaces:**
- Consumes: `CVehicleModelInfoVarGlobal.Colors` / `.MetallicSettings` (from the global `carcols.ymt`, loaded by `GameFileCache.InitVehicles`; find how it is stored and expose it if only local — see `GameFileCache.cs:1597-1660`).
- Produces:
  ```csharp
  public class PaintColor { public int Id; public string Name; public System.Drawing.Color Rgb; public string Group; }
  public class PaintPalette {
    public static PaintPalette FromCache(GameFileCache gfc);   // null-safe: empty palette if carcols not loaded
    public IReadOnlyList<PaintColor> Colors { get; }
    public PaintColor ById(int id);                            // null if unknown
    public static System.Drawing.Color Apply(PaintFinish f, System.Drawing.Color c); // approximation used for preview swatches and shader tint
  }
  ```

- [ ] **Step 1: Tests:** palette has > 100 colours; id 0 exists and is black-ish; every id unique; `ById(9999)` is null; `Apply(Classic,c)==c`; `Apply(Matte,c)` has lower brightness variance than `c` (document the rule: matte = desaturate 15 %, chrome = grey 0.75 luminance of c).
- [ ] **Step 2: FAIL. Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 5: Extract mod logic from `VehicleForm`

**Files:** Create `CodeWalker/Studio/VehicleModApplier.cs`; modify `CodeWalker/VehicleForm.cs` (`ApplyModSelection` 952-1021, `LoadModPartDrawable` 1023-1057, `ClearModPartCache` 1059, hide-stock 1074-1137, `RefreshMods` 1168); test `tests/Studio/T05_mods.cs` (real data).

**Interfaces:**
- Produces:
  ```csharp
  public class VehicleModApplier {
    public VehicleModApplier(GameFileCache gfc, Renderer renderer);
    public VehicleMods Current { get; }                         // null = no meta
    public void Load(Vehicle v);                                // builds VehicleMods.Build(v, gfc, partLoader); fills Warnings
    public void Select(eVehicleModType type, int optionIndex);  // -1 = stock
    public void Apply(Vehicle v);                               // pushes selection into Renderer.VehicleHidden* / part draw flags
    public void SetHideStock(bool hide, Vehicle v);
    public IReadOnlyList<string> HiddenStockParts { get; }      // names hidden by turnOffBones for the current selection
    public void Reset(Vehicle v);
    public void Clear();                                        // drops the part cache
  }
  ```
  `VehicleForm` is changed to call this class so there is one implementation.

- [ ] **Step 1: Tests:** for `sultan`, `elegy2`, `adder` (use any that have kits; test must discover at least one with `Slots.Count > 0` and skip otherwise): `Load` gives `Current.Slots`; `Select(slot,1)` then `Apply` sets `Renderer.VehicleHiddenGeometriesOwner == v.NameHash` when the option has `turnOffBones`; `HiddenStockParts` non-empty in that case; `Reset` restores empty; vehicle without kit → `Current.HasMods == false` and no exception.
- [ ] **Step 2: FAIL. Step 3: Move** the code into the class (behaviour unchanged), replace the `VehicleForm` bodies with calls. **Step 4:** app builds with 0 errors; T05 PASS; open `VehicleForm` via MCP/launcher is not required but run the existing `T9x` style smoke if available. **Step 5: Commit** `refactor: mod logic shared (VehicleModApplier)`.

### Task 6: Paint in the renderer (spike first)

**Files:** modify `CodeWalker/Rendering/Renderer.cs` (`RenderVehicle` 4007-4020, fragment draw ~3790-3830), `CodeWalker/Rendering/Shaders/BasicShader.cs` (tint/diffuse handling ~575-725); test `tests/Studio/T06_paint.cs` (screenshot diff).

**Interfaces:**
- Produces on `Renderer`: `public VehiclePaint Paint;` where
  ```csharp
  public class VehiclePaint { public Color4 Primary, Secondary, Pearl, Wheel, Interior, Dash; public bool Enabled; }
  ```
  When `Enabled`, geometry whose shader name starts with `vehicle_paint` (paint1…paint9, and `_ls`/`_decal` variants) is tinted by `Primary`/`Secondary`, wheel geometry by `Wheel`, interior shaders by `Interior`/`Dash`; everything else unchanged.

- [ ] **Step 1 (spike, decision gate):** in a scratch harness, list the shader names and `ShaderParamNames` of the geometries of `adder` and `elegy2` (`ydr_info`/MCP or code) and write the result in the commit message. Decide per shader family which parameter carries the paint colour (`matDiffuseColor`? tint palette?). **If the shaders cannot be recoloured without a new constant-buffer field, add one `Vector4 PaintColor` + `uint PaintMode` to `BasicShader`'s entity/geometry constants and the pixel shader.**
- [ ] **Step 2: Test:** render `adder` with `Paint.Primary` red then blue via `CaptureNextFrame`; assert mean hue of the body region differs by > 60° and that a frame with `Enabled=false` equals the stock frame within a small tolerance.
- [ ] **Step 3: Implement. Step 4: PASS. Step 5: Commit.** (If the pixel shader changes, `Shaders/` HLSL files go in the same commit and the CI zip already ships `Shaders/`.)

### Task 7: `StudioForm` shell + 3D host + camera

**Files:** Create `CodeWalker/Studio/StudioForm.cs`, `StudioForm.Designer.cs`; modify `CodeWalker/WorldForm.cs`, `WorldForm.Designer.cs` (Tools menu item «Studio…»); test `tests/Studio/T07_shell.cs`, plus an MCP `screenshot` check.

**Interfaces:**
- Consumes: `IDXHost` (T1), `StudioState` (T2), `VehicleModApplier` (T5), `Renderer.Paint` (T6).
- Produces: `public partial class StudioForm : Form, DXForm, IDXHost` with `public Renderer Renderer`, `public StudioState State`, `public StudioForm(GameFileCache gfc, DataLoop loop)`, `public void SelectVehicle(string name)`, `public DockPanel Dock`. Camera: orbit (left drag), pan (middle), zoom (wheel), free-fly toggle (`F`), as in `VehicleForm`'s input handlers (reuse the same `InputManager` pattern). Vehicle load runs on the data loop with a generation counter; a stale result is discarded (Review Focus 2).

- [ ] **Step 1: Test** `T07`: construct `StudioForm` with a cache, call `SelectVehicle("adder")`, wait ≤ 10 s until `State.VehicleName=="adder"` and the vehicle is drawn (`CaptureNextFrame` non-black); then `SelectVehicle("sultan")` immediately followed by `SelectVehicle("elegy2")`: final state `elegy2` and no exception (Review Focus 2).
- [ ] **Step 2: FAIL. Step 3: Implement** form with a central `Panel` as `RenderControl`, DockPanel around it, layout saved to `%APPDATA%\CodeWalker\studio-layout.xml` on close and restored on open (ignore a corrupt file). Menu item opens one instance (second click focuses it). Closing disposes the renderer and unsubscribes (Review Focus 5). Also `public void OpenYft(string path)`: loads a local `.yft` into a `Vehicle` with `InitData == null` (paint, parts, LOD work; livery/mods panels show «нет меты для этой модели»); the browser gets an «Открыть .yft…» button. Add to the T07 test: open a yft extracted from the real game to a temp file and assert it is drawn.
- [ ] **Step 4:** build, run via MCP: `list_windows` shows `StudioForm`; `screenshot` returns the 3D view. **Step 5: Commit.**

### Task 8: Browser panel (+ thumbnails later)

**Files:** Create `CodeWalker/Studio/Panels/BrowserPanel.cs`; test `tests/Studio/T08_browser.cs`.

**Interfaces:** Consumes `VehicleCatalog`, `StudioForm.SelectVehicle`. Produces `BrowserPanel : DockContent` with search box, class filter, a virtual-mode `ListView`/custom list (tens of thousands of rows must not freeze), `public string SelectedName`, `public Image Thumbnail(string name)` hook used by Task 12.

- [ ] **Step 1: Tests:** with a fake catalog of 5000 entries: typing in the search box filters in < 100 ms (assert via `Stopwatch`); arrow-key selection raises `SelectVehicle` once per key; empty catalog shows the text «Загрузка списка…» and, after `Updated`, shows rows (Review Focus 4).
- [ ] **Step 2: FAIL. Step 3: Implement** (debounce search 150 ms; filtering on the data loop). **Step 4: PASS. Step 5: Commit.**

### Task 9: Paint + livery panels

**Files:** Create `Panels/PaintPanel.cs`, `Panels/LiveryPanel.cs`; test `T09_paint_livery.cs`.

**Interfaces:** Paint panel: swatch grid from `PaintPalette` for Primary / Secondary / Pearl / Wheel / Interior / Dash, finish selector with the label «приближённо», color name + ID shown under the swatch. Livery panel: list from the model's `CarVariationsFile` (liveries + colour combinations) → `State.LiveryIndex`, selecting a combination sets the four colour ids. Both only write `StudioState`; `StudioForm` copies state into `Renderer.Paint` / livery material in the render loop when `State.Version` changed.

- [ ] **Step 1: Tests:** clicking swatch id N sets `State.PrimaryColorId==N` and after one render tick `Renderer.Paint.Primary` equals `PaintPalette.Apply(finish, ById(N).Rgb)`; livery list for a model with carvariations is non-empty; for a model without meta the panel shows «нет меты для этой модели» and is disabled (Review Focus 1).
- [ ] **Step 2: FAIL. Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 10: Mods + Meta panels

**Files:** Create `Panels/ModsPanel.cs`, `Panels/MetaPanel.cs`; test `T10_mods_panel.cs`.

**Interfaces:** Mods panel: one group per `VehicleModSlot` (radio list of options, `Stock` first), a «Скрытые стоковые части» list from `VehicleModApplier.HiddenStockParts`, `Warnings` shown in a collapsible strip, «Сбросить» button. Meta panel: read-only text of the carcols kit / carvariations entry for the current selection (reuse `CarColsFile` XML output if it exists, else pretty-print the selected objects) with a note which record caused each hidden part.

- [ ] **Step 1: Tests:** selecting a slot option writes `State.ModSelection`, triggers `VehicleModApplier.Select/Apply`; a kit whose part name is only a hash puts a line into Warnings and leaves other slots working (Review Focus 3); Meta text for the selection contains the option's `modelName` and the bone name.
- [ ] **Step 2: FAIL. Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 11: Wheels + Parts panels, LOD and render modes

**Files:** Create `Panels/WheelsPanel.cs`, `Panels/PartsPanel.cs`; modify `StudioForm` toolbar (LOD toggle, Solid/Wireframe/Material/Rendered, orbit/free camera); test `T11_parts.cs`.

**Interfaces:** Wheels from `CVehicleModelInfoVarGlobal.Wheels[][]` grouped by wheel type (category = `VWT_*`), selection → `State.WheelIndex`; applying means swapping the wheel drawables the same way mods do (via `VehicleModApplier`, add `SelectWheel(int type,int index)`). Parts panel: tree of fragment parts/bones with checkboxes → `State.HiddenParts`, double-click / context menu «Изолировать» → `State.IsolatedPart`; applied through `Renderer.SelectionDrawableDrawFlags`. LOD toggle reloads `Vehicle.Init(name, gfc, hidef)`; Render modes map to existing `Renderer` flags used by `VehicleForm.RenderModeComboBox`.

- [ ] **Step 1: Tests:** unchecking a part sets its draw flag false and a frame diff vs. all-checked is non-zero; isolate hides all other parts; LOD toggle changes loaded yft name `x_hi` ↔ `x`; wheel list non-empty for `adder`; mode `Wireframe` sets the renderer flag.
- [ ] **Step 2: FAIL. Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 12: Thumbnails

**Files:** Create `CodeWalker/Studio/ThumbnailService.cs`; modify `BrowserPanel`; test `T12_thumbs.cs`.

**Interfaces:** `public class ThumbnailService { public ThumbnailService(GameFileCache gfc, DataLoop loop, string cacheDir); public Image TryGet(string name); public void Request(string name); public event Action<string> Ready; }`. Cache dir `%LOCALAPPDATA%\CodeWalker\studio-thumbs`, file `<name>.<gameBuildKey>.png` (key = hash of `gta5.exe` size+mtime). Requests are processed one at a time, lowest priority, only for rows currently visible.

- [ ] **Step 1 (spike, decision gate):** render a vehicle into a 256x160 image using a second, never-shown render host (`IDXHost` panel on an off-screen form). **If that works reliably, use it. If not, fall back to capturing `Studio`'s main view once, the first time a vehicle is opened, and saving that frame as its thumbnail.** Record the choice in the commit message.
- [ ] **Step 2: Tests:** `Request("adder")` → `Ready("adder")` within 15 s and a PNG file exists; second run of the process returns from disk without rendering (`TryGet` non-null immediately); cache invalidates when the build key changes; disposing the service mid-queue throws nothing (Review Focus 5).
- [ ] **Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 13: MCP tools

**Files:** Create `CodeWalker/Studio/StudioMcp.cs`; modify `CodeWalker/WorldForm.Mcp.cs` (`McpRegisterTools`, `McpRendererOf` already finds a `Renderer` field/property on `StudioForm`); test `T13_mcp.cs` (HTTP against `127.0.0.1:8765`).

**Interfaces:** tools `studio_state` (returns `StudioState.ToDictionary()` + catalog count + warnings), `studio_select_vehicle {name}`, `studio_set {key,value}` (uses `StudioState.TrySet`, error text back to the caller). All run state changes on the UI thread via the existing `McpUi`. `screenshot window=studio` already works through `Renderer`.

- [ ] **Step 1: Test:** with the app running: `list_windows` contains `StudioForm`; `studio_select_vehicle adder` → `studio_state.vehicle=="adder"`; `studio_set primary 12` → state echoes 12 and the screenshot differs from before; `studio_set primary zz` returns an error, state unchanged.
- [ ] **Step 2: FAIL. Step 3: Implement. Step 4: PASS. Step 5: Commit.**

### Task 14: Lazy-open, cleanup and release check

**Files:** modify as found; test `T14_lazy.cs`.

- [ ] **Step 1: Test:** time from `new StudioForm` to first paint with a cold (not yet inited) cache < 2 s; no `GameFileCache` allocations besides the shared one (count `GameFileCacheFactory.Create` calls == 0 from Studio); open → close → open ×10 leaves thread count and `Renderer` instances unchanged (±1).
- [ ] **Step 2: Fix what fails. Step 3:** run the whole `tests/Studio` suite, build Release into a scratch dir with the CI commands, and confirm `.github/workflows/build.yml` still packages (no new files outside existing dirs). **Step 4: Commit.**
- [ ] **Step 5 (honest report):** list in the final report which parts were verified by harness, by MCP screenshot, and which only by build (live-window UI interactions are verified only if they were actually clicked through).

---

## Self-review notes

- Spec coverage: panels (T7–T11), paint/finish (T4,T6,T9), livery (T9), mods + hidden stock + warnings (T5,T10), wheels (T11), parts/bones/LOD/render modes (T11), thumbnails (T12), layout saved (T7), shared cache + lazy (T3,T7,T14), MCP (T13), local `.yft` without meta (T9/T10 messages; **gap closed here:** opening a local `.yft` file is added to T7's scope as `StudioForm.OpenYft(string path)` using `YftFile` + `Vehicle` with a null `InitData`, and the browser has an «Открыть .yft…» button; test in T07: open a yft from the real game via `RpfManager`-extracted bytes, assert paint/parts work and livery/mods panels show the «нет меты» text).
- Out of this plan: weapons (stage 2), meta editing/export (stage 3), FiveM/RPF/DLC sources beyond what `GameFileCache` already gives.
- Known risks: T6 (shader paint colour) and T12 (off-screen render host) have explicit spike gates; T1 touches the shared `DXManager` used by every window, so the T1 regression check (World view screenshot) is mandatory.
