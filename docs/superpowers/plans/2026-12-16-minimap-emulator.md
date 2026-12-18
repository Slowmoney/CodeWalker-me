# Эмулятор миникарты и карты паузы — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Окно «Эмулятор карты» (радар, карта паузы, интерьер) над списком «Ресурсы карты» в проекте, с панелью «Что нужно», которая говорит, чего не хватает и что сделано не так.

**Architecture:** Новая папка `CodeWalker/Minimap/`, namespace `CodeWalker.Minimap`. Фоновая сборка неизменяемого снимка `MapResourceSet` (проект → игра → «нет»), по нему таблица правил `MapChecks` даёт замечания. Окно рисует готовые куски (растр из ytd, вектор из ydd, растеризованный в `Bitmap` на фоновом потоке); UI поток только блитит. Свой разрешатель, `GameFileCache` для ресурсов карты не пополняется.

**Tech Stack:** C# net48 WinForms + GDI+, `CodeWalker.Core` (`RpfFile`, `YtdFile`, `YddFile`, `DDSIO.GetPixels`, `MetaXml.GetXml(YmtFile)`, `GameFileCache`), существующий `GfxFile`/`GfxMovie`.

**Spec:** `docs/superpowers/specs/2026-12-16-minimap-emulator-design.md`. Заметки (вне репозитория, источник фактов): `C:\Users\Yaroslav\AppData\Roaming\Claude\side-session-notes\local_5d84538f-57c0-4db6-a3b3-c475e06a7034\{stalker-minimap.md,mlo-minimap-resources.md}`.

## Global Constraints

- Цель `net48`, Core остаётся `netstandard2.0`, C# ≤ 7.3. Новых NuGet-пакетов нет.
- Всё новое — в `CodeWalker/Minimap/`; тесты — консольные программы `tests/Minimap/Txx_*.cs`, не в csproj.
- Тяжёлое (чтение ytd/ydd, растеризация) только на фоновых потоках, UI читает готовые снимки; никаких тяжёлых MCP-запросов на живом CodeWalker пользователя.
- Не коммитить и не пушить без явной просьбы пользователя; коммит только файлов своей задачи и с подписью `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>` (если пользователь попросил коммитить).
- Входные файлы пользователя только читаются: `…\stalker-new\stalker-minimap\{stream,data}`, `…\stalker-mlo-minimap`, `H:\modding\stalker-export`, `D:\Games\GTAV`, `D:\Games\MAJESTIC_GTA\cache`.
- Сборка только в scratch-каталог (`-p:OutDir=<scratch>/`), никогда в `CodeWalker\bin` (её держит запущенный CodeWalker пользователя).
- Правила разрешения (из спеки): **архив из списка заменяет ванильный архив своей роли целиком** (пустой `minimap.rpf` = вектора нет); отдельный файл заменяет файл с тем же именем; нет замены → ваниль; нет и её → «нет». `minimap.ymt` проекта заменяет ванильный целиком, отсутствующие поля = значения по умолчанию структуры (пометка «предположение»).
- Порог 2048 px для растра — предположение (причина провала 4096² DXT1 не установлена), уровень Warning.
- Планка радара: узнаваемая карта, Z по возрастанию (алгоритм художника), цвет вершины как есть. Попиксельное совпадение с игрой не цель.

## Review Focus

- Пустой `minimap.rpf` в списке → вектор отсутствует, ванильный не подставляется (Task 3).
- В списке два файла с одним именем (папка и отдельный файл, регистр имени разный) → побеждает последний, без исключения (Task 3).
- Нечитаемый/битый ytd, ydd, ymt, gfx, rpf → замечание в панели, окно не падает (Tasks 3–5, 8–9, 12).
- Путь из списка пропал с диска → ресурс «нет», остальной набор строится (Task 3).
- Проект без единого ресурса, без ytyp, без игры (кэш не инициализирован) → окно открывается, панель объясняет, что не найдено (Tasks 6, 7).

---

## Структура файлов

