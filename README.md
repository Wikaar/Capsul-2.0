# Capsule 2.0

A standalone Windows desktop AI assistant built as a modular .NET 10 application.

> Capsule 2.0 is a clean, independent application. The legacy `Capsul-Dock` repository remains untouched and is used only as a reference for selected capabilities.

## Быстрый старт (русский язык по умолчанию)

Capsule запускается с Codex как основным интеллектом и не требует Gemini API. Установите .NET 10 SDK и Codex CLI, запустите приложение и выберите **ПОДКЛЮЧИТЬ CODEX** для входа через ChatGPT. Переключатель **EN** в заголовке меняет язык интерфейса; настройки речи Windows RU/EN управляются отдельно.

Windows Speech для диктовки и локальная фраза пробуждения сохранены. Gemini Live остаётся необязательным режимом; для него нужен отдельный ключ Google.

Fish Audio настраивается в **Настройки → Fish Audio**: ключ вводится в поле пароля, шифруется Windows DPAPI для текущей учётной записи Windows и не сохраняется открытым текстом. Там же задаются Voice ID/ссылка, модель, задержка и скорость. Переменные окружения `FISH_AUDIO_*` при необходимости имеют приоритет.

Подробности: `docs/PROVIDER_SETUP.md`, `docs/CODEX_SETUP.md`, `docs/DEVELOPMENT.md` и `docs/RELEASE.md`.

## Implemented foundation
- WPF desktop shell with a procedural Neural Core (520 particles, neural filaments, flow ribbons and orbital arcs).
- OpenAI-compatible chat adapter for Ollama and hosted providers.
- Official Codex App Server integration as the primary hosted agent, using ChatGPT browser OAuth sign-in (no OpenAI API key).
- Local JSON conversation persistence.
- Fish Audio TTS synthesis wired to desktop MP3 playback (requires environment credentials).
- In-app provider settings persisted locally, including bilingual UI, agent-tool controls and DPAPI-protected Fish Audio credentials.
- Provider registry and assistant orchestration contracts.
- OpenAI-compatible function calling with a constrained local tool allow-list.
- Windows app launch and graceful visible-window close tools, available to OpenAI-compatible/Codex and Gemini Live tool calling.
- Gemini Live function calling for local tools; system inspection retains an approval prompt.
- Live Windows CPU and physical RAM telemetry in the Neural Core footer.
- Offline microphone dictation through the installed Windows Speech recognizer, with a manual RU / EN culture switch.
- Local grammar-based wake phrase listening with a configurable phrase, 12-second command capture window and manual start/stop.
- Gemini Live bidirectional voice session over WebSocket with 16 kHz microphone input, 24 kHz audio playback and live transcription.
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
Press **MIC** to start or stop Windows speech recognition. Recognized text is inserted into the chat composer; review it and press **SEND**. Recognition runs locally through a Windows Speech language pack and does not send microphone audio to a cloud service. The preferred culture defaults to Russian (`ru-RU`); override it before launch with `$env:CAPSULE_SPEECH_CULTURE = 'de-DE'` or another installed recognizer culture. If Windows has no matching speech recognizer installed, Capsule reports the available setup issue rather than silently uploading audio.

## Gemini Live voice mode
Set these variables before launching Capsule:

```powershell
$env:GEMINI_API_KEY = 'your-gemini-api-key'
$env:GEMINI_LIVE_MODEL = 'models/gemini-4-live'
```

Press **LIVE** to connect and stream microphone audio to Gemini Live; Gemini's spoken response plays through the default Windows output device and transcripts appear in the conversation. Press **STOP LIVE** to disconnect. This mode sends microphone audio to Google's Gemini service. Use headphones to reduce speaker-to-microphone echo. The API key is read from the process environment and is not written to Capsule settings. The current desktop implementation uses a standard API key for local testing; Google's documentation recommends ephemeral tokens for production client-to-server deployments.

## Codex browser sign-in
Capsule integrates the official Codex App Server over its local stdio JSON-RPC transport. Press **CONNECT CODEX** to launch the official ChatGPT OAuth browser flow. Codex owns the callback, token refresh and credential storage; Capsule does not read, export or persist OAuth tokens. Once connected, Codex becomes the primary brain and the selection is remembered in Capsule settings. The Codex CLI must be installed and available on PATH. The current integration runs Codex with read-only sandbox permissions and no automatic approval of write actions. Codex App Server is currently documented as an experimental CLI interface, so protocol compatibility may require updates as the CLI evolves. Codex keeps its own thread during the current Capsule process; Capsule conversation history is also persisted locally.

## Current limitations
- The desktop chat uses one configured provider at a time. Codex is the default primary brain; other endpoints remain selectable in Settings.
- OpenAI-compatible chat requests and Fish Audio synthesis are non-streaming. Codex agent text is received from the App Server event stream.
- Offline Windows dictation and Gemini Live duplex audio are available as separate modes; Gemini Live is optional and requires an internet connection and a Google API key.
- Fish Audio remains output-only TTS. Gemini Live supports realtime duplex audio, but Fish Audio does not yet support streaming synthesis.
- Local agent tools include time, app/runtime information, CPU/RAM/GPU telemetry, opening an application/file/URL and gracefully closing a visible app window. App open/close are direct user-intended actions; system inspection still requires confirmation. Arbitrary shell commands, file modification and unrestricted system access are not exposed.
- Offline wake phrase and dictation run locally through Windows Speech. The RU / EN button switches between installed Windows recognizers. Automatic per-utterance language detection and guaranteed Russian-English code-switching in one offline utterance are not implemented; Gemini Live is the cloud duplex alternative and sends microphone audio to Google.
- Windows CPU and physical RAM are monitored. NVIDIA GPU utilization, temperature and VRAM are read through `nvidia-smi` when the NVIDIA driver utility is installed; unsupported GPUs show `--`.
- CI build, smoke tests and standalone Windows x64 packaging run in GitHub Actions; see the Actions tab for the latest result.

See `docs/ARCHITECTURE.md`, `docs/MIGRATION.md`, `docs/PROVIDER_SETUP.md` and `docs/CODEX_SETUP.md` for design and implementation notes.
