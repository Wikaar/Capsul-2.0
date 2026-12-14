# Капс: запись в календарь FAM.ZA и «засыпай» — план

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Капс голосом добавляет события в Google-календарь FAM.ZA и отменяет последнюю запись; «засыпай» усыпляет Капса, а не ПК.

**Architecture:** Чистая логика (разбор аргументов, выбор календаря, текст ответа, фразы сна) — в новом файле без зависимостей от WPF, покрыта xUnit-тестами. GoogleService получает право записи и методы создать/удалить событие. AssistantService объявляет мозгам инструменты `calendar_add` и `calendar_undo` (их видят Gemini Live, Claude и Groq через общий `Tools()`).

**Tech Stack:** C# / .NET 10 (WPF), Google Calendar API v3, xUnit. Сборка и тесты только в GitHub Actions (windows-latest).

**Spec:** `docs/superpowers/specs/2026-12-04-calendar-write-and-sleep-design.md`

## Global Constraints
- Календарь по умолчанию: `FAM.ZA` (настройка `CalendarForNotes`).
- Время не названо → весь день; длительность не названа → 60 минут; пояс — системный.
- Ответ после записи: `Записал в {календарь}: {название}, {когда}` — `когда` = «сегодня/завтра/d MMMM» + « в HH:mm» или «, на весь день».
- Календарь не найден или без права записи → ничего не записывать, сказать: `Не нашёл календарь {имя}, в который можно записывать.`
- Нет права записи у сохранённого входа → `Нужно заново войти в Google в настройках Дока — дать право записи в календарь.`
- Новый scope: `openid email https://www.googleapis.com/auth/calendar https://www.googleapis.com/auth/tasks`.
- Коммиты от `Wikaar <199340992+Wikaar@users.noreply.github.com>`, со строками соавторства Claude.

## Review Focus
- «Засыпай» посреди разговора с Gemini Live: сессия Live должна закончиться так же, как на «отбой», а не уйти в мозг (Task 2).
- Мозг прислал дату со смещением пояса (`2026-12-05T10:00:00+01:00`) или с секундами — разбор должен принять (Task 1).
- Конец раньше начала или длительность 0 → считать как 60 минут, не падать (Task 1).
- Календарь FAM.ZA есть, но только на чтение (роль `reader`) → отказ, не запись в основной (Task 1, `MatchCalendar`).
- «Отмени последнюю запись», когда записей в этом сеансе не было → «Нечего отменять, сэр.» (Task 4).

---

### Task 1: Чистая логика записи и тестовый проект

**Files:**
- Create: `src/CapsulDock/Capsul/Services/CalendarWrite.cs`
- Create: `tests/CapsulDock.Tests/CapsulDock.Tests.csproj` (net10.0-windows10.0.19041.0, xUnit; файлы `CalendarWrite.cs` и `SleepPhrases.cs` подключены через `<Compile Include="..\..\src\...\X.cs" Link="X.cs" />`, без ссылки на WPF-проект)
- Create: `tests/CapsulDock.Tests/CalendarWriteTests.cs`
- Modify: `.github/workflows/build.yml` — шаг `dotnet test tests/CapsulDock.Tests/CapsulDock.Tests.csproj -c Release` после Build.

**Interfaces — Produces (namespace `WikarIsland.Services`):**
- `public sealed record CalendarDraft(string Title, DateTime Start, DateTime End, bool AllDay);`
- `public static class CalendarWrite`
  - `CalendarDraft? Parse(string? title, string? start, string? end, int? durationMinutes)` — `start` «yyyy-MM-dd» → весь день (End = Start+1 день); с временем (ISO, допускается смещение, переводится в локальное) → по времени; End: `end` > Start, иначе Start+duration (>0), иначе +60 мин. Пустое название или неразборная дата → null.
  - `string? MatchCalendar(IEnumerable<(string Id, string Name, string Role)> calendars, string wanted)` — имя без учёта регистра и пробелов по краям, роль `writer`/`owner`; иначе null.
  - `string Confirmation(string calendarName, CalendarDraft d, DateTime today)`
  - `bool HasWriteScope(string? scopes)` — среди слов через пробел есть ровно `https://www.googleapis.com/auth/calendar`.

