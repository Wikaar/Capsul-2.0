# Ядро-мозг на ночном небе: план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** заменить сферу ядра на светящийся мозг с точками-плексусом, космос на ночное небо с кометами и удалить киберпанк-оформление.

**Architecture:** чистая логика движения (`BrainMotion`) лежит отдельно от WPF и проверяется xunit-тестами, которые подключают файл ссылкой. `BrainCoreControl` повторяет публичный набор команд `NeuralCoreControl`, поэтому `CoreDriver` и голосовой помощник не меняются. Киберпанк удаляется целиком.

**Tech Stack:** .NET 10, WPF (`OnRender` + `DrawingContext`), xunit. Сборка и тесты идут только в GitHub Actions (`.github/workflows/build.yml`), локального dotnet нет.

**Spec:** `docs/superpowers/specs/2026-12-07-brain-core-design.md`

## Global Constraints

- Публичный набор команд ядра: `SetState(NeuralCoreState)`, `SetAudioLevel(float)`, `SetFrequencyBands(float,float,float)`, `bool Paused`, `Dispose()`, свойство `State`. Перечисление `NeuralCoreState { Standby, Listening, Thinking, Speaking, Error }` сохраняется.
- Замирание при «слушаю» занимает ~0,4 с. Комета появляется раз в 20–60 с. Точек вокруг мозга ~150.
- Гамма бело-голубая, сбой — красный.
- Версия `0.25.0` в `src/CapsulDock/CapsulDock.csproj`.
- Коммиты от автора `Wikaar <199340992+Wikaar@users.noreply.github.com>`, строку соавторства Claude оставлять.

## Review Focus

- В «говорю» громкость равна 0 (пауза между фразами): точки всё равно подрагивают с малым размахом, мозг не «умирает».
- Частые смены состояний (слушаю → говорю → слушаю за секунду): подвижность и размах меняются плавно, без скачков позиций.
- После паузы (окно свёрнуто на минуты) и при скачке времени кадра dt ограничен (≤0,1 с), точки не улетают.
- Окно ядра очень маленькое или нулевого размера: рисование пропускается без исключений.
- В старом конфиге осталось `"Style": "cyber"`: загрузка не падает, показывается ночное небо.

---

### Task 1: `BrainMotion`, логика движения и таймер комет

**Files:**
- Create: `src/CapsulDock/Services/BrainMotion.cs` (namespace `CapsulDock.Services`, без WPF)
- Modify: `tests/CapsulDock.Tests/CapsulDock.Tests.csproj` (ссылка на файл)
- Test: `tests/CapsulDock.Tests/BrainMotionTests.cs`

**Interfaces:**
- Produces:
  - `enum BrainPhase { Idle, Listening, Thinking, Speaking, Error }`
  - `sealed class BrainMotion` со свойствами `double Mobility` (0..1, текущая подвижность точек), `double Amplitude` (размах смещения, доля радиуса облака), `double Speed` (множитель времени шума), `double Glow` (яркость мозга, 0..1), `double Time` (накопленная фаза шума) и методом `void Step(double dt, BrainPhase phase, double audio, double bass, double high)`. Внутри dt ограничивается 0..0,1.
  - `static (double X, double Y) BrainMotion.Offset(int seed, double time)`: плавный хаос, сумма трёх синусов с частотами и фазами из seed; результат в [-1, 1].
  - `static double BrainMotion.NextCometDelay(Random rng)` возвращает секунды в [20, 60].
- Целевые значения: Idle — mobility 1, amplitude 0.06, speed 0.25; Listening/Thinking — mobility 0 (сходится за 0.4 с: после 0.4 с ≤ 0.05); Speaking — mobility 1, speed 3.5, amplitude = 0.03 + 0.14·audio; Error — как Idle, glow 1. Сглаживание экспоненциальное. Time растёт на dt·Speed·Mobility.

- [ ] **Step 1: Write the failing tests** (`BrainMotionTests`)
  - `Listening_FreezesWithinFourTenths`: из Idle шаги по 0.016 с в течение 0.4 с при Listening дают `Mobility <= 0.05`; ещё 0.2 с — `Time` меняется меньше чем на 0.002.
  - `Speaking_LouderMeansWiderAndFaster`: после 1 с при audio=1 `Amplitude` > в 3 раза, чем после 1 с при audio=0; `Speed > 2` в обоих случаях.
  - `Speaking_SilenceStillMoves`: audio=0, после 1 с `Amplitude >= 0.025` и `Mobility > 0.9`.
  - `Idle_IsSlow`: после 2 с `Speed < 0.4` и `Amplitude < 0.08`.
  - `Step_ClampsHugeDt`: `Step(600, Idle, 0,0,0)` → `Time < 0.1`, нет NaN.
  - `PhaseSwitch_IsSmooth`: при переключении Idle→Speaking один шаг 0.016 с меняет `Amplitude` не больше чем на 0.02.
  - `Offset_StaysInRangeAndIsContinuous`: для seed 0..199 и t в [0, 50] с шагом 0.01: |x|,|y| ≤ 1; разница соседних значений < 0.05.
  - `CometDelay_Between20And60`: 1000 вызовов `NextCometDelay(new Random(1))` лежат в [20, 60].
- [ ] **Step 2: Implement `BrainMotion` по интерфейсу выше; добавить `<Compile Include="..\..\src\CapsulDock\Services\BrainMotion.cs" Link="BrainMotion.cs" />`**
- [ ] **Step 3: Commit** `0.25.0: логика движения ядра-мозга (BrainMotion) с тестами`

### Task 2: `BrainCoreControl` вместо сферы

