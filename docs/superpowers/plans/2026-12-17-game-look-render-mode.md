# Режим рендера «Как в игре» — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** переключатель режимов рендера (Обычный / Как в игре), в «Как в игре» цвет и свет считаются по таймциклу и формулам GTA V, с погодой и модификаторами из ресурса карты.

**Architecture:** данные (ресурс, оверрайды погоды, модификатор, параметры постобработки) считаются на CPU в чистых классах с тестами; шейдеры «Как в игре» — отдельные файлы или ветки по флагу в cbuffer, так что «Обычный» идёт по старому пути. UI и MCP — тонкие обёртки над состоянием `RenderLookSettings`.

**Tech Stack:** C# / .NET 8 WinForms, Vortice.Direct3D11 3.9, HLSL SM 4.0/4.1 (`fxc` из Windows SDK 10.0.26100), тесты — консольный проект `tests/RenderLook` (`dotnet run`).

**Spec:** `docs/superpowers/specs/2026-12-17-game-look-render-mode-design.md`

## Global Constraints

- Рабочая копия: `H:/modding/CodeWalker-net8`, ветка `net8`. Сборка: `dotnet build CodeWalker/CodeWalker.csproj -c Release -v q -nologo` → «Ошибок: 0».
- «Обычный» = нынешняя картинка бит в бит (проверка — Task 11 против эталонов из Task 1).
- Новые шейдеры: HLSL в `CodeWalker.Shaders/`, `.cso` в `Shaders/` (коммитятся), компиляция — `tools/build-shaders.sh` (Task 1). Модель: ps/vs/cs `4_0`, `_MS`-варианты `4_1` (как в `CodeWalker.Shaders.vcxproj`).
- Код игры из `H:/modding/gta-shaders` не копируется: формулы восстанавливаются, шейдеры пишутся заново.
- Незакоммиченные файлы хозяина в worktree (`WorldForm.cs`, `WorldForm.Mcp.cs`, `WorldForm.GtaMap.cs`, `Project/ProjectForm.cs`, `Project/ProjectFile.cs`, `Project/Panels/ProblemsPanel.cs`, `Project/Panels/ProjectExplorerPanel.cs`, `World/SettingsForm.cs`, `Particles/*`, `CodeWalker.Core/World/Space.cs`, `Minimap/`): новый код — в новых файлах; в эти файлы — только одна-две строки подключения. При коммите такой файл стейджится как «HEAD-версия + только мои строки» (`git hash-object -w` + `git update-index --cacheinfo`, как в `6d4a705`), сам файл на диске не трогается.
- Без `git stash`, без `git push`, без запуска тестового сервера. Коммиты заканчиваются строкой `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Эталон сверки: чистая игра `D:\Games\GTAV`, максимальные настройки. Значения по умолчанию в «Графика»: PostFX = Ultra, AO = High, яркость = значение игры по умолчанию.
- Ресурс хозяина для ручной проверки: `C:/Users/Yaroslav/Desktop/work/apps/modules/streams/map/stalker-new/stalker-graphics` (Агропром: `stalker_default` + OVERCAST, ящик x −1414…−616, y −1421…−626, z 650…1100).

## Review Focus

1. Путь к ресурсу указан, но папка удалена / нет `stream.toml` / toml с ошибкой → погода остаётся ванильной, в строке состояния понятное сообщение, без исключения (тест в Task 2).
2. Модификатор из настроек больше не существует (переименован в xml) → выбор сбрасывается на «нет», без падения при запуске (тест в Task 3).
3. Ключа нет ни в погоде, ни в модификаторе (`postfx_*` у старых/кастомных `w_*.xml`) → берётся значение ванильного EXTRASUNNY того же часа, а не 0 (иначе чёрный кадр при экспозиции 0) (тест в Task 2).
4. Переключение режима «на лету» и смена размера окна в «Как в игре» → новые текстуры (SSAO) пересоздаются, нет утечек и чёрных кадров (проверка в Task 11: 10 переключений + ресайз, VRAM в строке состояния не растёт).
5. «Как в игре» при выключенных в настройках Deferred или HDR → режим включает их сам на время работы и возвращает значения пользователя при выходе (тест в Task 3).

---

### Task 1: Тестовый проект, скрипт шейдеров, эталоны «Обычного»

**Files:**
- Create: `tests/RenderLook/RenderLook.Tests.csproj` (net8.0-windows, OutputType Exe, `ProjectReference` на `../../CodeWalker/CodeWalker.csproj` и `../../CodeWalker.Core/CodeWalker.Core.csproj`, `UseWindowsForms` true)
- Create: `tests/RenderLook/Program.cs` — раннер: `static void Check(string name, bool ok, string info = "")`, `Main(args)` запускает тесты, чьё имя содержит `args[0]` (или все), код выхода = число FAIL.
- Create: `tools/build-shaders.sh` — `build-shaders.sh Name [profile]`: `fxc /nologo /T <profile|ps_4_0> /E main /Fo Shaders/<Name>.cso CodeWalker.Shaders/<Name>.hlsl`, печатает ошибки, код выхода fxc.
- Create: `tests/RenderLook/baseline/` — PNG-эталоны «Обычного» (коммитятся).

**Interfaces:**
- Produces: `Check(...)`; тесты добавляются как `static void T_<Name>()` в файлах `tests/RenderLook/T_*.cs` и регистрируются в `Program.Tests` (словарь имя → Action).

- [ ] **Step 1:** Создать проект и раннер с одним тестом `T_Harness` (`Check("harness", true)`).
- [ ] **Step 2:** `dotnet run --project tests/RenderLook -- Harness` → `PASS harness`, код 0.
- [ ] **Step 3:** Создать `tools/build-shaders.sh`; проверить на существующем: `tools/build-shaders.sh PPFinalPassPS` → `.cso` собран без ошибок; затем `git checkout -- Shaders/PPFinalPassPS.cso` (эталонный бинарник не меняем).
- [ ] **Step 4:** Снять эталоны «Обычного» **до любых правок рендера**: собрать, запустить `CodeWalker.exe`, через MCP (`set_camera`, время 12:00 и 21:00, погода EXTRASUNNY, `screenshot mode=view max_width=984 wait_ms=20000`) три точки: даунтаун (−150, −800, 40; дист. 120; курс 20; наклон −20), Веспуччи (−1600, −1150, 10; 150; 250; −8), Агропром (−1000, −1000, 860; 200; 45; −20). Сохранить как `baseline/<точка>_<час>.png`. Свой процесс закрыть `taskkill //PID <pid>` без `/F`.
- [ ] **Step 5:** Коммит: `tests: render look test harness, shader build script, baseline shots`.

