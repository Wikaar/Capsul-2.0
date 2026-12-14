# Capsule 2.0

A standalone Windows desktop AI assistant built as a modular .NET 10 application.

> Capsule 2.0 is a clean, independent application. The legacy `Capsul-Dock` repository remains untouched and is used only as a reference for selected capabilities.

## Быстрый старт (русский язык по умолчанию)

Capsule запускается с Codex как основным интеллектом и не требует Gemini API. Установите .NET 10 SDK и Codex CLI, запустите приложение и выберите **ПОДКЛЮЧИТЬ CODEX** для входа через ChatGPT. Переключатель **EN** в заголовке меняет язык интерфейса; выбор русской и английской моделей Vosk управляется отдельно.

Локальный захват микрофона использует NAudio/WASAPI, а распознавание диктовки и wake-фразы — Vosk.

Fish Audio настраивается в **Настройки → Fish Audio**: ключ вводится в поле пароля, шифруется Windows DPAPI для текущей учётной записи Windows и не сохраняется открытым текстом. Там же задаются Voice ID/ссылка, модель, задержка и скорость. Переменные окружения `FISH_AUDIO_*` при необходимости имеют приоритет.

Подробности: `docs/PROVIDER_SETUP.md`, `docs/CODEX_SETUP.md`, `docs/DEVELOPMENT.md` и `docs/RELEASE.md`.

## Implemented foundation
- WPF desktop shell with a procedural Neural Core (520 particles, neural filaments, flow ribbons and orbital arcs).
- OpenAI-compatible chat adapter for Ollama and hosted providers.
- Gemini CLI chat provider with JSONL event parsing, resumable sessions and CLI-managed authentication (no Gemini API key).
- Official Codex App Server integration as the primary hosted agent, using ChatGPT browser OAuth sign-in (no OpenAI API key).
- Local JSON conversation persistence.
- Fish Audio TTS synthesis wired to desktop MP3 playback (requires environment credentials).
- In-app provider settings persisted locally, including bilingual UI, agent-tool controls and DPAPI-protected Fish Audio credentials.
- Provider registry and assistant orchestration contracts.
- OpenAI-compatible function calling with a constrained local tool allow-list.
- Windows app launch and graceful visible-window close tools, available to OpenAI-compatible/Codex and Gemini Live tool calling.
- Gemini Live function calling for local tools; system inspection retains an approval prompt.
- Live Windows CPU and physical RAM telemetry in the Neural Core footer.
- Offline microphone dictation through the local Vosk model, with a manual RU / EN model switch.
- Local wake phrase listening with a configurable name, tolerant matching, automatic sending and spoken answers, a 12-second command window and an on/off toggle that is remembered between launches.
- Codex LIVE voice mode with local Vosk recognition and Fish Audio speech output.
- Windows GitHub Actions build workflow.

## Technology
- .NET 10 / C#
- WPF desktop shell
- Windows 10/11 x64

