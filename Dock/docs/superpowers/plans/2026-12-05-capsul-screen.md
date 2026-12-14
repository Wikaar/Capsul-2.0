# Капс-экран — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Полноэкранный «Капс-экран» на выбранном мониторе: космос, ядро Капсуля, виджеты Дока с ручной расстановкой и карточки знаний «кто такой…» с озвучкой.

**Architecture:** Одно окно на весь монитор, прижатое под все окна тем же способом, что `DesktopWidgetWindow` (владелец Progman + перехват `WM_WINDOWPOSCHANGING` → `HWND_BOTTOM`). Внутри: фон-космос, ядро (общий с `NeuralCoreWindow` драйвер состояния), холст виджетов, слой карточки. Чистая логика (раскладка, «монитор закрыт», разбор Википедии, текст для голоса) — в файлах без WPF, покрыта xUnit.

**Tech Stack:** C# / WPF, .NET 10 (`net10.0-windows10.0.19041.0`), xUnit (`tests/CapsulDock.Tests`, файлы подключаются ссылкой), GitHub Actions (`build.yml` — сборка + тесты, `release.yml` — релиз по тегу `v*`).

**Spec:** `docs/superpowers/specs/2026-12-05-capsul-screen-design.md`

## Global Constraints

- Ветка работы: `caps-screen` от `main` (v0.20.0); в конце — PR в `main` и релиз `v0.21.0` с `.github/release-notes/v0.21.0.md`.
- Коммиты от `Wikaar <199340992+Wikaar@users.noreply.github.com>`, со строками `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` и `Claude-Session: https://claude.ai/code/session_01JSxK4yoywa2NUp5FbBVUEk`.
- Локально `dotnet` нет: сборка и тесты проверяются push'ем ветки и зелёным workflow **Build** (`gh run watch`).
- Файлы с чистой логикой не используют WPF/WinForms/P/Invoke и добавляются в `tests/CapsulDock.Tests/CapsulDock.Tests.csproj` через `<Compile Include=... Link=...>`.
- Позиции окон — в физических пикселях (как `DesktopWidgetWindow`); позиции виджетов на экране — в долях 0…1.
- Не грузить GPU в играх: закрытый монитор → анимации на паузе.
- Все надписи интерфейса и реплики — по-русски, в тоне Капсулки-дворецкого.

## Review Focus

1. **Портрет не загрузился / у статьи нет картинки** — карточка всё равно открывается с текстом, без пустой рамки. (Тест в Task 3: `Parse_NoThumbnail_CardWithoutImage`.)
2. **Неоднозначный запрос** («Меркурий», «Пушкин» → страница разрешения неоднозначности) — не показывать список значений как описание; брать первый результат поиска с типом `standard`. (Task 3: `Parse_Disambiguation_ReturnsNull`.)
3. **Озвучка русских статей**: знаки ударения (U+0301), даты в скобках «(26 мая [6 июня] 1799)», инициалы «А. С.» не должны рвать предложения и не читаются вслух. (Task 3: `SpeakText_StripsStressAndBrackets`, `SpeakText_InitialsDoNotSplitSentence`.)
4. **Монитор Капс-экрана отключили или сменилось разрешение** — окно не переезжает на рабочий монитор, виджеты не уезжают за край. (Task 1: `Clamp_KeepsWidgetInside`; Task 5: проверка `Monitors.All()` по `Device`.)
5. **Монитор «закрыт» окном другого монитора или свёрнутым окном** — пауза только когда видимое развёрнутое/полноэкранное окно лежит именно на этом мониторе. (Task 2: `IsCovered_*`.)

---

### Task 1: Раскладка виджетов Капс-экрана (чистая логика)

**Files:**
- Create: `src/CapsulDock/Services/CapsLayout.cs`
- Modify: `src/CapsulDock/Services/Config.cs` (в `DockConfig`: `public CapsScreenConfig CapsScreen { get; set; } = new();`)
- Modify: `tests/CapsulDock.Tests/CapsulDock.Tests.csproj` (ссылка на `CapsLayout.cs`)
- Test: `tests/CapsulDock.Tests/CapsLayoutTests.cs`