### Task 2: Ресурс погоды, оверрайды `w_*.xml`, модификаторы (Core)

**Files:**
- Create: `CodeWalker.Core/World/WeatherResource.cs`
- Modify: `CodeWalker.Core/World/Weather.cs` (`Weather`, `WeatherType.Init`)
- Modify: `CodeWalker.Core/World/TimecycleMods.cs` (`LoadXml` → `public`, новый `LoadFile`)
- Test: `tests/RenderLook/T_Weather.cs`

**Interfaces:**
- Produces:
  - `class WeatherResource { string Folder; Dictionary<string,string> TimecycleOverrides /* ключ: имя файла в верхнем регистре, напр. "W_OVERCAST.XML" → абсолютный путь */; List<string> TimecycleModFiles; string Error; static WeatherResource Load(string folder) }` — читает `stream.toml`: секцию `[overrides]` (только ключи, начинающиеся с `COMMON:/DATA/TIMECYCLE/`) и `[meta]` (значение `TIMECYCLEMOD_FILE`). Ключи и значения в одинарных или двойных кавычках, `#`-комментарии. При ошибке — пустые коллекции и `Error`, без исключения.
  - `static XmlDocument WeatherType.LoadTimecycleXml(string timeCycleFilename, WeatherResource res, Func<string, XmlDocument> rpfLoader)` — если имя файла (`Path.GetFileName`, верхний регистр) есть в `res.TimecycleOverrides` и файл существует — читает с диска, иначе нынешняя логика через `rpfLoader`.
  - `Weather.Resource` (`WeatherResource`, ставится до `Init`), `WeatherType.Init(GameFileCache, XmlNode, WeatherResource)`.
  - `TimecycleMods.LoadFile(string path)` — модификаторы ресурса; при совпадении `nameHash` заменяют ванильные.
  - `Weather.ActiveModifier` (`TimecycleMod`, null = нет), `Weather.ModifierStrength` (float, 1.0).
  - `static float Weather.ApplyModifier(float weatherValue, TimecycleMod mod, string key, float strength)` = `lerp(weatherValue, mod.Dict[key].value1, strength)`, если ключ есть; иначе `weatherValue`. Второе число (`value2`) не используется — комментарий в коде.
  - `float Weather.GetLookValue(string key)` — `GetDynamicValue(key)` с модификатором; если ключа нет в текущей погоде — то же из `WeatherTypes["EXTRASUNNY"]` того же региона и часа (Review Focus 3).
  - `Vector3 Weather.GetLookRGB(string r, string g, string b)` — то же покомпонентно.