- [ ] **Step 1: Тесты** (`CalendarWriteTests`):
  - `Parse("стоматолог","2026-12-05T10:00",null,null)` → Start 05.12 10:00, End 11:00, AllDay false.
  - `Parse("Отпуск","2026-12-05",null,null)` → AllDay, End 06.12 00:00.
  - `Parse("x","2026-12-05T10:00:00+01:00",null,30)` → End = Start+30 мин, Start == `DateTimeOffset.Parse(...).LocalDateTime`.
  - `Parse("x","2026-12-05T10:00","2026-12-05T09:00",null)` → End = Start+60.
  - `Parse("","2026-12-05",null,null)` и `Parse("x","завтра",null,null)` → null.
  - `MatchCalendar([("a","FAM.ZA","reader"),("b","Работа","owner")],"fam.za")` → null; `[("a"," FAM.ZA ","writer")]` → "a".
  - `Confirmation("FAM.ZA", draft 05.12 10:00, today 04.12)` → `Записал в FAM.ZA: стоматолог, завтра в 10:00`; весь день 07.12 при today 04.12 → `Записал в FAM.ZA: Отпуск, 7 декабря, на весь день` (культура ru-RU).
  - `HasWriteScope("openid https://www.googleapis.com/auth/calendar.readonly")` → false; с `.../auth/calendar` → true; null → false.
- [ ] **Step 2: Реализация** `CalendarWrite.cs` по сигнатурам выше; даты разбирать `DateTimeOffset.TryParse` с `CultureInfo.InvariantCulture` (нет смещения → локальное время).
- [ ] **Step 3:** CI-шаг `dotnet test`; запушить ветку, дождаться зелёной сборки (`gh api repos/Wikaar/Capsul-Dock/actions/runs?branch=calendar-sleep`).
- [ ] **Step 4: Commit** `Календарь: разбор записи, выбор календаря и тесты`.

### Task 2: «Засыпай» — Капс засыпает сам

**Files:**
- Create: `src/CapsulDock/Capsul/Services/SleepPhrases.cs`
- Create: `tests/CapsulDock.Tests/SleepPhrasesTests.cs`
- Modify: `src/CapsulDock/Capsul/Services/AssistantService.cs` — в `Local()` правило перед «стоп|хватит…» (~стр. 274); правило сна ПК (~стр. 468) через `SleepPhrases.IsComputerSleep`; описание инструмента `power` (~стр. 1532) и системный текст про end_conversation (~стр. 1282).
- Modify: `src/CapsulDock/Capsul/Services/GeminiLiveService.cs:332` — описание `end_conversation` упоминает «засыпай/спи».

**Interfaces — Produces:** `public static class SleepPhrases { bool IsAssistantSleep(string t); bool IsComputerSleep(string t); }` (вход — уже нормализованный текст, как в `Local()`).

- [ ] **Step 1: Тесты:** `IsAssistantSleep` true для «засыпай», «спи», «иди спать», «засыпай капс», «можешь засыпать»; false для «усыпи компьютер», «спящий режим». `IsComputerSleep` true для «спящий режим», «усни», «усыпи компьютер», «в сон», «усыпи пк», «переведи компьютер в сон»; false для «засыпай», «спи».
- [ ] **Step 2: Реализация** регулярками `^…$`.
- [ ] **Step 3:** В `Local()` при `IsAssistantSleep` → `SetChatMode(false); return new AssistantReply("", Silent: true, EndTalk: true);` (как «отбой»). Описание `power`: «sleep — только если пользователь прямо говорит о компьютере/ПК; „засыпай“, „спи“ — это end_conversation».
- [ ] **Step 4:** CI зелёный. **Commit** `«Засыпай» — Капс засыпает сам, ПК только по явной команде`.

### Task 3: GoogleService — право записи, создание и удаление события