| Файл | Ответственность |
|---|---|
| `CodeWalker/Minimap/MapResourceKind.cs` | `MapResourceKind`, `MapResourceName`, `MapResourceClassifier` — имя файла → роль и числа из имени |
| `CodeWalker/Minimap/MapResourceSet.cs` | `MapSource`, `MapResource`, `MapResourceSet`, `MapResourceResolver` — разрешение ресурсов |
| `CodeWalker/Minimap/MinimapTunables.cs` | `MinimapTunables` из `minimap.ymt` (PSO→XML), `MapZoomData` |
| `CodeWalker/Minimap/MapChecks.cs` | `FindingLevel`, `MapFinding`, `MapRule`, `MapCheckContext`, `MapChecks` («Что нужно») |
| `CodeWalker/Minimap/MapTiles.cs` | растр: ytd → `Bitmap`; вектор: ydd → `Bitmap`; раскладка тайлов; фоновый кэш |
| `CodeWalker/Minimap/MapCanvas.cs` | управление-холст (панорама, зум, поворот), `RadarCanvas`, `PauseCanvas` |
| `CodeWalker/Minimap/MapEmuModel.cs` | снимок набора + замечания, фоновая пересборка, событие `Changed` |
| `CodeWalker/Minimap/MapEmuForm.cs` | окно: вкладки, дерево ресурсов, список замечаний, вкладка «Интерьер» |
| `CodeWalker/Project/ProjectFile.cs` (правка) | `MapResourceFilenames` и методы |
| `CodeWalker/Project/ProjectForm.cs`, `Panels/ProjectExplorerPanel.cs` (правка) | меню и узел «Map resources» |
| `tests/Minimap/{build,run,suite}.sh`, `T01…T12_*.cs` | тесты |

---

### Task 1: Классификатор имён и каркас тестов

**Files:**
- Create: `CodeWalker/Minimap/MapResourceKind.cs`
- Create: `tests/Minimap/build.sh`, `tests/Minimap/run.sh`, `tests/Minimap/suite.sh` (копии `tests/Studio/*.sh` с каталогом `tests/Minimap` и переменной `MINIMAP_OUT`, по умолчанию `C:/Temp/claude/minimap-out`)
- Test: `tests/Minimap/T01_classify.cs`

**Interfaces:**
- Produces:
  - `enum MapResourceKind { Unknown, RadarTile, PauseTile, LodTile, VectorTile, Archive, Tunables, ZoomData, InteriorMovie, FrameMovie }`
  - `struct MapResourceName { MapResourceKind Kind; int A; int B; uint Hash; }` — `A,B`: строка/колонка (`RadarTile`, `PauseTile`) или X/Y (`VectorTile`); `Hash`: число из `int<число>.gfx`.
  - `static class MapResourceClassifier { static MapResourceName Classify(string fileName); }`

- [ ] **Step 1: Write the failing test** `T01_classify.cs`. Проверки (формат вывода `PASS name`/`FAIL name`, код выхода 1 при FAIL):
  - `Classify("minimap_2_0.ytd")` = `RadarTile, A=2, B=0`; `"MINIMAP_SEA_1_1.YTD"` = `PauseTile, 1, 1`; `"minimap_lod_128.ytd"` = `LodTile`; `"minimap_3_5.ydd"` = `VectorTile, 3, 5`; `"minimap.rpf"`, `"scaleform_web.rpf"` = `Archive`; `"minimap.ymt"` = `Tunables`; `"mapZoomData.meta"` = `ZoomData`; `"int3225121564.gfx"` = `InteriorMovie, Hash=3225121564`; `"minimap_main_map.gfx"`, `"pause_menu_pages_map.gfx"` = `FrameMovie`; `"readme.txt"`, `"minimap_x_y.ytd"`, `"int.gfx"` = `Unknown`.
- [ ] **Step 2: Run to verify it fails** — `sh tests/Minimap/run.sh T01_classify.cs`; ожидание: ошибка компиляции (типа нет).
- [ ] **Step 3: Implement** `MapResourceClassifier.Classify` регулярными выражениями по нижнему регистру имени без пути; создать три `.sh`.
- [ ] **Step 4: Run** — все `PASS`.
- [ ] **Step 5: Commit** (только по просьбе пользователя): `git add CodeWalker/Minimap/MapResourceKind.cs tests/Minimap` + `feat: map emulator - resource name classifier`.