## Run locally
Install the .NET 10 SDK on Windows 10/11. For Codex browser sign-in, install the Codex CLI using the [official Windows installer](https://chatgpt.com/codex/install.ps1) (or `npm install -g @openai/codex`). Start Capsule, press **CONNECT CODEX**, and complete the ChatGPT sign-in in your browser. Alternatively, start Ollama and pull a model, or configure another OpenAI-compatible endpoint.

Set environment variables in PowerShell:
```powershell
$env:CAPSULE_AI_BASE_URL = 'http://localhost:11434/v1'
$env:CAPSULE_AI_MODEL = 'qwen2.5:7b'
$env:CAPSULE_AI_PROVIDER = 'Ollama'
# For hosted OpenAI-compatible services only:
# $env:CAPSULE_AI_API_KEY = 'your-api-key'
dotnet restore .\Capsule.slnx
dotnet build .\Capsule.slnx -c Release
dotnet run --project .\src\Capsule.Desktop\Capsule.Desktop.csproj
```

## Local data
Conversation history and settings are stored under `%LOCALAPPDATA%\Wikaar\Capsule`. Fish Audio credentials saved in Settings are encrypted with Windows DPAPI for the current Windows user; environment overrides are read from the process environment. Hosted providers receive the conversation content sent to them; local Ollama can keep inference on-device.

## Fish Audio voice playback
Fish Audio can be configured in **Settings**. Its API key is protected with Windows DPAPI for the current Windows user; it is not written in plaintext to `settings.json`. Environment variables below remain available as overrides:

```powershell
$env:FISH_AUDIO_API_KEY = 'your-fish-audio-api-key'
$env:FISH_AUDIO_VOICE_ID = 'your-voice-reference-id'
$env:FISH_AUDIO_MODEL = 's2.1-pro-free'
$env:FISH_AUDIO_LATENCY = 'balanced'  # balanced, low or normal
$env:FISH_AUDIO_SPEED = '1.0'        # 0.5–2.0
```

After an assistant reply, press **VOICE** to synthesize and play it; press **STOP** to stop playback. The settings file contains only the DPAPI-protected key. The endpoint currently uses non-streaming MP3 synthesis.

## Offline microphone input
Press **MIC** to start or stop local Vosk dictation. Audio is captured from the default Windows microphone through NAudio/WASAPI, resampled to mono 16 kHz, and recognized on-device. Transcript text is inserted into the composer; review it and press **SEND**. Russian (`ru-RU`) is the default; English (`en-US`) is available through the language selector. The selected small Vosk model downloads during startup initialization or first voice use and is stored under `%LOCALAPPDATA%\Capsule\Models`; set `CAPSULE_VOSK_MODEL_PATH` to use a model already installed on disk. In the message box, **Enter** sends and **Shift+Enter** inserts a new line.

## Local voice capture and wake word
Press **WAKE** (RU: **ПО ИМЕНИ**) and Capsule keeps listening locally for its name. Say the name with a command ("Капсула, который час") or pause after the name: Capsule beeps, sends the command and answers aloud when Fish Audio is configured, then waits for the name again. Matching tolerates Vosk's inflections and word splits (`капсулу`, `кап сула`). The toggle is remembered between launches. **MIC** starts dictation directly. Audio stays on the PC; no Windows speech language pack or Gemini API key is required.

## Codex LIVE voice
Press **LIVE** to start a Codex voice conversation. Vosk recognizes microphone input locally, Codex generates each reply, and Fish Audio synthesizes speech. Configure a Fish Audio key and Voice ID in Settings before starting. Capsule responds as a poised digital butler with calm, concise warmth and restrained wit. While Fish Audio speaks, the Neural Core pulses to the measured audio level.

## Codex browser sign-in
Capsule integrates the official Codex App Server over its local stdio JSON-RPC transport. Press **CONNECT CODEX** to launch the official ChatGPT OAuth browser flow. Codex owns the callback, token refresh and credential storage; Capsule does not read, export or persist OAuth tokens. Once connected, Codex becomes the primary brain and the selection is remembered in Capsule settings. The Codex CLI must be installed and available on PATH. The current integration runs Codex with read-only sandbox permissions and no automatic approval of write actions. Codex App Server is currently documented as an experimental CLI interface, so protocol compatibility may require updates as the CLI evolves. Codex keeps its own thread during the current Capsule process; Capsule conversation history is also persisted locally.

## Current limitations
- The desktop chat uses one configured provider at a time. Codex is the default primary brain; other endpoints remain selectable in Settings.
- OpenAI-compatible chat requests and Fish Audio synthesis are non-streaming. Codex agent text is received from the App Server event stream.
- NAudio/WASAPI capture and Vosk provide local microphone dictation and wake-word activation. Codex remains the text assistant; Fish Audio provides spoken output.
- Fish Audio is used by both VOICE and Codex LIVE; synthesis requires a configured Fish Audio key and Voice ID.
- Local agent tools include time, app/runtime information, CPU/RAM/GPU telemetry, opening an application/file/URL and gracefully closing a visible app window. App open/close are direct user-intended actions; system inspection still requires confirmation. Arbitrary shell commands, file modification and unrestricted system access are not exposed.
- Wake phrase and dictation run locally through Vosk. RU / EN switches between the small Russian and English models. Automatic per-utterance language detection is not implemented.
- Windows CPU and physical RAM are monitored. NVIDIA GPU utilization, temperature and VRAM are read through `nvidia-smi` when the NVIDIA driver utility is installed; unsupported GPUs show `--`.
- CI build, smoke tests and standalone Windows x64 packaging run in GitHub Actions; see the Actions tab for the latest result.

See `docs/ARCHITECTURE.md`, `docs/MIGRATION.md`, `docs/PROVIDER_SETUP.md` and `docs/CODEX_SETUP.md` for design and implementation notes.