**Interfaces:**
- Produces (namespace `CapsulDock.Services`):
  - `public sealed class CapsScreenConfig { bool Enabled; string? Device; List<CapsWidgetPlacement> Widgets = CapsLayout.Default(); }`
  - `public sealed class CapsWidgetPlacement { string Kind; double X; double Y; bool Locked; }` — X/Y: левый верхний угол в долях экрана.
  - `public static class CapsLayout`:
    - `List<CapsWidgetPlacement> Default()` — weather (0.03, 0.06), system (0.78, 0.06), music (0.40, 0.78).
    - `bool TryAdd(List<CapsWidgetPlacement> list, string kind, out CapsWidgetPlacement placed)` — false, если вид уже есть; новый — в центр (0.42, 0.40).
    - `bool Remove(List<CapsWidgetPlacement> list, string kind)`.
    - `(double X, double Y) Clamp(double x, double y, double wFrac, double hFrac)` — виджет целиком в 0…1.

- [ ] **Step 1: Написать тесты** `CapsLayoutTests`:
  - `Default_HasWeatherSystemMusic` — виды `weather, system, music`, координаты как выше.
  - `TryAdd_Duplicate_ReturnsFalse` — `TryAdd(Default(), "music", out _) == false`, количество не изменилось.
  - `TryAdd_New_PlacesInCenter` — `"clock"` → true, `(0.42, 0.40)`.
  - `Remove_Existing_ReturnsTrue` / `Remove_Missing_ReturnsFalse`.
  - `Clamp_KeepsWidgetInside` — `Clamp(0.95, -0.1, 0.2, 0.3) == (0.8, 0.0)`.
- [ ] **Step 2: Push, Build падает на компиляции тестов** (`gh run watch`) — ожидаемо.
- [ ] **Step 3: Реализовать `CapsLayout.cs` и поле в `DockConfig`.**
- [ ] **Step 4: Push, Build зелёный, тесты `CapsLayoutTests` проходят.**
- [ ] **Step 5: Commit** `Капс-экран: раскладка виджетов и настройки`.

### Task 2: «Монитор закрыт окном» (чистая логика)

**Files:**
- Create: `src/CapsulDock/Services/CapsCoverage.cs`
- Modify: тестовый csproj (ссылка)
- Test: `tests/CapsulDock.Tests/CapsCoverageTests.cs`

**Interfaces:**
- Produces: `public readonly record struct Rect32(int Left, int Top, int Right, int Bottom);`
  `public readonly record struct WinInfo(Rect32 Rect, bool Visible, bool Minimized, bool Cloaked, bool IsOurs);`
  `public static class CapsCoverage { public static bool IsCovered(Rect32 monitor, IEnumerable<WinInfo> windows); }` — true, если есть окно Visible && !Minimized && !Cloaked && !IsOurs, перекрывающее ≥ 95% площади монитора.

- [ ] **Step 1: Тесты:** `IsCovered_MaximizedOnThisMonitor_True`; `IsCovered_WindowOnOtherMonitor_False` (монитор 0..1920, окно 1920..3840); `IsCovered_Minimized_False`; `IsCovered_Cloaked_False`; `IsCovered_OurOwnWindow_False`; `IsCovered_HalfScreenWindow_False`.
- [ ] **Step 2: Push → Build красный.**
- [ ] **Step 3: Реализовать `IsCovered`.**
- [ ] **Step 4: Push → Build зелёный.**
- [ ] **Step 5: Commit** `Капс-экран: определение закрытого монитора`.

### Task 3: Карточка знаний — разбор Википедии и текст для голоса (чистая логика)

**Files:**
- Create: `src/CapsulDock/Capsul/Services/KnowledgeCard.cs`
- Modify: тестовый csproj (ссылка)
- Test: `tests/CapsulDock.Tests/KnowledgeCardTests.cs`

**Interfaces:**
- Produces (namespace `WikarIsland.Services`):
  - `public sealed record KnowledgeCard(string Title, string Description, string Extract, string? ImageUrl, string? PageUrl) { public List<string> FollowUps { get; } = new(); }`
  - `public static class KnowledgeCardParser`:
    - `KnowledgeCard? ParseSummary(string json)` — JSON ответа `https://ru.wikipedia.org/api/rest_v1/page/summary/{title}`: `title`, `description`, `extract`, `thumbnail.source` (лучше `originalimage.source`, если ширина ≤ 1200), `content_urls.desktop.page`. `type == "disambiguation"` или пустой `extract` → `null`.
    - `string? FirstSearchTitle(string json)` — из `https://ru.wikipedia.org/w/rest.php/v1/search/page?q=...&limit=1` → `pages[0].key`.
    - `string SpeakText(string extract, int maxSentences = 3, int maxChars = 350)` — убрать U+0301, скобки `(...)` и `[...]` целиком, сжать пробелы; резать по `. ! ?` + пробел + заглавная, но не после одиночной заглавной буквы (инициалы) и не после «г.», «гг.», «т. е.», «т. д.».