**Files:**
- Modify: `src/CapsulDock/Capsul/Services/GoogleService.cs` (константа `Scopes` стр. 44; сохранение scope при входе ~стр. 146; новые методы в разделе записи).
- Modify: `src/CapsulDock/Capsul/Services/AppSettings.cs` (рядом с Google-настройками, стр. 194–202): `public string GoogleScopes { get; set; } = "";`, `public string CalendarForNotes { get; set; } = "FAM.ZA";`
- Modify: `src/CapsulDock/Capsul/Views/PanelWindow.xaml` (+ `PanelWindow.Google.cs`): поле «Календарь для записей голосом» под полями Client ID/секрет; сохранять в `CalendarForNotes` (пустое → `FAM.ZA`).

**Interfaces — Consumes:** `CalendarWrite`, `CalendarDraft` (Task 1). **Produces:**
- `public bool CanWrite => CalendarWrite.HasWriteScope(App.Settings.GoogleScopes);`
- `public sealed record CreatedEvent(string CalendarId, string EventId, string CalendarName, CalendarDraft Draft);`
- `Task<CreatedEvent> AddEventAsync(string calendarName, CalendarDraft d)` — `calendarList?minAccessRole=writer` → `MatchCalendar` (нет → `InvalidOperationException` с текстом из Global Constraints); POST `calendars/{id}/events`: весь день → `start.date/end.date` (`yyyy-MM-dd`), иначе `dateTime` (`yyyy-MM-ddTHH:mm:ss`) + `timeZone` = IANA системного пояса (`TimeZoneInfo.Local` → `TryConvertWindowsIdToIanaId`); затем `await RefreshAsync()`.
- `Task DeleteEventAsync(CreatedEvent e)` — DELETE, затем `RefreshAsync()`.

- [ ] **Step 1:** Scope и `GoogleScopes = j["scope"]` при входе; `SignOut` очищает `GoogleScopes`.
- [ ] **Step 2:** Методы и настройка. 403 `insufficientPermissions` от Google → то же сообщение «Нужно заново войти…».
- [ ] **Step 3:** CI зелёный. **Commit** `Google: право записи в календарь, создание и удаление событий`.

### Task 4: Инструменты Капса `calendar_add` / `calendar_undo`

**Files:**
- Modify: `src/CapsulDock/Capsul/Services/AssistantService.cs` — объявления в `Tools()` рядом с `calendar` (~стр. 1537); ветки в `RunToolAsync` (~стр. 1173); поле `private GoogleService.CreatedEvent? _lastCreated;`; локальное правило «отмени (последнюю )?запись» в `Local()` рядом с календарными правилами (~стр. 943); строка в системном тексте: «„запиши в календарь …“ — вызови calendar_add; сегодня {дата, день недели}».

**Interfaces — Consumes:** Task 1 `CalendarWrite.Parse/Confirmation`, Task 3 `AddEventAsync/DeleteEventAsync/CanWrite`.
- `calendar_add` параметры: `title` (string, обяз.), `start` (string, обяз.: `yyyy-MM-dd` для всего дня или `yyyy-MM-ddTHH:mm`), `end` (string), `duration_minutes` (number), `calendar` (string, необяз.; по умолчанию `CalendarForNotes`). Описание: «Добавить событие в Google Календарь, когда пользователь говорит „запиши в календарь …“. Даты — локальные, без пояса.»
- `calendar_undo` без параметров.

- [ ] **Step 1:** `CalendarAddToolAsync(JsonObject args)`: не вошёл → «Google Календарь не подключён, сэр.»; `!CanWrite` → сообщение «Нужно заново войти…»; `Parse` null → «Не понял дату, сэр.»; иначе запись, `_lastCreated = …`, вернуть `Confirmation(...)`. Ошибки `InvalidOperationException` → их текст.
- [ ] **Step 2:** `calendar_undo` и локальное «отмени последнюю запись»: нет `_lastCreated` → «Нечего отменять, сэр.»; иначе удалить → «Убрал: {название}.», обнулить.
- [ ] **Step 3:** Версия `0.20.0` в `src/CapsulDock/CapsulDock.csproj`; README — раздел Google: право записи, FAM.ZA, «засыпай». CI зелёный.
- [ ] **Step 4: Commit** `0.20.0: Капс записывает в календарь FAM.ZA, «засыпай» без сна ПК`. Открыть PR в main; не сливать без слова пользователя (слияние в main = релиз).
