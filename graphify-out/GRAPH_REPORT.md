# Capsule 2.0 code graph report

Generated from `Capsule.slnx` at commit `7a21998` (Integrate Gemini CLI provider).
Companion files: `graph.json` (nodes and edges) and `graph.html` (interactive view, works offline).

## At a glance

| | Count |
|---|---|
| Projects | 9 (8 libraries/app + 1 smoke-test exe) |
| Source files | 35 (33 `.cs`, 2 `.xaml`), about 4,500 lines |
| Types | 59 (34 classes, 15 records, 5 interfaces, 3 structs, 2 enums) |
| NuGet packages | 4 (NAudio, NAudio.Wasapi, Vosk, System.Speech) |
| External systems called | 7 |
| Graph | 121 nodes, 254 edges |

Lines of code by project: Desktop 1,350 · Voice 1,055 · AI 919 · Neural 329 · SmokeTests 269 · Monitor 211 · Agents 164 · Infrastructure 96 · Core 66 · Memory 54.

## Project dependency graph

```mermaid
graph TD
  Desktop[Capsule.Desktop<br/>WPF exe] --> Core
  Desktop --> AI
  Desktop --> Voice
  Desktop --> Neural
  Desktop --> Memory
  Desktop --> Agents
  Desktop --> Monitor
  Desktop --> Infrastructure
  AI --> Core
  Voice --> Core
  Neural --> Core
  Memory --> Core
  Tests[Capsule.SmokeTests] --> Core & AI & Memory & Agents & Voice & Monitor & Infrastructure
  Voice -.-> NAudio & NAudioWasapi[NAudio.Wasapi] & Vosk
  Desktop -.-> NAudio & SystemSpeech[System.Speech]
```