- [ ] **Step 1: Тесты** (`T_Weather.cs`), временная папка с `stream.toml`:
  - `T_ResourceParse`: toml с `'COMMON:/DATA/TIMECYCLE/W_OVERCAST.XML' = 'data/weather/w_overcast.xml'`, строкой `"commoncrc:/data/clouds.xml" = 'data/clouds.xml'` и `[meta] 'data/mods.xml' = 'TIMECYCLEMOD_FILE'` → `TimecycleOverrides.Count == 1`, ключ `"W_OVERCAST.XML"`, путь абсолютный и оканчивается на `data\weather\w_overcast.xml`; `TimecycleModFiles` = 1 путь; `Error == null`.
  - `T_ResourceMissing`: `Load("Z:/nope")` → `Error != null`, коллекции пусты, исключения нет.
  - `T_ResourceRealFolder` (пропуск, если папки нет): путь ресурса хозяина → 7 оверрайдов, 1 файл модификаторов.
  - `T_OverrideUsed`: `LoadTimecycleXml("common:/data/timecycle/w_overcast.xml", res, fake)` возвращает документ с диска (корень `timecycle_keyframe_data`), `fake` не вызван; для `w_extrasunny.xml` вызван `fake`.
  - `T_ModifierApply`: мод `postfx_exposure = (-0.9, 0)` → `ApplyModifier(0.3f, mod, "postfx_exposure", 1) == -0.9f`; strength 0.5 → `-0.3f`; ключа нет → `0.3f`; `mod == null` → `0.3f`.
- [ ] **Step 2:** `dotnet run --project tests/RenderLook -- Resource` и `-- Modifier`, `-- Override` → FAIL (нет типов).
- [ ] **Step 3:** Реализовать интерфейсы выше. `WorldForm` пока не трогать.
- [ ] **Step 4:** Тесты → PASS; сборка «Ошибок: 0».
- [ ] **Step 5:** Коммит `feat(weather): weather resource overrides and timecycle modifiers`.

### Task 3: Состояние режима, настройки, переключатель, «Графика», выбор ресурса и модификатора