- [ ] **Step 1: Тесты** (JSON-образцы — строками в тесте):
  - `Parse_Standard_FillsAllFields` — Пушкин: title, description, extract, ImageUrl, PageUrl.
  - `Parse_NoThumbnail_CardWithoutImage` — `ImageUrl == null`, карточка не null.
  - `Parse_Disambiguation_ReturnsNull`.
  - `FirstSearchTitle_ReturnsKey` и `FirstSearchTitle_Empty_ReturnsNull`.
  - `SpeakText_StripsStressAndBrackets` — вход `"Алекса́ндр Серге́евич Пу́шкин (26 мая [6 июня] 1799 — 29 января [10 февраля] 1837) — русский поэт."` → `"Александр Сергеевич Пушкин — русский поэт."`.
  - `SpeakText_InitialsDoNotSplitSentence` — `"Работы А. С. Пушкина известны. Второе. Третье. Четвёртое."` → три предложения, первое целиком с инициалами.
  - `SpeakText_RespectsMaxChars` — результат ≤ 350 символов и оканчивается на конец предложения.
- [ ] **Step 2: Push → Build красный.**
- [ ] **Step 3: Реализовать `KnowledgeCard.cs`** (System.Text.Json.Nodes, Regex).
- [ ] **Step 4: Push → Build зелёный.**
- [ ] **Step 5: Commit** `Карточки знаний: разбор Википедии и текст для озвучки`.

### Task 4: Инструмент мозга `show_card`

**Files:**
- Create: `src/CapsulDock/Capsul/Services/KnowledgeCards.cs` (partial `AssistantService` + статический хаб)
- Modify: `src/CapsulDock/Capsul/Services/AssistantService.cs` — `RunToolAsync` (`"show_card" => await ShowCardToolAsync(args)`), список async-инструментов в `RunLiveToolAsync` (добавить `"show_card"`), `Tools()` (объявление `Fn("show_card", ...)`), системная подсказка — строка о карточках.

**Interfaces:**
- Consumes: `KnowledgeCardParser` (Task 3).
- Produces:
  - `public static class KnowledgeCards { static KnowledgeCard? Current; static event Action<KnowledgeCard>? Shown; static event Action<KnowledgeCard>? Updated; static event Action? Closed; static void Close(); static Func<bool> ScreenVisible = () => false; }`
  - Объявление: `show_card(query: string, follow_up: bool, answer?: string)`. Описание для мозга: «Покажи карточку на Капс-экране на вопросы „кто такой / что такое / расскажи про …“. follow_up=true — уточнение к открытой карточке, ответ передай в answer».
  - Поведение `ShowCardToolAsync`:
    - `follow_up && Current != null` → `Current.FollowUps.Add(answer)`, `Updated`, вернуть `"Добавлено в карточку. Ответь голосом коротко."`
    - иначе: summary по `query`; 404/null → `FirstSearchTitle` → summary; ничего → вернуть `"Статьи нет — ответь сам коротко, 2–3 предложения."` (без карточки).
    - найдено: если `ScreenVisible()` — `Current = card; Shown(card)` на UI-потоке. Вернуть `"Карточка открыта. Прочитай вслух, своими словами не дополняй: " + SpeakText(card.Extract)`; если экрана нет — тот же текст без «Карточка открыта».
  - HTTP: свой `HttpClient` с `User-Agent: CapsulDock/<версия> (github.com/Wikaar/Capsul-Dock)`, таймаут 6 с.
  - На «хватит»/`end_conversation` — `KnowledgeCards.Close()`.

- [ ] **Step 1: Реализовать** хаб, инструмент, объявление, подсказку, закрытие на `end_conversation`.
- [ ] **Step 2: Push → Build зелёный** (все тесты Tasks 1–3 по-прежнему проходят).
- [ ] **Step 3: Commit** `Карточки знаний: инструмент show_card для всех мозгов`.

### Task 5: Окно Капс-экрана: слой под окнами, космос, ядро, пауза