**Files:**
- Create: `src/CapsulDock/Capsul/Controls/BrainCoreControl.cs` (namespace `WikarIsland.Controls`; сюда же переезжает `enum NeuralCoreState`)
- Delete: `src/CapsulDock/Capsul/Controls/NeuralCoreControl.cs`
- Modify: `CoreDriver.cs`, `NeuralCoreWindow.cs`, `CapsScreenWindow.cs` (тип поля `NeuralCoreControl` → `BrainCoreControl`), плюс все прочие упоминания из `grep -rn NeuralCoreControl src`.

**Interfaces:**
- Consumes: `BrainMotion`, `BrainPhase`, `BrainMotion.Offset` (Task 1).
- Produces: `public sealed class BrainCoreControl : FrameworkElement, IDisposable` с набором команд из Global Constraints.

- [ ] **Step 1: Геометрия (строится один раз, в нормированных координатах −1..1).** Силуэт мозга сбоку — замкнутые Bézier-пути: большое полушарие (лоб слева, затылок справа), мозжечок снизу справа, ствол вниз. 10–14 кривых извилин внутри. ~110 узлов на силуэте и на извилинах. 150 точек облака: случайно в эллипсе 1.55×1.2 вокруг мозга, вне силуэта (seed фиксированный). Связи: каждая точка → ближайший узел мозга (для ~60% точек ещё второй) и → 2 ближайшие точки облака, если расстояние < 0.45.
- [ ] **Step 2: Отрисовка.** Слой мозга (заливка радиальным градиентом, обводка, извилины) рисуется в `DrawingGroup` при смене размера, на каждом кадре только `PushOpacity` с `Glow`. Каждый кадр: позиция точки = база + `Offset(i, motion.Time)`·`Amplitude`·радиус; в «говорю» к этому добавляется мерцание яркости точек от `high`. Линии: альфа падает с длиной. «Думаю» — искры, бегущие по связям мозг→точка (позиция = доля `(t*0.8 + i*0.137) % 1`). Цвета: точки и линии `#BFE6FF` / `#5AB4FF`, ядро свечения `#E8F6FF`; сбой — `#FF3B4B`. Мозг масштабируется по меньшей стороне, ~62% её. При ширине или высоте < 8 рисование пропускается.
- [ ] **Step 3: Кадры и пауза** — как у сферы: подписка на `CompositionTarget.Rendering` при `Loaded` и снятие паузы, `InvalidateVisual`, dt по `Stopwatch`; `Paused=true` отписывает.
- [ ] **Step 4: Заменить использования, удалить `NeuralCoreControl.cs`.** Сопоставление: Standby→Idle, Listening→Listening, Thinking→Thinking, Speaking→Speaking, Error→Error.
- [ ] **Step 5: Commit** `0.25.0: ядро-мозг с точками вместо сферы`

### Task 3: ночное небо с кометами

**Files:**
- Modify: `src/CapsulDock/Controls/SpaceBackground.cs`
- Modify: `src/CapsulDock/Capsul/Views/NeuralCoreWindow.cs` (фон окна — `SpaceBackground` под Матрицей и ядром; `Paused` вместе с ядром)

**Interfaces:**
- Consumes: `BrainMotion.NextCometDelay` (Task 1).
- Produces: `SpaceBackground` с тем же API (`Paused`).

- [ ] **Step 1:** Слой планеты убрать. Небо: вертикальный градиент `#02040C` → `#06102A`, мягкая полоса Млечного Пути. Звёзды: ~260 штук, у 15% ореол (радиальный градиент), мерцание по синусу. Метеоры заменить кометами: голова со свечением, хвост 180–320 px с градиентом прозрачности, пролёт по диагонали за 2.5–4 с, следующая через `NextCometDelay`. Первая комета — через 5–10 с после показа.
- [ ] **Step 2:** В окне ядра `_root = new Grid { Children = { _space, _matrix, _core, _status } }`, фон окна `#02040C`.
- [ ] **Step 3: Commit** `0.25.0: ночное небо со звёздами и кометами`

### Task 4: удалить киберпанк

**Files:**
- Delete: `src/CapsulDock/Controls/CyberHud.cs`, `src/CapsulDock/Services/CapsHudLook.cs`, `tests/CapsulDock.Tests/CapsHudLookTests.cs`, `src/CapsulDock/Assets/CapsCore/*`
- Modify: `CapsulDock.csproj` (строка `Content Include="Assets\CapsCore\..."`, версия `0.25.0`), `CapsulDock.Tests.csproj` (ссылка на `CapsHudLook.cs`), `CapsScreenWindow.cs` (ветка cyber, `_hud`, палитра, `ApplyStyle`, если больше не нужен), `CapsWidgetHost.cs` (параметр `CyberPalette` и кибер-карточки), `SettingsWindow.cs` (блок «Оформление»), `CapsLayout.cs` (`Style` остаётся строкой без значения по умолчанию и с пометкой «не используется», чтобы старый конфиг читался).

- [ ] **Step 1:** Удаления и правки выше. Потом `grep -rn "Cyber\|CapsHudLook\|CapsCore\|StyleCyber" src tests` должен ничего не выдать, кроме комментария у `Style`.
- [ ] **Step 2:** Тест `CapsLayoutTests.OldConfigWithCyberStyle_Loads`: JSON `{"Style":"cyber"}` десериализуется в `CapsScreenConfig` без исключения.
- [ ] **Step 3: Commit** `0.25.0: убран киберпанк-оформление Капс-экрана`

### Task 5: сборка

- [ ] **Step 1:** `git push -u origin brain-core`, дождаться workflow Build (`gh run watch`). Ожидается: Build, Tests и Publish зелёные.
- [ ] **Step 2:** При ошибках компиляции чинить по логу (`gh run view --log-failed`) и пушить снова.
- [ ] **Step 3:** PR в `main` не сливать до «сливай» пользователя.