**Files:**
- Create: `CodeWalker/Rendering/RenderLook/RenderLookSettings.cs`
- Create: `CodeWalker/WorldForm.RenderLook.cs` (partial `WorldForm`: кнопка на панели, окно «Графика», путь к ресурсу, список модификаторов)
- Create: `CodeWalker/Rendering/RenderLook/GraphicsForm.cs` (окно «Графика», без дизайнера, контролы в коде)
- Modify: `CodeWalker/Properties/Settings.settings` + `Settings.Designer.cs` — `RenderLookMode` (string, "Default"), `LookPostFx` (string, "Ultra"), `LookAo` (string, "High"), `LookBrightness` (float, значение по умолчанию из Task 5), `LookShadowSoftness` (float, 1.0), `WeatherResourceFolder` (string, ""), `TimecycleModifier` (string, "")
- Modify: `CodeWalker/WorldForm.ToolBar.cs` — `order.Add(BuildRenderLookButton());` перед `order.Add(ToolbarCameraModeButton);`
- Modify (хук, файл хозяина): `CodeWalker/WorldForm.cs` — в загрузке погоды (около `weather.Init(gameFileCache, UpdateStatus, timecycle)`, строка ~4316) перед вызовом одна строка `ApplyWeatherResourceSetting();`
- Test: `tests/RenderLook/T_Settings.cs`

**Interfaces:**
- Produces:
  - `enum RenderLookMode { Default, Game }` (новые режимы — новые значения в конце).
  - `enum PostFxQuality { Normal, High, VeryHigh, Ultra }`, `enum AoQuality { Off, Normal, High }`.
  - `class RenderLookSettings { RenderLookMode Mode; PostFxQuality PostFx; AoQuality Ao; float Brightness; float ShadowSoftness; string ResourceFolder; string Modifier; event Action Changed; bool TrySet(string key, string value, out string error); Dictionary<string,object> ToDictionary(); static RenderLookSettings FromSettings(); void Save(); }` — ключи `TrySet`: `mode` (`default|game`), `postfx`, `ao`, `brightness` (0…1), `shadowsoftness` (0…3), `modifier` (имя или пусто), `resource` (путь или пусто).
  - `bool RenderLookSettings.ForcesDeferredHdr` = `Mode == Game`.
  - `void WorldForm.ApplyWeatherResourceSetting()` — `weather.Resource = WeatherResource.Load(folder)` (пусто → null), ошибку в строку состояния.
  - `void WorldForm.SetRenderLook(RenderLookMode mode)` — включает/выключает Deferred и HDR в `Renderer.shaders` по Review Focus 5, сохраняет пользовательские значения в полях и возвращает их при выходе из `Game`.
  - Регион таймцикла: уже есть `WeatherRegionComboBox` (GLOBAL/URBAN, сохраняется в `Settings.Region`) — новый не делать.
  - Список модификаторов: `ComboBox` рядом с `WeatherRegionComboBox` на вкладке освещения, создаётся в коде в `WorldForm.RenderLook.cs` (позиция — под регионом), элементы: «(нет)» + имена из `weather.TimecycleMods.Dict` по алфавиту; выбор → `weather.ActiveModifier`.
  - Кнопка на панели: `ToolStripDropDownButton`, `Alignment = Right`, текст = название режима («Обычный» / «Как в игре»), иконка `"eye"`; пункты: два режима (галочка у текущего), разделитель, «Графика…», «Папка погоды…» (FolderBrowserDialog).
- [ ] **Step 1: Тесты** `T_Settings.cs`: `TrySet("mode","game")` → `Mode == Game`; `TrySet("mode","rtx")` → false + текст ошибки; `TrySet("brightness","1.5")` → false; `TrySet("postfx","veryhigh")` → `VeryHigh`; `Changed` вызывается один раз на изменение и не вызывается на то же значение; модификатор, которого нет в списке (`ValidateModifier(IEnumerable<string> known)`) → `Modifier == ""` (Review Focus 2).
- [ ] **Step 2:** `dotnet run --project tests/RenderLook -- Settings` → FAIL.
- [ ] **Step 3:** Реализовать `RenderLookSettings`, настройки, кнопку, окно «Графика» (комбо PostFX и AO, ползунки яркости и мягкости теней, «Сбросить на максимум»), список модификаторов, хук. Рендер пока не меняется.
- [ ] **Step 4:** Тесты PASS, сборка OK. Запуск: кнопка есть справа рядом с «Perspective», выбор переживает перезапуск, «Папка погоды…» на ресурс хозяина → в списке модификаторов появились `stalker_*`; строка состояния без ошибок.
- [ ] **Step 5:** Коммит (WorldForm.cs — только строка хука, способом из Global Constraints) `feat(ui): render look switch, Graphics window, weather resource and modifier pickers`.

