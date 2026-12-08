# Capsule 2.0

A standalone Windows desktop AI assistant built as a modular .NET 10 application.

> Capsule 2.0 is a clean, independent application. The legacy `Capsul-Dock` repository remains untouched and is used only as a reference for selected capabilities.

## Implemented foundation
- WPF desktop shell with a procedural Neural Core (520 particles, neural filaments, flow ribbons and orbital arcs).
- OpenAI-compatible chat adapter for Ollama and hosted providers.
- Local JSON conversation persistence.
- Fish Audio TTS synthesis wired to desktop MP3 playback (requires environment credentials).
- In-app provider settings persisted locally; secrets remain in environment variables.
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

## Fish Audio voice playback
Set these environment variables before launching Capsule:

```powershell
$env:FISH_AUDIO_API_KEY = 'your-fish-audio-api-key'
$env:FISH_AUDIO_VOICE_ID = 'your-voice-reference-id'
```

Restart Capsule. After an assistant reply, press **VOICE** to synthesize and play it; press **STOP** to stop playback. Fish Audio credentials are never stored in the settings file. The endpoint currently uses non-streaming MP3 synthesis.

## Current limitations
- The desktop chat currently uses one configured provider at a time; switch it in Settings.
- Chat requests are non-streaming at this stage.
- Fish Audio playback is output-only; microphone capture, speech recognition and Gemini Live are not yet integrated.
- Agent tool contracts exist, but executable tools and permission prompts are not yet connected to the desktop UI.
- System telemetry abstractions exist; live CPU/GPU/RAM dashboards are not yet wired into the shell.
- CI build has been added; see the Actions tab for the latest result.

See `docs/ARCHITECTURE.md`, `docs/MIGRATION.md` and `docs/PROVIDER_SETUP.md` for design and implementation notes.