### Task 2: Список «Ресурсы карты» в файле проекта

**Files:**
- Modify: `CodeWalker/Project/ProjectFile.cs` (поле рядом со строкой 29; `Save` перед `doc.Save` (~132); `Load` после блока YtdFilenames (~341); `UpdateFilenames` (~403); методы рядом с `AddYtdFile` (~1262))
- Test: `tests/Minimap/T02_project_list.cs`

**Interfaces:**
- Consumes: `ProjectFile.GetRelativePath`, `GetFullFilePath` (существуют).
- Produces: `List<string> ProjectFile.MapResourceFilenames`; `bool AddMapResource(string fullPath)` (false, если такой уже есть, регистр не важен); `bool RemoveMapResource(string fullPath)`; `List<string> GetMapResourcePaths()` — полные пути. В XML — узел `MapResources` с `Item`. Файлы и папки хранятся одинаково (относительные пути).

- [ ] **Step 1: Failing test:** создать `ProjectFile` во временной папке (`Filepath`), добавить файл и папку в `MapResources`, `Save()`, новый `ProjectFile.Load(path)`: список равен исходному; `GetMapResourcePaths()` возвращает полные существующие пути; повторный `AddMapResource` тем же путём в другом регистре = false; `RemoveMapResource` убирает; проект, сохранённый без узла (старый файл), загружается с пустым списком.
- [ ] **Step 2: Run** — FAIL (метода нет).
- [ ] **Step 3: Implement** по образцу `YtdFilenames` (`HasName`/`NoteName`, `GetRelativePath`); `UpdateFilenames` переписывает пути при «Сохранить как».
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе: `feat: project keeps a list of map resources`.

### Task 3: Разрешатель ресурсов (снимок набора)

**Files:**
- Create: `CodeWalker/Minimap/MapResourceSet.cs`
- Test: `tests/Minimap/T03_resolve.cs`

**Interfaces:**
- Consumes: `MapResourceClassifier.Classify`; `RpfFile(path,name)`, `ScanStructure`, `ExtractFile`, `AllEntries`; `GameFileCache.GetYtdEntry(uint)`, `GetYddEntry(uint)` (могут вернуть null).
- Produces:
  - `enum MapSource { Project, Game, Missing }`
  - `sealed class MapResource { MapResourceKind Kind; string Name /*нижний регистр*/; int A, B; uint Hash; MapSource Source; string Path /*файл на диске или rpf*/; string EntryPath /*внутри архива или null*/; Func<byte[]> Read; string Note }`
  - `sealed class MapResourceSet { IReadOnlyList<MapResource> All; IReadOnlyList<string> Ignored; bool ProjectVectorArchive; bool ProjectBitmapArchive; MapResource Resolve(MapResourceKind kind, int a, int b); static MapResourceSet FromItems(IEnumerable<MapResource> items, bool vectorArchive = false, bool bitmapArchive = false) }`
  - `static class MapResourceResolver { static MapResourceSet Build(IEnumerable<string> fullPaths, GameFileCache game /*может быть null*/); }`
  - Правила `Resolve`: `VectorTile` — проект, а если `ProjectVectorArchive`, то только проект (иначе игра); `RadarTile/PauseTile/LodTile` — аналогично с `ProjectBitmapArchive`; остальное — проект, потом игра. «Роль вектора» у архива = в нём есть `VectorTile`; «роль растра» = есть `RadarTile`/`PauseTile`.

