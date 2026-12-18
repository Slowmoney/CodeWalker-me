# Режим «Ray» — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Режим «Ray» в CodeWalker: фотореалистичная трассировка пути на DXR (D3D12) по сцене вокруг камеры — физические солнце/небо/луна, лампы ночью, прогрессивное накопление неподвижного кадра и «Снять кадр» в PNG/EXR.

**Architecture:** Рядом с D3D11 живёт `RayDevice` (D3D12 на том же адаптере). Снимок сцены (сущности в радиусе без фрустума, трава, вода, лампы) превращается в BLAS (кэш по геометрии) + TLAS, вершины/текстуры/материалы/лампы — в bindless-буферы. Трассировка — compute-шейдеры SM 6.6 с inline `RayQuery` (DXR 1.1), без state object. Накопление во float-буфере, тонемап в общую с D3D11 текстуру, финальный проход D3D11 выводит её.

**Tech Stack:** .NET 8 WinForms, Vortice 3.9.0 (`Direct3D11`, + `Direct3D12`, `Dxc`), DXC из Windows SDK 10.0.26100 (`dxc.exe`) для `.cso`, тесты — `tests/RenderLook` (свой раннер `Register`/`Check`).

**Spec:** `docs/superpowers/specs/2026-12-18-ray-render-mode-design.md`

## Global Constraints

