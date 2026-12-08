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
- Agent tool registry contracts and permission-ready execution foundation.
- Live Windows CPU and physical RAM telemetry in the Neural Core footer.
- Offline microphone speech-to-text through the installed Windows Speech recognizer.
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

## Offline microphone input
Press **MIC** to start or stop Windows speech recognition. Recognized text is inserted into the chat composer; review it and press **SEND**. Recognition runs locally through a Windows Speech language pack and does not send microphone audio to a cloud service. The preferred culture defaults to Russian (`ru-RU`); override it before launch with `$env:CAPSULE_SPEECH_CULTURE = 'de-DE'` or another installed recognizer culture. If Windows has no matching speech recognizer installed, Capsule reports the available setup issue rather than silently uploading audio.

## Current limitations
- The desktop chat currently uses one configured OpenAI-compatible provider at a time; switch it in Settings.
- Chat requests and Fish Audio synthesis are non-streaming.
- Microphone input currently uses Windows offline dictation; Gemini Live bidirectional audio is not yet integrated.
- Fish Audio is output-only TTS; interruption/barge-in and streaming synthesis are not yet implemented.
- Agent tool contracts exist, but safe built-in tools, model tool-calling loops and per-action permission prompts are not yet connected to the desktop UI.
- Windows CPU and physical RAM are monitored; GPU telemetry is not yet implemented.
- CI build, smoke tests and standalone Windows x64 packaging run in GitHub Actions; see the Actions tab for the latest result.

See `docs/ARCHITECTURE.md`, `docs/MIGRATION.md` and `docs/PROVIDER_SETUP.md` for design and implementation notes.