**Files:**
- Create: `src/CapsulDock/Capsul/Controls/CoreDriver.cs` — общий драйвер ядра (из `NeuralCoreWindow`: подписки на `App.Voice.Changed`, `App.Speech.SpeakingChanged`, `AssistantAudioMeter.Attach/Detach/Error`, `CompositionTarget.Rendering`, `UpdateState`, статусная строка).
- Modify: `src/CapsulDock/Capsul/Views/NeuralCoreWindow.cs` — использовать `CoreDriver` (поведение окна не меняется).
- Create: `src/CapsulDock/Controls/SpaceBackground.cs` — `FrameworkElement`: звёзды с мерцанием, редкий метеор, дуга планеты со свечением внизу; цвет — `App.Settings` цвет ядра; `bool Paused`.
- Create: `src/CapsulDock/Views/CapsScreenWindow.cs`.

**Interfaces:**
- Consumes: `CapsScreenConfig` (Task 1), `CapsCoverage.IsCovered` (Task 2).
- Produces:
  - `public sealed class CoreDriver : IDisposable { CoreDriver(NeuralCoreControl core, MatrixOverlay matrix, TextBlock status); void Attach(); void Detach(); bool Paused { get; set; } }`
  - `public sealed class CapsScreenWindow : Window { static CapsScreenWindow? Instance; static bool IsVisibleOnScreen { get; } /* открыт и не закрыт окном */ static void Apply(); /* по App.Config.CapsScreen: открыть на мониторе Device / закрыть */ Canvas WidgetLayer { get; } Grid CardLayer { get; } }`
  - Слой: как в `DesktopWidgetWindow` — `Native.MakeToolWindow`, владелец `Progman`, хук `WM_WINDOWPOSCHANGING` → `HWND_BOTTOM`, повтор при `Activated`; размер — `MonitorInfo.Bounds` в физических пикселях.
  - Монитор: ищется строго по `Device` в `Monitors.All()`; нет — окно скрыто; на `SystemEvents.DisplaySettingsChanged` — `Apply()` заново.
  - Пауза: таймер 1 с; `CapsCoverage.IsCovered` по видимым окнам верхнего уровня (`EnumWindows`, `IsIconic`, `DWMWA_CLOAKED`, свой процесс = `IsOurs`) → `SpaceBackground.Paused`, `CoreDriver.Paused`.
  - Клик по ядру — `App.Voice.Cancel()` (как `InterruptVoice` в `NeuralCoreWindow`).

- [ ] **Step 1: Вынести `CoreDriver`, перевести `NeuralCoreWindow`.** Push → Build зелёный.
- [ ] **Step 2: `SpaceBackground` и `CapsScreenWindow` (без виджетов и карточки).** Push → Build зелёный.
- [ ] **Step 3: Проверка на ПК пользователя** (артефакт `CapsulDock-win-x64`): экран на выбранном мониторе; перетащенное окно ложится сверху; клик по экрану его не поднимает; Win+D не прячет; развёрнутое окно на нём → `CapsulSensors`/диспетчер показывает падение нагрузки GPU; окно ядра (`открой ядро`) работает как раньше.
- [ ] **Step 4: Commit** `Капс-экран: окно под программами, космос и ядро`.

### Task 6: Виджеты на Капс-экране с расстановкой

**Files:**
- Create: `src/CapsulDock/Views/WidgetFactory.cs` — `public static UIElement Build(string kind)` (вынести `switch` из `DesktopWidgetWindow.Build`) и `public static (string Kind, string Title)[] Kinds` (перенести из `DesktopWidgetWindow.Kinds`).
- Modify: `src/CapsulDock/Views/DesktopWidgetWindow.cs` — использовать `WidgetFactory`.
- Create: `src/CapsulDock/Views/CapsWidgetHost.cs`.
- Modify: `CapsScreenWindow` — подключить хост к `WidgetLayer`.

**Interfaces:**
- Consumes: `CapsLayout` (Task 1), `CapsScreenWindow.WidgetLayer` (Task 5).
- Produces: `public sealed class CapsWidgetHost { CapsWidgetHost(Canvas layer, CapsScreenConfig cfg); void Rebuild(); }`
  - Карточка виджета — та же стеклянная `Border`, что в `DesktopWidgetWindow` (GlassBrush, GlassBorderBrush, SoftShadow, радиус 20).
  - Перетаскивание мышью внутри холста (не за кнопки/ползунки — так же, как у виджетов рабочего стола), на отпускании `CapsLayout.Clamp` → сохранить X/Y → `App.Config.Save()`.
  - ПКМ по пустому месту — «Добавить виджет ▸» (виды из `WidgetFactory.Kinds`, уже стоящие — неактивны). ПКМ по виджету — «Закрепить/Открепить», «Убрать».