### Task 4: MCP

**Files:**
- Modify: `CodeWalker/WorldForm.RenderLook.cs` — `void RegisterRenderLookMcp(McpServer mcp)`
- Modify (хук, файл хозяина): `CodeWalker/WorldForm.Mcp.cs` — одна строка `RegisterRenderLookMcp(mcp);` рядом с `mcp.AddTool("render_mode", …)`

**Interfaces:**
- Consumes: `RenderLookSettings.TrySet/ToDictionary`.
- Produces: MCP-инструмент `render_look` (аргументы — любые ключи `TrySet` + `weather`, `region`, `hour`; без аргументов — текущее состояние: словарь `ToDictionary()` + активный модификатор + погода + регион).
- [ ] **Step 1:** Реализовать (по образцу `McpRenderMode` в `WorldForm.Mcp.cs`), изменения — через UI-поток так же, как соседние инструменты.
- [ ] **Step 2:** Проверка на запущенном CodeWalker: `render_look {"mode":"game","modifier":"stalker_default","weather":"OVERCAST"}` → в ответе те же значения, на панели «Как в игре»; `render_look {"mode":"x"}` → ошибка с текстом.
- [ ] **Step 3:** Коммит `feat(mcp): render_look tool`.

### Task 5: Параметры постобработки игры на CPU

Прежде чем писать код: прочитать `H:/modding/gta-shaders/common/win32_40_final/postfx.fxc_VS_PassthroughComposite.hlsl` (откуда берётся экспозиция `v1.z` и что в `v1.w`), `postfx.fxc_PS_Composite.hlsl`, `…ExtraFX.hlsl`, `…Noise*.hlsl`, `…HighDOF*.hlsl`; выписать в шапку `GameLookParams.cs` комментарием: какие cbuffer-поля читает каждый вариант и какие варианты соответствуют PostFX Normal / High / Very High / Ultra (по наличию эффектов в asm). Яркость игры: найти, как ползунок попадает в `Gamma`. Если не находится — `LookBrightness` по умолчанию 0.5, `Gamma = 1/2.2` при 0.5, показатель меняется линейно от 1/2.6 (0) до 1/1.8 (1); пометить в коде как приближение.

**Files:**
- Create: `CodeWalker/Rendering/RenderLook/GameLookParams.cs`
- Test: `tests/RenderLook/T_GameLookParams.cs`

**Interfaces:**
- Consumes: `Weather.GetLookValue/GetLookRGB`, `RenderLookSettings`.
- Produces:
  - `struct GameLookPSVars` (16-байтное выравнивание, порядок полей = cbuffer `GameLookVars` в Task 6): `Vector4 Filmic0, Filmic1, BloomParams, VignettingParams, VignettingColor, ColorCorrectHighLum, ColorShiftLowLum, GradTop, GradMiddle, GradBottom, GradMidpoints /*x top-mid, y mid, z mid-bottom*/, NoiseParams /*x amount, y size, z time*/, Misc /*x Desaturate, y Gamma, z ExposureEV, w Flags: 1 vignette, 2 grad, 4 noise*/, ExposureParams /*x min EV, y max EV*/`.
  - `static float GameLookParams.Hable(float x, float A, float B, float C, float D, float E, float F)` = `(x(Ax+CB)+DE)/(x(Ax+B)+DF) − E/F`.
  - `static GameLookPSVars GameLookParams.Compute(Func<string,float> tc, RenderLookSettings s, float currentExposureEV)` — `tc` = `weather.GetLookValue`. Filmic: тёмный набор `postfx_tonemap_filmic_{a..f,w}`, светлый `…_bright`, смешение `t = saturate((ev − exposure_dark)/(exposure_bright − exposure_dark))` (приближение, комментарий); `Filmic0 = (A, B, 1/Hable(W), 0)`, `Filmic1 = (C·B, D·E, D·F, E/F)`. Остальные поля — по ключам из спеки, раздел «Параметры финала».