- [ ] **Step 1: Failing test:** (a) папка с `minimap_2_0.ytd`, `readme.txt` и вложенной папкой с `minimap.ymt` → `All` содержит ytd и ymt (Source Project), `Ignored` = `readme.txt`; (b) `minimap_2_0.ytd` в списке дважды в разном регистре → одна запись, победил последний; (c) путь, которого нет на диске → не падает, записи нет; (d) собственный rpf, собранный в тесте из `tests/Minimap` фикстуры-копии `stalker-minimap\data\minimap.rpf` (пустой NG-архив, 1 запись): `ProjectVectorArchive = true`, `Resolve(VectorTile,3,5)` → `Missing`, ванильный не подставляется (с `GameFileCache` на `D:\Games\GTAV`; без кэша — тоже `Missing`); (e) без архива в списке и с кэшем `Resolve(VectorTile,3,5)` → `Source = Game`, `Read()` возвращает непустой массив; (f) битый `.ytd` (случайные байты) в списке не мешает построению (чтение при `Read()`, не при `Build`).
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** `Build` (рекурсивный обход папок; `.rpf` читается `RpfFile` с `ScanStructure`, записи внутри классифицируются по имени; ошибки архива → запись в `Note`, `Ignored`); `Resolve` по правилам выше с отложенным чтением (`Read` = ленивая функция).
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе: `feat: map emulator - resource resolver`.

### Task 4: Тунаблы радара из ymt

**Files:**
- Create: `CodeWalker/Minimap/MinimapTunables.cs`
- Test: `tests/Minimap/T04_tunables.cs`

**Interfaces:**
- Consumes: `MapResource.Read`, `YmtFile.Load(byte[], RpfFileEntry)` + `MetaXml.GetXml(YmtFile, out string)`.
- Produces: `sealed class MinimapTunables { int BitmapTilesX, BitmapTilesY; float BitmapTileSizeX, BitmapTileSizeY, BitmapStartX, BitmapStartY; bool AlwaysDrawBitmap; float BitmapRequiredZoom; float WorldSizeX, WorldSizeY, WorldStartX, WorldStartY; bool DrawVectorSeaPaused, DrawVectorSeaMinimap; static readonly MinimapTunables Vanilla; static MinimapTunables FromXml(string xml, out List<string> missingFields); static MinimapTunables Load(MapResource ymt, out string error) }`
- `Vanilla` = 2, 3, 4500, 4500, −4140, 8400, false, 80, 9400, 12492, −4500, 8000, false, false (значения из заметки и ванильного ymt). Элементы XML: `Bitmap/iBitmapTilesX value`, `Bitmap/vBitmapTileSize x,y`, `Bitmap/vBitmapStart x,y`, `Bitmap/bAlwaysDrawBitmap value`, `Bitmap/fBitmapRequiredZoom value`, `Tiles/vMiniMapWorldSize x,y`, `Tiles/vMiniMapWorldStart x,y`, `Tiles/bDrawVectorSeaPaused value`, `Tiles/bDrawVectorSeaMinimap value`. Поля, которых нет, = значения по умолчанию структуры (0/false), имя поля в `missingFields`.