- Ветка `net8`, worktree `H:/modding/CodeWalker-net8`; без новых worktree, без `git stash`; коммитить только свои файлы явными путями (в дереве есть незакоммиченные правки хозяина: `WorldForm.cs`, `WorldForm.Mcp.cs`, `Space.cs`, `Particles/*`, `Project/*`, `SettingsForm.cs`, `WorldForm.GtaMap.cs`); в файлах хозяина — только строки-хуки.
- Коммиты заканчиваются `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; не пушить.
- «Обычный» и «Как в игре» не меняются: `tests/RenderLook/shots.py` + `compare.py` против `tests/RenderLook/baseline` (правило: медиана 0, сдвиг среднего ≤ 0.5/255, ≤ 8% пикселей).
- Пакеты: `Vortice.Direct3D12` 3.9.0, `Vortice.Dxc` 3.9.0 (только если нужен в рантайме; шейдеры — готовые `.cso`).
- Требование «Ray»: `D3D12_RAYTRACING_TIER_1_1` и Shader Model 6.6; иначе пункт неактивен, подсказка с причиной, без исключений.
- Шейдеры Ray: `CodeWalker.Shaders/Ray/*.hlsl` → `Shaders/Ray*.cso`, профиль `cs_6_6` через `tools/build-shaders.sh` (ветка для профилей `*_6_*` вызывает `dxc.exe -T <profile> -E main -HV 2021`).
- Сборка: `dotnet build CodeWalker/CodeWalker.csproj -c Release -v q -nologo` и `tools/build-apps.sh` → «errors 0»; тесты `dotnet run --project tests/RenderLook -c Release` → 0 FAIL (GPU-тесты Ray пропускаются с `SKIP`, если нет DXR).
- MCP моей сборки — порт 8766 (`python tools/mcp-call.py 8766 …`); экземпляр хозяина (CodeWalker-me, 8765) не трогать; закрывать только свой процесс по PID без `/F`.
- Значения из спеки: радиус сцены 1500 м; отскоки 2–16, по умолчанию 6, не меньше 4 в режиме окна по умолчанию; бюджет ~12 мс GPU на кадр окна; солнце ~100 000 лк в зените; `TimeFlags` биты 0–11 — часы 0–11, 12–23 — часы 12–23; «Снять кадр»: окно/2K/4K/8K, 256/1024/4096 проходов; окно в Ray обновляется не реже 10 раз/с; ожидание подгрузки ≤ ~10 с в окне, «Снять кадр» ждёт полной.
- Язык интерфейса — русский (как «Обычный», «Как в игре», «Графика»).

## Review Focus

1. Долгий рендер (8K, много проходов) не вызывает TDR/сброс устройства: каждая отправка на GPU ограничена по времени (тайлы/доли проходов), устройство переживает 8K × 4096 (тест в Task 11: «Снять кадр» 8K с малым бюджетом идёт отправками < 0.5 с каждая).
2. Битые/необычные данные: неизвестный тип вершин, вырожденные треугольники, отсутствующая текстура, геометрия без индексов → геометрия пропускается или серый материал, без исключения и без «дыр» в соседней геометрии (тест в Task 3 и Task 6).
3. Переключение Ray ↔ «Обычный» 10 раз и ресайз окна в Ray → ресурсы D3D12 освобождаются/пересоздаются, видеопамять возвращается, D3D11-сцена снова рисуется, нет чёрного кадра (проверка в Task 2 и Task 12).
4. Камера/время/погода меняются во время «Снять кадр» → сохранённый файл соответствует состоянию на момент нажатия (снимок сцены и камеры фиксируется), окно может обновляться (тест в Task 11).
5. Ночная сцена с тысячами LOD-огней + лампы, выключенные по часам → выключенные не светят, выбор ламп не деградирует до перебора (тест в Task 5 на `TimeFlags`, Task 9 на выборку).

---

### Task 1: Устройство D3D12, проверка DXR, сборка DXIL

**Files:**
- Modify: `CodeWalker/CodeWalker.csproj` (пакет `Vortice.Direct3D12` 3.9.0), `tests/RenderLook/RenderLook.Tests.csproj` (тот же пакет)
- Modify: `tools/build-shaders.sh` (профили `*_6_*` → `dxc.exe` из того же каталога SDK, `DXC` переопределяется переменной)
- Create: `CodeWalker/Rendering/Ray/RayDevice.cs`, `CodeWalker.Shaders/Ray/RayCommon.hlsli`, `CodeWalker.Shaders/Ray/RayClearCS.hlsl`
- Test: `tests/RenderLook/T_RayDevice.cs`

**Interfaces:**
- Produces:
  - `class RayDevice : IDisposable { ID3D12Device5 Device; ID3D12CommandQueue Queue; bool Supported; string Reason; static RayDevice Create(ID3D11Device d3d11, bool forceUnsupported = false); ulong AdapterLuid; void ExecuteAndWait(Action<ID3D12GraphicsCommandList4> record); ID3D12PipelineState LoadCompute(string csoName, ID3D12RootSignature rs); ID3D12RootSignature LoadRootSignature(string csoName); }` — `Create` никогда не бросает: при отсутствии DXR 1.1/SM 6.6 `Supported = false`, `Reason` по-русски.
  - Корневая подпись — в самом шейдере (`[RootSignature(...)]` в `RayCommon.hlsli`), bindless через `ResourceDescriptorHeap`.
  - `static ID3D11Device RayTestDevices.MakeD3D11()` / `RayDevice RayTestDevices.MakeRay()` в тестах (переиспользует `MakeDevice` из `T_GpuComposite.cs`); `static bool RaySkip(RayDevice r)` печатает `SKIP <name> (<Reason>)`.
- [ ] **Step 1: Тест** `T_RayDevice`: `RayDevice.Create(d3d11)` на этой машине → `Supported`, `AdapterLuid` равен LUID адаптера D3D11; `Create(d3d11, forceUnsupported: true)` → `!Supported`, `Reason` не пуст, без исключения; `RayClearCS` (UAV-буфер 16 float, записать `i * 0.5`) → readback совпадает.
- [ ] **Step 2:** `dotnet run --project tests/RenderLook -c Release -- RayDevice` → FAIL (нет типов).
- [ ] **Step 3:** Реализовать; `tools/build-shaders.sh Ray/RayClearCS cs_6_6` → `Shaders/RayClearCS.cso` (имя выхода — без подкаталога).
- [ ] **Step 4:** Тест PASS, сборка «Ошибок: 0», «Обычный» не затронут (новый код не вызывается).
- [ ] **Step 5:** Коммит `feat(ray): D3D12 device, DXR check, DXIL shader build`.

### Task 2: Режим «Ray» в переключателе, вывод D3D12 → окно, только просмотр

**Files:**
- Modify: `CodeWalker/Rendering/RenderLook/RenderLookSettings.cs` (`RenderLookMode.Ray` в конец; `ForcesDeferredHdr` не трогать для Ray)
- Create: `CodeWalker/Rendering/Ray/RayOutput.cs`, `CodeWalker/Rendering/Ray/RayRenderer.cs`, `CodeWalker/Rendering/Ray/RaySettings.cs`
- Modify: `CodeWalker/Rendering/Renderer.cs` (в Ray: не строить/не рисовать D3D11-сцену, вызвать `RayRenderer.Frame`), `CodeWalker/Rendering/ShaderManager.cs` (финальный проход: вывести `RayOutput.D3D11SRV`), `CodeWalker/WorldForm.RenderLook.cs` (пункт меню неактивен при `!Supported` с подсказкой `Reason`; в Ray — скрыть накладки и отключить выбор/гизмо), `CodeWalker/Rendering/Shaders/PostProcessor.cs` при необходимости (проход-копия)
- Test: `tests/RenderLook/T_RayOutput.cs`, дополнение `tests/RenderLook/T_Settings.cs`

**Interfaces:**
- Consumes: `RayDevice`.
- Produces:
  - `class RayOutput : IDisposable { RayOutput(RayDevice ray, ID3D11Device d3d11, int w, int h); ID3D12Resource Target12; ID3D11ShaderResourceView D3D11SRV; void Resize(int w, int h); void SignalFrom12(); void WaitIn11(ID3D11DeviceContext ctx); }` — общая текстура `R8G8B8A8_UNorm` + общий fence; запасной путь readback→upload, если открыть общий ресурс нельзя (ruling).
  - `class RayRenderer : IDisposable { RayRenderer(ID3D11Device d3d11); bool Supported; string Reason; RaySettings Settings; void Frame(ID3D11DeviceContext ctx, Camera cam, RaySceneInput input, int w, int h); int Samples; string Status; void Release(); }` — `Release()` освобождает всё D3D12, вызывается при выходе из Ray.
  - `class RaySettings { int Bounces = 6; float Radius = 1500; bool AutoExposure = true; float ExposureEV = 12; float LampScale; float EmissiveScale; float BudgetMs = 12; bool TrySet(string key, string value, out string error); }` — ключи `bounces` (2–16), `radius` (100–5000), `exposure` (`auto` или число EV), `lampscale`, `emissivescale` (> 0), `budget` (2–50); сохраняются в настройках как `RayBounces`, `RayRadius`, … (Settings.settings).
  - `RenderLookSettings.TrySet("mode","ray")` → `Mode == Ray`; ключи Ray делегируются `RaySettings`.
  - Пока сцены нет (Task 4–5), `Frame` заливает выход градиентом неба из `RayClearCS`-подобного шейдера — режим уже виден.
- [ ] **Step 1: Тесты:** `T_RayOutput`: D3D12 очищает `Target12` в (0.25, 0.5, 0.75, 1) → чтение `D3D11SRV` через D3D11 staging даёт (64, 128, 191, 255) ± 1; `Resize(8,4)` → новый размер, старые ресурсы освобождены (счётчик живых объектов `RayOutput.LiveResources` вернулся к 2). `T_Settings`: `mode=ray`, `bounces=1` → false, `exposure=auto`, `exposure=11.5`, `radius=99999` → false.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Запуск (порт 8766): `render_look {"mode":"ray"}` → окно показывает заглушку, нет рамок/гизмо, клик ничего не выбирает; `{"mode":"default"}` → «Обычный» как эталон (`shots.py`/`compare.py`). Review Focus 3: 10 переключений + ресайз — VRAM в строке состояния возвращается.
- [ ] **Step 4:** Коммит `feat(ray): Ray mode switch, D3D12 output in the window, view only`.

### Task 3: Чтение вершин GTA для лучей

**Files:**
- Create: `CodeWalker/Rendering/Ray/RayGeometry.cs`
- Test: `tests/RenderLook/T_RayGeometry.cs`

**Interfaces:**
- Consumes: `VertexDeclaration.GetComponentType/GetComponentOffset`, `VertexSemantics`, `VertexComponentType` (CodeWalker.Core).
- Produces:
  - `struct RayVertexLayout { uint Stride; int PosOffset, NormalOffset, UV0Offset, UV1Offset, Colour0Offset, Colour1Offset, TangentOffset; uint PosType, NormalType, UVType, TangentType; }` (−1 = нет компонента; типы = `VertexComponentType`), та же раскладка — `struct RayVertexLayout` в `RayCommon.hlsli` (16-байтные строки).
  - `static bool RayGeometry.TryGetLayout(VertexData vd, out RayVertexLayout l, out string why)` — false для неизвестных объявлений.
  - `static float[] RayGeometry.Positions(VertexData vd, RayVertexLayout l)` — float3 на вершину (Float3 и Half4 позиции).
  - `static bool RayGeometry.IsUsable(DrawableGeometry g)` — есть вершины и `ushort`-индексы, `IndicesCount % 3 == 0`, хотя бы один невырожденный треугольник.
  - HLSL: `RayLoadNormal/UV/Colour/Tangent(ByteAddressBuffer vb, RayVertexLayout l, uint index)`.
- [ ] **Step 1: Тесты:** для синтетического `VertexData` типа `PNCCTTTX` (GTAV1) с известными значениями: `TryGetLayout` даёт смещения как `VertexDeclaration`; `Positions` совпадает; GPU-тест `RayVertexTestCS` читает нормаль/UV/цвет/касательную 3 вершин из `ByteAddressBuffer` → совпадает с CPU-разбором (± 1e-3); `PCCH2H4` (half-позиции) → `Positions` верны; объявление с неизвестным типом → `TryGetLayout` false, `why` не пуст; `IsUsable` на геометрии без индексов / все треугольники вырождены → false (Review Focus 2).
- [ ] **Step 2:** FAIL → реализовать (`tools/build-shaders.sh Ray/RayVertexTestCS cs_6_6`) → PASS.
- [ ] **Step 3:** Коммит `feat(ray): read GTA vertex layouts for rays`.

### Task 4: BLAS/TLAS и попадание луча

**Files:**
- Create: `CodeWalker/Rendering/Ray/RayAccel.cs`, `CodeWalker.Shaders/Ray/RayHitTestCS.hlsl`
- Test: `tests/RenderLook/T_RayAccel.cs`

**Interfaces:**
- Consumes: `RayDevice`, `RayGeometry`.
- Produces:
  - `class RayBlasCache : IDisposable { RayBlas Get(DrawableGeometry g); void Touch(DrawableGeometry g); void Evict(Func<DrawableGeometry,bool> keep); long Bytes; }` — `RayBlas { ID3D12Resource Blas, VB, IB; uint GeometryIndex; bool Opaque; }`, ключ — `DrawableGeometry` (ссылка), `Opaque = false` для геометрий с альфа-вырезом (флаг задаёт вызывающий).
  - `struct RayInstance { Matrix3x4 World; uint GeometryIndex; uint MaterialIndex; uint Mask; bool Opaque; }`
  - `class RayTlas : IDisposable { void Build(ID3D12GraphicsCommandList4 cl, IReadOnlyList<RayInstance> inst, RayBlasCache blas); ID3D12Resource Resource; }`
  - `static Matrix3x4 RayAccel.EntityWorld(Matrix modelTransform, Vector3 scale, Quaternion orientation, Vector3 position)` = тот же мир, что `VSEntityVars` в `BasicVS.hlsli` (модель × масштаб × поворот + позиция).
- [ ] **Step 1: Тесты:** `EntityWorld` для известной модели/масштаба/поворота переводит точку так же, как CPU-копия формулы `BasicVS` (± 1e-4); GPU: один треугольник в двух экземплярах (сдвиг +10 по X, поворот 90°) — `RayHitTestCS` пускает 4 луча, попадания (`instance`, `primitive`, `t`, барицентры) совпадают с ожидаемыми; луч мимо → промах; не-opaque экземпляр с отказом в candidate-цикле → промах.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Коммит `feat(ray): BLAS cache, TLAS, ray hits`.

### Task 5: Снимок сцены вокруг камеры

**Files:**
- Modify: `CodeWalker/Rendering/Renderer.cs` — `RenderLodManager.CollectLeavesInRadius(Vector3 centre, float radius, List<YmapEntityDef> outLeaves)` (как `UpdateVisibility`, но вместо `EntityVisible` — пересечение AABB со сферой; те же LOD-правила и `ShowScriptedYmaps`, свои списки — не портит `VisibleLeaves`); извлечь из `TryGetRenderable` CPU-часть разрешения текстур в `Renderer.ResolveGeometryTextures(Renderable rndbl, …) → Texture[][]` и вызывать её и из старого пути (поведение «Обычного» то же — эталоны).
- Create: `CodeWalker/Rendering/Ray/RaySceneGatherer.cs`, `CodeWalker/Rendering/Ray/RayScene.cs`
- Test: `tests/RenderLook/T_RayScene.cs`

**Interfaces:**
- Consumes: `RenderLodManager`, `Renderer.TryGetRenderable`/`GetArchetypeRenderable` (подгрузка через `RenderableCache`, ruling: Ray держит модели живыми, «трогая» их каждый кадр, и поднимает лимиты кэша на время Ray; D3D12-копии строятся из CPU-данных — так соблюдается требование спеки «не выгружается и запрашивает невидимое»), `Space`/проект (те же переключатели, что у мира: интерьеры, пропсы, вода, скрытые сущности), `Renderable.Lights`, `RenderableLODLights`, `Water.WaterQuads`, батчи травы.
- Produces:
  - `class RaySceneInput { Vector3 Centre; float Radius; float TimeOfDay; string Weather; Vector3 SunDir, MoonDir; float MoonPhase; bool ShowInteriors, ShowProps, ShowWater; }` — собирает `Renderer` каждый кадр.
  - `class RayScene { List<RaySceneEntity> Entities; List<RayGrassInstance> Grass; List<RaySceneLight> Lights; List<RayWaterQuad> Water; float LoadProgress; bool Complete; int Version; }`; `RaySceneEntity { Renderable Rndbl; Matrix3x4 World; YmapEntityDef Entity; Texture[][] Textures; }`; `RaySceneLight { int Type; Vector3 Position, Direction, TangentX; Vector3 Colour; float Intensity, Falloff, FalloffExponent, InnerAngle, OuterAngle, CapsuleExtent; }`.
  - `struct RayGrassInstance { Vector3 Position; float Scale; Vector3 Normal; Vector3 Colour; RenderableGeometry Geom; }`; `struct RayWaterQuad { Vector2 Min, Max; float Z; int Type; }` (`Type` как `WaterQuad.Type`: 0 — квадрат, 1–4 — треугольники).
  - `class RaySceneGatherer { RayScene Gather(RaySceneInput input, Renderer r); long MemoryCeiling; string LimitMessage; }` — Version растёт, когда меняется состав или подгрузились новые модели.
  - Потолок памяти (спека): `RaySettings.MemoryMB` (по умолчанию половина свободной видеопамяти DXGI); если оценка (BLAS + вершины + текстуры) больше — дальние сущности (> R/3) берутся с LOD-уровня и без HD-текстур, если всё ещё больше — радиус уменьшается шагами по 20%; `LimitMessage` идёт в строку состояния.
  - Подгрузка: `LoadProgress` = доля сущностей в радиусе, чьи модели и текстуры загружены; `RayRenderer` начинает накопление при `Complete` или через 10 с (окно), «Снять кадр» ждёт `Complete`.
  - `static bool RaySceneGatherer.LightOnAt(uint timeFlags, float hour)` — бит `floor(hour)` (0–23); лампа без флагов часов (все нули) — всегда вкл.
  - `static Vector3 RaySceneGatherer.LightWorld(RenderableLight l, Matrix boneTransform, Quaternion entRot, Vector3 entScale, Vector3 entPos)` — с учётом масштаба сущности (спека).
  - `static RayGrassInstance RaySceneGatherer.GrassInstance(InstanceData d, Vector3 aabbMin, Vector3 aabbMax, Vector2 scaleRange)` — позиция/масштаб/нормаль как в `BasicShader.SetInstanceVars` + шейдере травы.
- [ ] **Step 1: Тесты:** `CollectLeavesInRadius` на синтетических ymap-сущностях: сущность за спиной камеры в радиусе — есть, за радиусом — нет, LOD-родитель/дети — по тем же правилам, что `UpdateVisibility` с фрустумом «всё видно»; `LightOnAt(0x00000F00, 9.5)` вкл, `(…, 13)` выкл, `(0, 3)` вкл (Review Focus 5); `LightWorld` с масштабом 2 удваивает смещение от центра сущности; `GrassInstance` декодирует квантованную позицию в AABB (0 → min, 65535 → max); оценка памяти выше потолка → дальние сущности переходят на LOD, затем радиус уменьшается, `LimitMessage` не пуст.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** «Обычный» = эталоны (рефакторинг `TryGetRenderable`), «Как в игре» визуально без изменений.
- [ ] **Step 4:** Коммит `feat(ray): scene snapshot around the camera, no frustum`.

### Task 6: Текстуры и материалы

**Files:**
- Create: `CodeWalker/Rendering/Ray/RayTextures.cs`, `CodeWalker/Rendering/Ray/RayMaterials.cs`, `CodeWalker.Shaders/Ray/RayMaterial.hlsli`, `CodeWalker.Shaders/Ray/RayTexTestCS.hlsl`
- Test: `tests/RenderLook/T_RayMaterials.cs`

**Interfaces:**
- Consumes: `TextureFormats.GetDXGIFormat`, `Texture.Data.FullData`, `RenderableGeometry` параметры (`specularIntensityMult`, `specularFalloffMult`, `bumpiness`, …), `ShaderFX.FileName`.
- Produces:
  - `class RayTextures : IDisposable { uint Get(Texture t); uint Grey, FlatNormal, Black; }` — индекс в bindless-куче; все мипы; нет данных → `Grey` (Review Focus 2).
  - `enum RayAlphaMode { Opaque, Cutout, Stochastic, Glass, Water }`
  - `struct RayMaterial { uint Diffuse, Diffuse2, Normal, Spec, Detail, TerrainLayer0..3, TintPalette; float Bumpiness, SpecIntensity, Roughness, Metallic, Emissive, AlphaCutoff; uint AlphaMode, Flags; }` (тот же layout в `RayMaterial.hlsli`).
  - `static RayMaterial RayMaterials.FromGeometry(DrawableGeometry g, ShaderFX s, Texture[] textures, RayTextures tex, float emissiveScale)` — правила спеки: `emissive*` → `Emissive = emissiveScale`; `trees*`, cutout-шейдеры → `Cutout` (0.5); `decal*`, `*_alpha` разметка → `Stochastic`; `glass*` → `Glass`; `water_*` → `Water`; `terrain_cb_*` → слои; `Roughness = Clamp(1 - log2(specularFalloffMult)/12, 0.05, 1)`; металл только `vehicle_paint*`; цвет вершин GTA не участвует.
  - HLSL: `RaySurface RayEvalMaterial(RayMaterial m, RayHitAttribs a)` → albedo (линейный), нормаль (с bump), roughness, metallic, emission, opacity.
- [ ] **Step 1: Тесты:** `FromGeometry` для `trees_normal_spec.sps` → `Cutout`, `glass_pv.sps` → `Glass`, `emissive.sps` → `Emissive = emissiveScale`, `terrain_cb_w_4lyr.sps` → 4 слоя, `specularFalloffMult` 100 vs 4000 → roughness монотонно убывает; GPU: `RayTexTestCS` читает тексель BC1 и A8R8G8B8-текстуры 8×8 → совпадает с CPU-декодом (± 2/255); текстура без данных → `Grey` без исключения.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Коммит `feat(ray): textures and GTA materials for rays`.

### Task 7: Физическое небо, солнце, луна, погода

**Files:**
- Create: `CodeWalker/Rendering/Ray/RaySky.cs`, `CodeWalker.Shaders/Ray/RaySky.hlsli`, `CodeWalker.Shaders/Ray/RaySkyCS.hlsl` (небо в широтно-долготную HDR-карту + таблица выборки по важности)
- Test: `tests/RenderLook/T_RaySky.cs`

**Interfaces:**
- Consumes: `RaySceneInput.SunDir/MoonDir/MoonPhase/Weather`, звёзды из skydome (`Renderer` уже грузит текстуру звёзд).
- Produces:
  - `static Vector3 RaySky.Radiance(Vector3 dir, Vector3 sunDir, float turbidity, float cloudiness)` — CPU-эталон модели (Hosek–Wilkie или аналог) × CIE overcast по `cloudiness`; в HLSL — та же функция.
  - `static float RaySky.Cloudiness(string weather)` — таблица: `EXTRASUNNY` 0, `CLEAR` 0.1, `CLOUDS` 0.5, `SMOG` 0.4, `FOGGY` 0.8, `OVERCAST` 0.9, `RAIN`/`THUNDER`/`CLEARING` 1, `SNOW`/`BLIZZARD`/`SNOWLIGHT`/`XMAS` 1, иначе 0.3.
  - `static Vector3 RaySky.SunIlluminance(Vector3 sunDir, float turbidity, float cloudiness)` — ~100 000 лк в зените ясным днём, 0 под горизонтом; `SunAngularRadius` = 0.00465 рад.
  - `static Vector3 RaySky.MoonIlluminance(Vector3 moonDir, float phase)` — солнце × 2.5e-6 × фазовая функция Луны.
  - `class RaySkyMap : IDisposable { void Update(RayDevice d, …); uint SkySRV, CdfSRV; }`
- [ ] **Step 1: Тесты:** яркость неба в зените растёт монотонно с высотой солнца (−5°…90°, шаг 5°); при солнце −10° яркость неба < 1% дневной; `SunIlluminance` зенит 90 000–120 000 лк, на 5° ниже горизонта 0; `cloudiness = 1` — небо симметрично по азимуту (± 5%); `MoonIlluminance` полная луна в зените ~0.1–0.3 лк; GPU-карта неба в 4 направлениях = CPU-эталон (± 1%).
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Коммит `feat(ray): physical sky, sun, moon, weather cloudiness`.

### Task 8: Ядро трассировки, накопление, экспозиция, тонемап

**Files:**
- Create: `CodeWalker.Shaders/Ray/RayTraceCS.hlsl`, `CodeWalker.Shaders/Ray/RayBrdf.hlsli`, `CodeWalker.Shaders/Ray/RayTonemapCS.hlsl`, `CodeWalker/Rendering/Ray/RayIntegrator.cs`
- Modify: `CodeWalker/Rendering/Ray/RayRenderer.cs` (снимок → TLAS/материалы/небо → проходы в бюджете → тонемап в `RayOutput`)
- Test: `tests/RenderLook/T_RayIntegrator.cs`

**Interfaces:**
- Consumes: Tasks 3–7.
- Produces:
  - `class RayIntegrator : IDisposable { void Reset(); int Samples; void Dispatch(ID3D12GraphicsCommandList4 cl, RayFrameConstants c, int passes); RayAccum Accum; }` — накопление `R32G32B32A32_Float` (rgb, число проходов).
  - `struct RayFrameConstants { Matrix CamToWorld; Vector3 CamPos; float TanHalfFov, Aspect; uint Width, Height, FrameIndex, MaxBounces; Vector3 SunDir, SunIlluminance; Vector3 MoonDir, MoonIlluminance; float SkyScale; uint LightCount; … }`
  - Трассировщик: путь с NEE (солнце/луна — конус, небо — по CDF карты), MIS с BSDF; GGX (Smith, Heitz VNDF) + Ламберт; русская рулетка после 3-го отскока; RNG — PCG по пикселю и номеру прохода.
  - `static float RayIntegrator.AutoExposureEV(float averageLuminance)` = log2(L·100/12.5) (EV100); `RayTonemapCS`: экспозиция → AgX (или ACES — ruling) → sRGB.
  - Бюджет: `RayRenderer` подбирает число проходов на кадр по времени GPU предыдущего (timestamp-запросы), ≥ 1, ≤ бюджета.
- [ ] **Step 1: Тесты (GPU):** furnace — белая ламбертова сфера (albedo 1) под равномерным небом 1, без солнца, 6 отскоков, 1024 прохода → средняя яркость сферы 1 ± 1%; GGX-печь (roughness 0.5, albedo 1) ≤ 1 + 1% и ≥ 0.9; горизонтальная белая площадка под солнцем 45° без неба → яркость = E·cos45/π ± 2%; `AutoExposureEV(1) == 3`, `AutoExposureEV(2) == 4` (± 1e-5).
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Запуск: даунтаун 12:00 и 19:00 в Ray — картинка дочищается за секунды, интерфейс отзывчив; скриншоты в `docs/superpowers/notes/2026-12-18-ray/`.
- [ ] **Step 4:** Коммит `feat(ray): path tracer, accumulation, exposure, tonemap`.

### Task 9: Лампы и светящиеся материалы

**Files:**
- Create: `CodeWalker/Rendering/Ray/RayLights.cs`, `CodeWalker.Shaders/Ray/RayLights.hlsli`
- Modify: `RayTraceCS.hlsl` (NEE по лампам + попадание в излучающие поверхности с MIS)
- Test: `tests/RenderLook/T_RayLights.cs`

**Interfaces:**
- Consumes: `RayScene.Lights`, `RayMaterial.Emissive`.
- Produces:
  - `struct RayGpuLight { Vector3 Position; float Radius; Vector3 Direction; float CosInner; Vector3 Intensity /*кандела*/; float CosOuter; Vector3 TangentX; float CapsuleHalf; float Falloff; uint Type; }` (layout = HLSL).
  - `static RayGpuLight RayLights.FromScene(RaySceneLight l, float lampScale)` — сила = цвет × интенсивность × `lampScale`; радиус лампы = max(0.05, 0.02·Falloff).
  - `static float RayLights.Attenuation(float d, float falloff)` = `1/max(d², r²) · (1 − (d/falloff)^4)²₊` (плавный обрез на `Falloff`).
  - Выбор: равномерная сетка ячеек (~32 м) со списками ламп, влияющих на ячейку (по `Falloff`), + RIS по 8 кандидатам с весом мощность·затухание; `RayLights.Build(...)` → буферы сетки.
- [ ] **Step 1: Тесты:** `Attenuation(0.0)` конечна, `(falloff)` = 0, монотонно; GPU: 200 случайных ламп вокруг площадки — средняя освещённость точки с RIS (4096 проходов) = перебор всех ламп ± 3% (Review Focus 5); лампа с `LightOnAt` выкл не попадает в буфер; прожектор вне конуса не светит.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Запуск: даунтаун 22:00 в Ray — пятна фонарей, отсветы, без «перебора» по времени; `lampscale`/`emissivescale` по умолчанию подобрать по кадру (записать в ledger как ruling).
- [ ] **Step 4:** Коммит `feat(ray): lamps and emissive materials at night`.

### Task 10: Листва, декали, стекло, вода

**Files:**
- Modify: `RayTraceCS.hlsl`, `RayMaterial.hlsli` (candidate-цикл `RayQuery` для `Cutout`/`Stochastic`, диэлектрик для `Glass`/`Water`), `RayScene`/`RayAccel` (вода: квадраты `WaterQuads` как геометрия с материалом `Water`)
- Test: `tests/RenderLook/T_RayAlpha.cs`

**Interfaces:**
- Produces: `static float RayMaterials.FresnelDielectric(float cosI, float eta)`; HLSL — то же; стекло тонкое (без преломления смещения), вода — с преломлением, поглощением `exp(-σ·d)` (σ по каналам, ruling) и нормалью из `waterbump`.
- [ ] **Step 1: Тесты (GPU):** квадрат с текстурой «шахматка альфы» (0/1) в режиме `Cutout` — лучи в прозрачные клетки проходят, в непрозрачные попадают; `Stochastic` с альфой 0.3 — доля попаданий 0.3 ± 0.02 на 10 000 лучей; тонкое стекло при нормальном падении пропускает `(1−F)²/(1−F²)` ± 1% (F = 0.04); `FresnelDielectric(1, 1.33)` = 0.02.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Запуск: парк с деревьями, витрины даунтауна, Веспуччи-каналы — листва без «чёрных листов», стекло и вода отражают.
- [ ] **Step 4:** Коммит `feat(ray): foliage cutout, decals, glass, water`.

### Task 13: «Вау»: блики, свечение, солнечные лучи (запрос пользователя по ходу работы; выполняется после Task 10, до Task 11)

**Files:**
- Create: `CodeWalker.Shaders/Ray/RayBloomCS.hlsl` (+ `Shaders/RayBloomCS.cso`), `tests/RenderLook/T_RayWow.cs`
- Modify: `RayTraceCS.hlsl` (объёмный свет), `RayTonemapCS.hlsl` (свечение до тонемапа), `RayIntegrator.cs`, `RaySettings`, `RayMaterials.cs`

**Interfaces:**
- Produces: `RaySettings.Bloom` (0..1, по умолчанию 0.15), `RaySettings.Haze` (плотность дымки 1/м, по умолчанию по погоде: `RaySky.HazeDensity(weather)`), `RaySettings.LensFlare` (выкл.)

- [ ] **Step 1: Тесты:** `RayHazeOff` — при Haze = 0 кадр совпадает с кадром без объёма (±0.5%); `RayHazeEnergy` — однородная среда без поверхностей: внутрирассеянный свет солнца на отрезке L равен E·σs·p(θ)·(1−e^{−σt L})/σt (±3%); `RayBloomEnergy` — свечение сохраняет сумму яркости кадра (±1%) и не трогает кадр при Bloom = 0.
- [ ] **Step 2:** Дымка: однократное рассеяние вдоль первичного луча (дистанционная выборка, видимость солнца лучом тени, фаза Хеньи — Гринштейна g = 0.76) — лучи сквозь кроны и между небоскрёбами.
- [ ] **Step 3:** Свечение: пирамида уменьшения (13 выборок) / увеличения (тент 3×3) по HDR-накоплению, смешивание с весом Bloom до экспозиции; блик от солнечного диска — тем же путём.
- [ ] **Step 4:** Блеск материалов: шероховатость из `SpecFalloff`/спек-карты без нижнего зажима 0.5 для гладких (стекло фасадов, мокрый асфальт при RAIN/THUNDER: шероховатость × 0.35, Specular × 1.5).
- [ ] **Step 5:** Запуск: даунтаун 19:00 и CLEAR 8:00 — снимки в `docs/superpowers/notes/2026-12-18-ray/`; коммит `feat(ray): haze shafts, bloom, glossier materials`.

### Task 11: «Графика» для Ray, строка состояния, «Снять кадр», MCP

**Files:**
- Modify: `CodeWalker/Rendering/RenderLook/GraphicsForm.cs` (раздел «Ray», виден в Ray), `CodeWalker/WorldForm.RenderLook.cs` (пункт «Снять кадр…», MCP `ray_capture`, ключи Ray в `render_look`), `CodeWalker/Properties/Settings.settings` + `Settings.Designer.cs` (`Ray*`)
- Create: `CodeWalker/Rendering/Ray/RayCapture.cs`, `CodeWalker/Rendering/Ray/ExrWriter.cs`, `CodeWalker/Rendering/Ray/RayCaptureForm.cs`
- Test: `tests/RenderLook/T_RayCapture.cs`

**Interfaces:**
- Produces:
  - `class RayCaptureRequest { int Width, Height, Samples; string Folder; string BaseName; }`; `Task<RayCaptureResult> RayRenderer.Capture(RayCaptureRequest r, IProgress<float> p, CancellationToken ct)` → `{ string PngPath, ExrPath; int Samples; TimeSpan Time; }` — снимок сцены, камеры, времени и погоды фиксируется при старте (Review Focus 4); ждёт `RayScene.Complete`; рендерит в свой `RayIntegrator` тайлами/долями проходов так, чтобы одна отправка ≤ 0.5 с (Review Focus 1); окно продолжает показываться.
  - `static void ExrWriter.Write(string path, int w, int h, float[] rgb)` — OpenEXR scanline, half RGB, без сжатия (или ZIP — ruling).
  - MCP `ray_capture {"width","height","samples","folder"}` → `{png, exr, samples, seconds}`; `render_look` без аргументов в Ray возвращает `raySamples`, `rayStatus`.
  - Строка состояния: `Ray: <N> проходов, <M> Млуч/с` / `Ray: подгрузка <p>%`.
- [ ] **Step 1: Тесты:** `ExrWriter` 4×2 → файл с заголовком `v/1\x01` (magic 20000630), каналы B,G,R half, значения читаются обратно своим мини-читателем ± половинная точность; `Capture` 64×64 × 64 прохода (на GPU с DXR) → оба файла существуют, PNG 64×64; изменение `RaySceneInput.TimeOfDay` во время `Capture` не меняет результат (сравнить с захватом без изменения ± шум: средняя яркость ± 2%); `Capture` 1024×1024 с `BudgetMs` 50 — максимальное время одной отправки < 0.5 с (по timestamp).
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Запуск: «Снять кадр…» 4K × 1024 в даунтауне ночью → файлы открываются, интерфейс отзывчив, отмена работает; MCP `ray_capture` 2K × 256.
- [ ] **Step 4:** Коммит `feat(ray): Graphics settings, status, capture to PNG and EXR, MCP`.

### Task 12: Итоговая проверка

- [ ] **Step 1:** Все тесты 0 FAIL; `tools/build-apps.sh` — 7 × «errors 0».
- [ ] **Step 2:** «Обычный» против эталонов (`shots.py` + `compare.py`) — OK; «Как в игре» — визуально как до проекта (кадр даунтауна 12:00 против `docs/superpowers/notes/2026-12-17-game-look/cw_downtown_extrasunny_12.png`).
- [ ] **Step 3:** Review Focus 3: 10 переключений Ray ↔ «Обычный» + ресайз — VRAM возвращается; `RayDevice.Create(forceUnsupported: true)` через настройку → пункт неактивен с подсказкой.
- [ ] **Step 4:** Кадры Ray в `docs/superpowers/notes/2026-12-18-ray/`: даунтаун 12:00, закат 19:30, ночь 22:00; интерьер полицейского участка (441, −982, 31.5); Агропром хозяина с его ресурсом; заметки `docs/superpowers/notes/2026-12-18-ray.md` (время до чистого кадра, лучей/с, известные отличия).
- [ ] **Step 5:** Коммит `docs: Ray mode checks and frames`.