- [ ] **Step 1: Тесты:** `Hable(0, …) == 0` при E=0; при ванильных значениях EXTRASUNNY 12:00 (вписать числа из `w_extrasunny.xml` ванили, регион GLOBAL) `Filmic1.w == E/F` и `Filmic0.z * Hable(W) == 1` (±1e-5); `Compute` с `tc`, где `postfx_desaturation = 0.62` → `Misc.x == 0.62f`; `PostFx = Normal` → флаги виньетки/градиента/шума сняты согласно найденной таблице вариантов.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Коммит `feat(look): game postfx parameters from the timecycle`.

### Task 6: Финальный проход игры (шейдер) + проверка на GPU

**Files:**
- Create: `CodeWalker.Shaders/GameLookFinalPS.hlsl` → `Shaders/GameLookFinalPS.cso`
- Create: `CodeWalker/Rendering/RenderLook/GameLookReference.cs` — C#-копия формулы пикселя (для теста)
- Modify: `CodeWalker/Rendering/Shaders/PostProcessor.cs` — `public GameLookPSVars? GameLook` (null = «Обычный»); в `FinalPass` при `GameLook != null` — `GameLookFinalPS`, cbuffer b1 `GameLookVars`, ресурсы как у `PPFinalPassPS` (t0 сцена, t1 яркость, t2 bloom); bloom-фильтр с порогом `postfx_bright_pass_thresh(_width)` — только в этом режиме.
- Test: `tests/RenderLook/T_GpuComposite.cs`

**Interfaces:**
- Consumes: `GameLookPSVars` (Task 5).
- Produces: `PostProcessor.GameLook`; `static Vector3 GameLookReference.Pixel(Vector3 hdr, Vector3 bloom, Vector2 uv, float exposure, GameLookPSVars v)`.
- Порядок в пикселе (из asm `PS_Composite`, см. спеку): экспозиция → +bloom·BloomParams.y·0.25 → виньетка → Hable·Filmic0.z → насыщенность (`lum` с весами 0.2125/0.7154/0.0721) → цветокоррекция теней/светов → градиент/шум (по флагам) → `pow(c, Gamma)` → `min(c,1)`.
- [ ] **Step 1: Тест** `T_GpuComposite`: создать устройство `D3D11CreateDevice` (Hardware, при ошибке — WARP), текстура 4×1 R32G32B32A32_Float со значениями `(0.02,0.02,0.02)`, `(0.18,0.18,0.18)`, `(1,0.5,0.25)`, `(8,8,8)`, bloom = 0, яркость = 1, параметры — `Compute` с ванильными значениями EXTRASUNNY 12:00; прогнать `GameLookFinalPS` через полноэкранный треугольник, прочитать через staging; для каждого пикселя `|gpu − GameLookReference.Pixel| < 1/255`.
- [ ] **Step 2:** FAIL → написать шейдер и `GameLookReference` → `tools/build-shaders.sh GameLookFinalPS` → PASS.
- [ ] **Step 3:** Подключить в `PostProcessor`/`ShaderManager.RenderFinalPass`: каждый кадр в режиме Game `HDR.GameLook = GameLookParams.Compute(weather.GetLookValue, settings, ev)`, иначе `null`. Экспозиция: `ev` = адаптированная яркость по существующему `LumBlendResult` в EV + `postfx_exposure`, ограничена `[postfx_exposure_min, postfx_exposure_max]` — формулу сверить с `VS_PassthroughComposite`; если игра считает иначе — по игре.
- [ ] **Step 4:** Запуск, MCP: «Как в игре», EXTRASUNNY 12:00 в даунтауне — картинка без чёрного/белого кадра; «Обычный» — совпадает с эталоном Task 1.
- [ ] **Step 5:** Коммит `feat(look): game composite pass`.

### Task 7: Базовый свет по игре