- [ ] **Step 1: Failing test:** `FromXml` на `minimap.ymt.xml` из `H:\modding\stalker-viewer\tools\minimapbuild\` → `AlwaysDrawBitmap = true`, `BitmapStartY = 8400`, `WorldSizeX = 9400`, `missingFields` пуст; XML без узла `Bitmap` → `BitmapTilesX = 0`, `missingFields` содержит `iBitmapTilesX`; `Load` на реальном `stalker-minimap\data\minimap.ymt` (бинарный PSO) даёт те же числа; `Load` на случайных байтах → `null`, `error` не пуст, исключения нет.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** (XmlDocument, XPath по именам).
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе: `feat: map emulator - minimap tunables`.

### Task 5: Данные зумов `mapZoomData.meta`

**Files:**
- Modify: `CodeWalker/Minimap/MinimapTunables.cs` (добавить класс)
- Test: `tests/Minimap/T05_zoomdata.cs`

**Interfaces:**
- Produces: `sealed class MapZoomData { List<float> Zooms; int TilesX, TilesY; static MapZoomData Load(MapResource meta, out string error) }`; на нечитаемом файле — `null` и `error`.

- [ ] **Step 1: Выяснить формат на реальном файле** (`D:\Games\GTAV`: `common.rpf\data\ui\mapZoomData.meta`; Majestic: `…\8e9fa919707e5444`): сначала попытка `MetaXml`/`RbfFile`/`PsoFile`, записать найденное (какой парсер, имена полей зумов и `vTiles`) комментарием в начале `MapZoomData`.
- [ ] **Step 2: Failing test:** ванильный файл из игры → `Zooms.Count ≥ 1`, все `> 0`; Majestic-файл (если на месте) → `TilesX = 44`; случайные байты → `null` без исключения.
- [ ] **Step 3: Implement** по найденному формату.
- [ ] **Step 4: Run** — PASS. Если формат не читается ни одним парсером, `Load` возвращает `null` с `error = "формат не разобран"`; тест на реальный файл заменяется проверкой именно этого, в плане отмечается как оставшееся.
- [ ] **Step 5: Commit** по просьбе.

### Task 6: «Что нужно» — правила радара, карты паузы, вектора, ymt

**Files:**
- Create: `CodeWalker/Minimap/MapChecks.cs`
- Test: `tests/Minimap/T06_checks.cs`

**Interfaces:**
- Consumes: `MapResourceSet.Resolve`, `MinimapTunables`, `MapZoomData`, `DDSIO.GetPixels` не нужен (читаются свойства `Texture`).
- Produces:
  - `enum FindingLevel { Error, Warning, Info }`
  - `sealed class MapFinding { string Id; FindingLevel Level; string Text; bool Assumption; MapResource Resource }`
  - `sealed class MapCheckContext { MapResourceSet Resources; MinimapTunables Tunables /*Vanilla, если ymt нет*/; bool ProjectTunables; MapZoomData Zoom; List<YtypFile> Ytyps; List<YmapFile> Ymaps; GameFileCache Game }`
  - `sealed class MapRule { string Id; FindingLevel Level; bool Assumption; Func<MapCheckContext, IEnumerable<MapFinding>> Run }`
  - `static class MapChecks { static readonly IReadOnlyList<MapRule> Rules; static List<MapFinding> Run(MapCheckContext ctx); }` — исключение внутри правила превращается в `Error` с id `rule.crashed`, остальные правила работают.
  - Правила (id → условие): `radar.tile-missing` (для области проекта нет проектного тайла и ванильный не покрывает), `radar.tile-name` (имя текстуры внутри ytd ≠ имени файла; допускается вариант без `_sea` у pause-файлов — Info), `radar.tile-format` (радар не DXT1 512² и не размер из сетки — Info), `radar.tile-size` (любая сторона > 2048 — **Warning, Assumption**), `radar.tile-mips` (нет цепочки mip до 4×4 — Warning), `pause.tile-format` (не DXT5 1024² — Info), `vector.grid` (имя `minimap_X_Y` вне `0..7` × `0..8` — Warning), `vector.shader` (шейдер геометрии ≠ `minimap` — Error), `vector.colour` (нет цвета вершины — Error), `vector.vertices` (> 65 535 вершин на геометрию — Error), `vector.empty-archive` (проектный архив вектора без ydd — Info «вектора нет совсем»), `ymt.unreadable` (Error), `ymt.assumed-defaults` (поля отсутствуют → Info, Assumption), `ymt.grid-mismatch` (тайлы растра выходят за `iBitmapTilesX×iBitmapTilesY` — Warning), `ymt.no-bitmap-coverage` (`AlwaysDrawBitmap = false`, вектор есть, растр не покрывает область — Warning, Assumption), `zoom.unreadable` (Info).

- [ ] **Step 1: Failing test:** для каждого id отдельная проверка на синтетическом `MapResourceSet.FromItems` + реальных файлах `stalker-minimap`: на настоящих `minimap_2_0.ytd`/`minimap_sea_2_0.ytd` нет Error; подмена размера тайла на 4096 даёт `radar.tile-size` с `Assumption = true`; `ymt` из `stalker-minimap\data\minimap.ymt` + пустой архив → `vector.empty-archive`; правило, бросающее исключение, не ломает остальные (`rule.crashed` присутствует, прочие замечания тоже).
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** таблицу `Rules` и `Run`; информация о тайле читается один раз на ресурс (`YtdFile.Load` + `TextureDict.Textures.data_items`, `Width/Height/Format/Levels`).
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе.

### Task 7: Модель, окно, меню проекта

**Files:**
- Create: `CodeWalker/Minimap/MapEmuModel.cs`, `CodeWalker/Minimap/MapEmuForm.cs`
- Modify: `CodeWalker/Project/ProjectForm.cs` (пункты меню рядом со `ViewProblemsMenu` ~126: «Map emulator» открывает окно, «Add map resources…» / «Remove map resources» — в меню проекта), `CodeWalker/Project/Panels/ProjectExplorerPanel.cs` (узел «Map resources» по образцу ytd ~538)
- Test: `tests/Minimap/T07_form.cs`

**Interfaces:**
- Consumes: `ProjectFile.GetMapResourcePaths`, `MapResourceResolver.Build`, `MinimapTunables.Load`, `MapZoomData.Load`, `MapChecks.Run`, `GameFileCache` (может быть не инициализирован).
- Produces: `sealed class MapEmuModel { MapEmuModel(Func<ProjectFile> project, GameFileCache game); volatile MapResourceSet Resources; volatile MinimapTunables Tunables; volatile IReadOnlyList<MapFinding> Findings; bool Busy; event Action Changed; void Rebuild() /*фоновый поток, Changed — из него, форма маршалит в UI*/; }`; `sealed class MapEmuForm : Form { MapEmuForm(MapEmuModel model); }` — вкладки «Радар», «Карта паузы», «Интерьер» (заглушки до Tasks 10–12), слева дерево ресурсов (группы по `MapResourceKind`, в тексте источник `[проект]/[игра]/[нет]`), снизу список замечаний (уровень, id, текст, пометка «предположение»), кнопка «Обновить». Пересборка: при открытии, при изменении списка, по кнопке и при `Activated`, если у файлов изменился `LastWriteTime`.

- [ ] **Step 1: Failing test:** форма на модели с проектом из Task 2 (папка `stalker-minimap\stream` + `data`) открывается (`Show`, `Application.DoEvents` до `Changed`), дерево содержит узел `minimap_2_0.ytd`, список замечаний не пуст или явно пуст; на пустом проекте и `game = null` форма открывается, в списке замечание «ресурсы карты не добавлены»; ошибка в `Rebuild` не роняет окно.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** модель и форму; пункт «Add map resources…» — диалог выбора файлов и папок, `AddMapResource`, `HasChanged = true`, `Rebuild`.
- [ ] **Step 4: Run** — PASS; сборка `build.sh` — «Ошибок: 0».
- [ ] **Step 5: Commit** по просьбе.

### Task 8: Растр — ytd в картинку и раскладка тайлов

**Files:**
- Create: `CodeWalker/Minimap/MapTiles.cs`
- Test: `tests/Minimap/T08_raster.cs`

**Interfaces:**
- Consumes: `MapResource.Read`, `YtdFile`, `DDSIO.GetPixels(Texture, mip)` (BGRA), `MinimapTunables`.
- Produces: `static class MapTiles { static RectangleF RadarTileRect(MinimapTunables t, int row, int col) /*x∈[startX+size·col, +size], y∈[startY−size·(row+1), startY−size·row]*/; static RectangleF VectorTileRect(MinimapTunables t, int x, int y) /*x∈[startX+(sizeX/8)·x, +), y∈[startY−(sizeY/9)·(y+1), startY−(sizeY/9)·y]*/; static Bitmap LoadRaster(MapResource tile, int maxSide, out string error) /*выбирает mip, не больше maxSide*/ }`; фоновый кэш `sealed class TileCache<T> { TileCache(Func<string,T> load, int capacity); bool TryGet(string key, out T v); void Request(string key); event Action Ready }` (запрос ставит ключ в очередь фонового потока, `TryGet` не блокирует).

- [ ] **Step 1: Failing test:** `RadarTileRect(Vanilla, 2, 0)` = X −4140, Y −5100, Ширина 4500, Высота 4500 (по заметке Агропром x −1316…−718, y −1316…−746 внутри); `VectorTileRect(Vanilla, 3, 5)` ширина 1175, высота 1388; `LoadRaster` на `stalker-minimap\stream\minimap_2_0.ytd` → непрозрачных пикселей > 0, размер ≤ `maxSide`; на битых байтах → `null`, `error`; `TileCache`: `Request` из 4 потоков не блокирует `TryGet`, после `Ready` значение есть.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement**; mip выбирается по `maxSide`; BGRA → `Bitmap` через `LockBits`.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе.

### Task 9: Вектор — ydd в картинку

**Files:**
- Modify: `CodeWalker/Minimap/MapTiles.cs`
- Test: `tests/Minimap/T09_vector.cs`

**Interfaces:**
- Consumes: `YddFile.Drawables`, `Drawable.AllModels`, `DrawableGeometry.VertexData.GetVector3(v,0)`, `GetColour(v,1)`, `IndexBuffer.Indices`.
- Produces: `static Bitmap MapTiles.RasterizeVector(MapResource ydd, RectangleF world, float metersPerPixel, out string error)` — прозрачный фон; треугольники сортируются по среднему Z по возрастанию, цвет — среднее цветов вершин; ось Y картинки вниз (мировой Y вверх).

- [ ] **Step 1: Failing test:** ванильный `minimap_3_5.ydd` (через `GameFileCache`, `D:\Games\GTAV`) при `VectorTileRect(Vanilla,3,5)` и 2 м/px → доля непрозрачных пикселей > 0,05, две растеризации побайтно равны; половина размера мира даёт картинку вдвое меньше; тайл в стороне от ЛС (`minimap_0_0`) почти пуст (< 0,02); битые байты → `null`, `error`. Для просмотра глазами тест сохраняет PNG в каталог scratch.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement** (GDI+ `FillPolygon`, `SmoothingMode.None`, обрезка треугольников вне тайла по bbox).
- [ ] **Step 4: Run** — PASS; PNG просмотреть, отметить в отчёте.
- [ ] **Step 5: Commit** по просьбе.

### Task 10: Радар в окне

**Files:**
- Create: `CodeWalker/Minimap/MapCanvas.cs`
- Modify: `CodeWalker/Minimap/MapEmuForm.cs` (вкладка «Радар»)
- Test: `tests/Minimap/T10_radar.cs`

**Interfaces:**
- Consumes: `MapEmuModel.Resources/Tunables`, `MapTiles`, `TileCache`.
- Produces: `abstract class MapCanvas : Control { double CenterX, CenterY; float MetersPerPixel; float HeadingDegrees; bool ShowBitmap, ShowVector; void SetModel(MapEmuModel m); PointF WorldToScreen(PointF w); PointF ScreenToWorld(PointF s) }` (двойная буферизация, перетаскивание, колесо — зум к курсору, `R`/кнопка — поворот на 15°), `sealed class RadarCanvas : MapCanvas` с переключателями «растр», «вектор», «bAlwaysDrawBitmap» (локальное переопределение, не пишется в файл) и «bDrawVectorSeaMinimap». Растр рисуется под вектором; `RequiredZoom` не имитируется (показывается в подсказке как «не имитируется»). Отрисовка берёт только готовые куски; недостающие запрашивает.

- [ ] **Step 1: Failing test:** `RadarCanvas` с набором из `stalker-minimap` (растр `minimap_2_0`) и ванильным вектором, центр в Агропроме (−1017, −1030): после ожидания `Ready` снимок управления (`DrawToBitmap`) содержит пиксели растра; при выключенном растре пикселей растра нет; `WorldToScreen(ScreenToWorld(p)) ≈ p` с поворотом 90°; зум колесом не меняет центр под курсором (допуск 1 px). PNG сохраняется для просмотра.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; PNG просмотреть.
- [ ] **Step 5: Commit** по просьбе.

### Task 11: Карта паузы в окне

**Files:**
- Modify: `CodeWalker/Minimap/MapCanvas.cs` (`PauseCanvas`), `CodeWalker/Minimap/MapEmuForm.cs` (вкладка «Карта паузы»)
- Test: `tests/Minimap/T11_pause.cs`

**Interfaces:**
- Produces: `sealed class PauseCanvas : MapCanvas` — тайлы `PauseTile` по сетке `Tunables`, подложка «море» (цвет из ванили: светло-голубой, подобрать по `minimap_sea_*`), вектор при `DrawVectorSeaPaused`, ступени зума из `MapZoomData.Zooms` (кнопки +/−), если `MapZoomData == null` — свободный зум и пометка в строке состояния.

- [ ] **Step 1: Failing test:** с `minimap_sea_2_0.ytd` из `stalker-minimap\stream` виден растр в области Агропрома; без ресурсов — только подложка и пометка «нет тайлов»; `Zooms` из Task 5 используются, если есть.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** по просьбе.

### Task 12: Интерьер — ролик и правила

**Files:**
- Modify: `CodeWalker/Minimap/MapChecks.cs` (правила `interior.*`), `CodeWalker/Minimap/MapEmuForm.cs` (вкладка «Интерьер»)
- Test: `tests/Minimap/T12_interior.cs`

**Interfaces:**
- Consumes: `MloArchetype.rooms` (`MCMloRoomDef[]`, поле `floorId`), `YtypFile.AllArchetypes`, `GfxFile.Load(byte[], string)`, `GfxMovie(GfxFile, null)` + `Output`, `MapResourceSet.Resolve(InteriorMovie, 0, 0)` по `Hash` (расширить `Resolve`: для `InteriorMovie` ключ — `Hash`; добавить `ResolveInterior(uint hash)`).
- Produces: правила `interior.missing-gfx` (для каждого MLO из ytyp проекта нет `int<Hash>.gfx` — Error), `interior.unreadable` (Error), `interior.label` (нет кадровой метки `INT<Hash>` — Error), `interior.clip` (нет клипа `interior` — Error), `interior.floors` (для `floorId` комнаты нет `level_N`/`level_uN` — Warning), `interior.call` (при загрузке в `Output` нет вызова `INTERIOR_IS_LOADED(3, …)` — Error), `interior.unsupported` (плеер пометил неподдерживаемое — Info), `interior.registration` (рядом есть `content.xml`, и gfx не в `RPF_FILE`/`cdimages` — Warning, Assumption; без `content.xml` правило молчит). Вкладка: список MLO проекта → выбор → плеер ролика (как в `GfxForm`), лог «→ game», список этажей.

- [ ] **Step 1: Failing test:** ванильный `int1428674261.gfx` и Majestic `int3225121564.gfx` (с подходящими MLO архетипами из их ytyp, либо синтетический `MloArchetype` с этим хешем) → ни одного Error; MLO без ролика → `interior.missing-gfx`; ролик с чужой кадровой меткой → `interior.label`; ролик без вызова → `interior.call`; битые байты → `interior.unreadable`, окно не падает.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** **Step 4: Run** — PASS; `suite.sh` — все `T01…T12` без FAIL.
- [ ] **Step 5: Commit** по просьбе.

---

## Self-review

- **Покрытие спеки:** список в проекте (T2), разрешение и архивы (T3), ymt/meta (T4–T5), панель «Что нужно» и таблица правил (T6, T12), окно и меню (T7), радар (T8–T10), карта паузы (T11), интерьер (T12). Не покрыто сознательно: чтение `stream.toml`/`content.xml` alt:V (кроме опционального `interior.registration`), блипы, анимация карты паузы (non-goals спеки).
- **Согласованность типов:** `MapResource`, `MapResourceSet.Resolve`, `MinimapTunables`, `MapFinding` определены в T3–T6 и используются без изменений; `ResolveInterior` добавляется в T12 явно.
- **Оставлено исполнителю:** палитра «моря», размеры кусков и ёмкость `TileCache`, оформление окна, формат `mapZoomData.meta` (T5 фиксирует найденное).