No cycles. The shape matches `docs/ARCHITECTURE.md`: Desktop is the only composition root, feature modules point at Core, and Core depends on nothing. Agents, Monitor and Infrastructure are fully standalone (they don't reference Core at all).

## Hub nodes (most connected types)

| Type | Project | Degree | Notes |
|---|---|---|---|
| `MainWindow` | Desktop | 30 | 27 outgoing edges, reaches every module. 936 lines in one class. |
| `Program` (smoke tests) | SmokeTests | 17 | Single test entry point. |
| `ChatRequest` | Core | 11 | The most depended-on contract (9 incoming). |
| `OpenAiCompatibleProvider` | AI | 11 | |
| `GeminiCliProvider` | AI | 10 | |
| `WindowsSystemMonitor` | Monitor | 10 | Falls back to `BasicSystemMonitor`, calls `NvidiaSmiMonitor`. |
| `CodexAppServerProvider` | AI | 9 | Used 9 times inside `MainWindow`. |
| `IChatProvider` | Core | 8 | Implemented by all three chat providers. |

## Abstractions and who implements them

| Interface | Implementations | Consumed by production code? |
|---|---|---|
| `IChatProvider` (Core) | `OpenAiCompatibleProvider`, `CodexAppServerProvider`, `GeminiCliProvider` | Yes, `MainWindow` and `ProviderRegistry` |
| `ITextToSpeechProvider` (Core) | `FishAudioProvider` | No, `MainWindow` uses `FishAudioProvider` directly |
| `IAssistantState` (Core) | `AssistantStateService` | Only by `AssistantOrchestrator`, which itself is unused |
| `IAgentToolRegistry` (Agents) | `AgentToolRegistry` | No, `MainWindow` uses the concrete class |
| `ISystemMonitor` (Monitor) | `WindowsSystemMonitor`, `BasicSystemMonitor` | No, `MainWindow` uses the concrete class |

## External systems

| System | Called from |
|---|---|
| Codex CLI (`app-server`, JSON-RPC over stdio) | `CodexAppServerProvider` |
| Gemini CLI (child process, JSONL events) | `GeminiCliProvider` / `GeminiCliOptions` |
| OpenAI-compatible `/chat/completions` (Ollama or hosted) | `OpenAiCompatibleProvider` |
| Gemini Live API (WebSocket) | `GeminiLiveSession` |
| Fish Audio HTTP API | `FishAudioProvider` |
| `nvidia-smi.exe` | `NvidiaSmiMonitor` |
| Windows DPAPI | `WindowsSecretProtector` |

## Findings worth a look

1. **`MainWindow` is a god class.** It is the composition root, the chat controller, the tool-approval gate, the voice/wake loop and the settings glue at once, with direct edges to 27 types spanning every project in the solution. Pulling a chat/session controller out of it (the job `AssistantOrchestrator` was meant to do) would shrink it the most.
2. **Orchestration layer is dead code.** `AssistantOrchestrator`, `AssistantStateService` and `IAssistantState` have no production callers; `ProviderRegistry` is only reached through the orchestrator and the smoke test. Either wire them into `MainWindow` or remove them.
3. **Interfaces are declared but bypassed.** `ITextToSpeechProvider`, `IAgentToolRegistry` and `ISystemMonitor` each have an implementation, but `MainWindow` depends on the concrete classes, so the abstractions don't buy testability yet.
4. **Unused declarations.** `WakeWordProfile` and `VoiceLanguageProfile` (Voice/VoiceProfiles.cs) are never referenced. The eight `ModuleInfo` marker classes are referenced nowhere either (harmless, by design).
5. **Unused package.** `Capsule.Desktop` references `System.Speech` 10.0.0, but no source file uses the `System.Speech` namespace.
6. **Voice owns an AI provider.** `GeminiLiveSession` / `GeminiLiveVoiceBridge` (Gemini Live with tool calls) live in `Capsule.Voice`, while every other model provider lives in `Capsule.AI`. The architecture doc describes Voice as TTS + microphone only.
7. **Docs drift.** `docs/ARCHITECTURE.md` still says credentials are env-only and OS-backed storage is "a future improvement", but `WindowsSecretProtector` (DPAPI) is implemented and used. It also lists Infrastructure as "data paths" only and AI as "OpenAI-compatible provider" only, missing Codex and Gemini CLI.
8. **Test coverage gaps.** The smoke tests name 15 types. Not exercised by name: `GeminiCliProvider` (the newest provider), the whole Gemini Live path, `NeuralCoreControl`, `NvidiaSmiMonitor`, `WindowsApplicationControl`, `CapsuleSettingsStore`, and the Desktop UI.

## How the graph was built

- Projects, project references and packages come from `Capsule.slnx` and each `.csproj`.
- Types come from parsing every `.cs` file (comments and string literals masked out). Nested types (e.g. `NeuralCoreControl.Particle`, the P/Invoke structs) get a `nests` edge.
- `inherits` / `implements` come from base-type lists. `uses` means a type's body names another solution type; `weight` is the number of mentions. XAML references are attributed to the code-behind class.
- `tests` edges come from type names in the smoke-test project. `calls` edges mark the type whose code holds the executable name or endpoint of an external system.
- This is a static, name-based analysis: calls through `var` or reflection without the type name are not seen, and same-named types in different projects are resolved to the one in the caller's project.

## Using graph.json

```json
{ "nodes": [ { "id": "type:Capsule.AI.CodexAppServerProvider", "label": "CodexAppServerProvider",
               "type": "class", "group": "Capsule.AI", "file": "src/Capsule.AI/CodexAppServerProvider.cs",
               "line": 14, "loc": 290, "degree": 9 } ],
  "edges": [ { "source": "type:Capsule.AI.CodexAppServerProvider", "target": "type:Capsule.Core.IChatProvider",
               "relation": "implements" } ] }
```

Node types: `project`, `test`, `package`, `file`, `class`, `record`, `struct`, `enum`, `interface`, `external_type`, `external_service`.
Relations: `references`, `depends_on`, `contains`, `defines`, `nests`, `inherits`, `implements`, `uses`, `tests`, `calls`, `code_behind`.
