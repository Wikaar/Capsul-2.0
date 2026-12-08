# Capsule 2.0

A standalone Windows desktop AI assistant built as a modular .NET 10 application.

> Capsule 2.0 is a clean, independent application. The legacy `Capsul-Dock` repository remains untouched and is used only as a reference for selected capabilities.

## Implemented foundation
- WPF desktop shell with a procedural Neural Core (520 particles, neural filaments, flow ribbons and orbital arcs).
- OpenAI-compatible chat adapter for Ollama and hosted providers.
- Local JSON conversation persistence.
- Fish Audio TTS provider adapter.
- Provider registry and assistant orchestration contracts.
- Agent tool registry contracts and system telemetry abstraction.
- Windows GitHub Actions build workflow.

## Technology
- .NET 10 / C#
- WPF desktop shell
- Windows 10/11 x64

## Run locally
Install the .NET 10 SDK on Windows 10/11. Start Ollama and pull a model, or configure another OpenAI-compatible endpoint.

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
Conversation history is stored under `%LOCALAPPDATA%\Wikaar\Capsule\conversations.json`. Provider credentials are read from process environment variables and are not committed. Hosted providers receive the conversation content sent to them; local Ollama can keep inference on-device.

## Fish Audio
`Capsule.Voice.FishAudioProvider` implements Fish Audio `/v1/tts` MP3 synthesis. Configure it with an API key and voice reference ID in application code. It is not yet wired to desktop playback controls.

## Current limitations
- The desktop chat currently uses one configured provider per process.
- Chat requests are non-streaming at this stage.
- Fish Audio synthesis is implemented, but voice playback and microphone capture are not yet integrated in the shell.
- Gemini Live streaming and tool execution are not yet connected to the desktop UI.
- CI build has been added; see the Actions tab for the latest result.

See `docs/ARCHITECTURE.md`, `docs/MIGRATION.md` and `docs/PROVIDER_SETUP.md` for design and implementation notes.