Сначала: прочитать ambient-часть `deferred_lighting.fxc_PS_DirectionalLight*` (или как называются варианты направленного света в `gta-shaders`) и `sky_system`/`skyhat`; выписать в шапку `GameLookLighting.cs`, как игра складывает солнце, естественный/направленный/искусственный окружающий и где берётся `sky_hdr`. Признак интерьера: проверить, свободен ли `Irradiance.a` в `BasicPS_Deferred.hlsl` (`output.Irradiance = float4(input.Colour0.rg, emiss, a.w)` — сейчас там альфа); если занят — завести бит в `Specular.a` или отдельный флаг в G-buffer, выбрав то, что не меняет «Обычный».

**Files:**
- Create: `CodeWalker/Rendering/RenderLook/GameLookLighting.cs`
- Modify: `CodeWalker/Rendering/Renderer.cs` — в начале `UpdateGlobalLights`: если режим Game → `globalLights.Params = GameLookLighting.Compute(weather, timecycle, ...)`, `return` (старый код не трогается).
- Modify: `CodeWalker.Shaders/Common.hlsli` / `Shadowmap.hlsli` (`GlobalLighting`), `LightPS.hlsli`, `DirLightPS.hlsl`, `DirLightPS_MS.hlsl` — ветка по новому полю `uint LookMode` в `PSLightVars` (в конце cbuffer; C#-структура в `DeferredScene.cs` расширяется так же); при `LookMode == 0` код и результат прежние.
- Modify: G-buffer-шейдеры `BasicPS_Deferred.hlsl`, `TerrainPS_Deferred.hlsl` — признак интерьера (только если `LookMode`).
- Modify: `CodeWalker.Shaders/Shadowmap.hlsli` — при `LookMode == 1` радиус фильтра теней × `dir_shadow_softness` (таймцикл) × `LookShadowSoftness` (окно «Графика»); если у `ShadowAmount` нет радиуса фильтра — добавить его параметром, при `LookMode == 0` значение прежнее.
- Test: `tests/RenderLook/T_GameLookLighting.cs`

**Interfaces:**
- Produces: `static ShaderGlobalLightParams GameLookLighting.Compute(Weather w, Timecycle tc, bool interiorAware)`; поле `ShaderManager.LookMode` (uint, 0/1), которое `DeferredScene.RenderLights` пишет в `PSLightVars`.
- [ ] **Step 1: Тесты:** при `light_dir_mult = 0` солнце `LightDirColour.rgb == 0`; `LightArtificialAmbUp` берётся из `_ext_` для наружного и из `_int_` для интерьерного набора (`Compute` возвращает оба набора: расширить структуру или вернуть пару — решение исполнителя, тест на оба); направленный окружающий входит один раз (сумма вкладов = формула из шапки).
- [ ] **Step 2:** FAIL → реализовать → PASS; пересобрать изменённые шейдеры скриптом (`_MS` — `ps_4_1`).
- [ ] **Step 3:** Сравнить «Обычный» с эталонами Task 1 (MCP, те же точки) — совпадает.
- [ ] **Step 4:** Коммит `feat(look): game base lighting`.

### Task 8: Туман

Сначала: найти в дизассемблере, где игра применяет `fog_*` к геометрии (поиск `fog` в именах cbuffer-полей по `deferred_lighting.fxc_*` и `postfx.fxc_*`), выписать формулу в шапку шейдера.

**Files:**
- Modify: `CodeWalker.Shaders/DirLightPS.hlsl`, `DirLightPS_MS.hlsl`, `LightPS.hlsli` — туман при `LookMode == 1` после освещения (небо не трогается: `depth == 0` уже отбрасывается).
- Modify: `CodeWalker/Rendering/RenderLook/GameLookParams.cs` — `struct GameLookFogVars` + `ComputeFog(Func<string,float> tc, Vector3 sunDir)`; cbuffer `GameLookFogVars` b3 в `DeferredScene`.
- Test: `tests/RenderLook/T_Fog.cs`

- [ ] **Step 1: Тесты:** `ComputeFog`: при `fog_density = 0` множитель тумана 0 на любой дистанции; до `fog_start` — 0; C#-копия формулы (`GameLookReference.Fog(dist, height, viewDir, vars)`) монотонно растёт с дистанцией.
- [ ] **Step 2:** FAIL → реализовать (C# + HLSL) → PASS; пересборка шейдеров.
- [ ] **Step 3:** Визуально: Агропром + `stalker_default` + OVERCAST — даль уходит в дымку; «Обычный» = эталон.
- [ ] **Step 4:** Коммит `feat(look): timecycle fog`.

### Task 9: SSAO

Сначала: прочитать `ssao.fxc_*` (какие варианты при `ssao_type` и как сила `ssao_inten` входит в результат), выписать в шапку.

**Files:**
- Create: `CodeWalker.Shaders/GameLookSSAOPS.hlsl`, `GameLookSSAOBlurPS.hlsl` (+ `.cso`)
- Create: `CodeWalker/Rendering/RenderLook/SSAOPass.cs` — текстура R8_UNorm (High — полное разрешение, Normal — половина), создание/пересоздание в `OnWindowResize`, `Dispose`; рендер между G-buffer и светом, только при `LookMode == 1` и `Ao != Off`.
- Modify: `CodeWalker/Rendering/Shaders/DeferredScene.cs` — владеет `SSAOPass`, привязывает его SRV в t6 для `DirLightPS`; `CodeWalker.Shaders/DirLightPS*.hlsl` — AO умножает только окружающие слагаемые.
- Test: `tests/RenderLook/T_GpuSSAO.cs`

- [ ] **Step 1: Тест** на GPU: плоскость (нормали вверх, линейная глубина) → AO ≈ 1 (> 0.95) по всей текстуре; «угол» (две плоскости под 90°) → AO у ребра < 0.8.
- [ ] **Step 2:** FAIL → реализовать → PASS.
- [ ] **Step 3:** Ресайз окна и 10 переключений режима через MCP — VRAM в строке состояния возвращается к исходному (Review Focus 4).
- [ ] **Step 4:** Коммит `feat(look): SSAO`.

### Task 10: Лампы

- [ ] **Step 1:** Сравнить `GetAttenuation` и яркость (`InstIntensity`, `× 96` у LOD-огней) в `LightPS.hlsli` / `LodLightsPS` с point/spot-вариантами `deferred_lighting.fxc_*`; записать различия в `docs/superpowers/notes/2026-12-17-lamps-vs-game.md`.
- [ ] **Step 2:** Если различия есть — в `LightPS.hlsli` ветка `LookMode == 1` с формулой игры + C#-копия в `GameLookReference.Attenuation(...)` и тест `T_Attenuation` (в 0 → 1, на `falloff` → 0, монотонно). Если нет — только заметка.
- [ ] **Step 3:** Пересборка шейдеров, «Обычный» = эталон.
- [ ] **Step 4:** Коммит `feat(look): game lamp falloff` (или `docs: lamps match the game`).

### Task 11: Итоговая проверка и сверка с игрой

- [ ] **Step 1:** Все тесты: `dotnet run --project tests/RenderLook` → 0 FAIL. Сборка всех 7 приложений — «Ошибок: 0».
- [ ] **Step 2:** «Обычный» против эталонов Task 1 (те же точки и часы): разница по пикселям ≤ 1/255 почти везде (вывести % несовпавших пикселей; цель — 0, допустимо < 0.5% из-за стриминга).
- [ ] **Step 3:** Review Focus 4–5: переключения, ресайз, «Как в игре» при выключенных Deferred/HDR.
- [ ] **Step 4:** Попросить у хозяина 2 скриншота из игры (максимальные настройки): Агропром (`stalker_default`, OVERCAST, час и координаты — от хозяина) и город на ванильной погоде. Снять те же кадры через MCP `render_look` + `set_camera`, положить рядом в `docs/superpowers/notes/2026-12-17-game-look-compare.md`, назвать расхождения.
- [ ] **Step 5:** Коммит заметок и итог хозяину.