- [ ] **Step 1: `WidgetFactory`, перевести `DesktopWidgetWindow`.** Push → Build зелёный.
- [ ] **Step 2: `CapsWidgetHost`.** Push → Build зелёный.
- [ ] **Step 3: Проверка на ПК:** стартовая раскладка (погода слева сверху, система справа, музыка снизу); добавить «Часы», перетащить, перезапустить Док — на месте; повторно «Музыку» добавить нельзя; закреплённый не двигается; смена разрешения — виджеты в пределах экрана.
- [ ] **Step 4: Commit** `Капс-экран: виджеты Дока с ручной расстановкой`.

### Task 7: Слой карточки на экране

**Files:**
- Create: `src/CapsulDock/Views/KnowledgeCardView.cs`
- Modify: `CapsScreenWindow` — подписка на `KnowledgeCards.Shown/Updated/Closed`; `KnowledgeCards.ScreenVisible = () => CapsScreenWindow.IsVisibleOnScreen` при старте.

**Interfaces:**
- Consumes: `KnowledgeCard`, `KnowledgeCards` (Tasks 3–4), `CapsScreenWindow.CardLayer` (Task 5).
- Produces: `public sealed class KnowledgeCardView : Border { KnowledgeCardView(KnowledgeCard card); void Refresh(); }`
  - Вид как у образца: стеклянная панель ~420×560 по центру, уголки-скобки, картинка сверху (если есть; загрузка асинхронно, ошибка → блок картинки скрыт), заголовок, описание, `SpeakText`-абзац; список `FollowUps` под ним; кнопки «Подробнее» (развернуть полный `Extract` со скроллом) и «Открыть в браузере» (`PageUrl`), крестик.
  - Появление: ядро и космос — прозрачность 0.35 за 250 мс, карточка выезжает снизу; закрытие — обратно.
  - Закрытие: крестик, клик по экрану мимо карточки, `KnowledgeCards.Closed`.

- [ ] **Step 1: Реализовать.** Push → Build зелёный.
- [ ] **Step 2: Проверка на ПК:** «Капсулка, кто такой Пушкин» — карточка с портретом, голос 2–3 предложения без дат в скобках; «а когда он умер?» — строка в той же карточке; «что такое Меркурий» — не список значений; «хватит» — карточка закрыта, ядро вернулось; то же при Gemini Live и при мозге Claude; экран выключен — только голос.
- [ ] **Step 3: Commit** `Капс-экран: карточки знаний`.

### Task 8: Настройки, запуск и правила для окна ядра и виджетов рабочего стола

**Files:**
- Modify: `src/CapsulDock/Views/SettingsWindow.cs` — секция «Капс-экран»: флажок «Включить», выбор монитора (как в секции «Панель на мониторах»), кнопка «Сбросить расстановку» (`CapsLayout.Default()`).
- Modify: `src/CapsulDock/App.xaml.cs` — на старте после виджетов: `CapsScreenWindow.Apply()`; `ShowDesktopWidget` / `Apply` прячут `DesktopWidgetWindow`, чей прямоугольник на мониторе `CapsScreen.Device`, пока режим включён, и показывают при выключении (конфиг виджетов не меняется).
- Modify: `src/CapsulDock/Capsul/App.cs:359` — автооткрытие окна ядра пропускать, если `CapsScreenWindow.IsVisibleOnScreen`.
- Modify: `src/CapsulDock/Capsul/Services/AssistantService.cs:441-449` — «открой ядро» при видимом экране: окно не открывать, ответ «Я на втором экране, сэр.».

- [ ] **Step 1: Реализовать.** Push → Build зелёный.
- [ ] **Step 2: Проверка на ПК:** включение/выключение без перезапуска; смена монитора; виджет рабочего стола на этом мониторе пропадает и возвращается; на «Капсулка» окно ядра не всплывает, пока экран виден, и всплывает, когда монитор закрыт игрой.
- [ ] **Step 3: Commit** `Капс-экран: настройки и запуск`.

### Task 9: Релиз 0.21.0

**Files:**
- Modify: `src/CapsulDock/CapsulDock.csproj` — `<Version>0.21.0</Version>`.
- Create: `.github/release-notes/v0.21.0.md` — что нового: Капс-экран, виджеты на нём, карточки знаний.
- Modify: `README.md` — раздел «Капс-экран».

- [ ] **Step 1: Обновить файлы, push, Build зелёный.**
- [ ] **Step 2: PR `caps-screen` → `main`** (описание с `🤖 Generated with [Claude Code]` и ссылкой сессии).
- [ ] **Step 3: После слова пользователя «сливай»** — merge, тег `v0.21.0`, дождаться `release.yml`.
