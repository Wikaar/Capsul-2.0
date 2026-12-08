# Provider setup

## OpenAI-compatible endpoints

The desktop app reads provider configuration from process environment variables:

- `CAPSULE_AI_BASE_URL` — API root, e.g. `http://localhost:11434/v1`
- `CAPSULE_AI_MODEL` — model identifier, e.g. `qwen2.5:7b`
- `CAPSULE_AI_PROVIDER` — display name
- `CAPSULE_AI_API_KEY` — optional bearer token for hosted services

Example for local Ollama in PowerShell:

```powershell
$env:CAPSULE_AI_BASE_URL = 'http://localhost:11434/v1'
$env:CAPSULE_AI_MODEL = 'qwen2.5:7b'
$env:CAPSULE_AI_PROVIDER = 'Ollama'
```

Hosted providers may receive the conversation content. Use a local endpoint when conversations must remain on the device.

## Fish Audio

`Capsule.Voice.FishAudioProvider` implements the Fish Audio `/v1/tts` MP3 synthesis request. Supply an API key and a voice reference ID at construction time. Credentials must remain outside source control.

## Current limitations

- Desktop chat currently uses one configured provider per process; the registry/orchestrator are module-level building blocks.
- The Fish Audio adapter is implemented but is not yet wired to desktop playback controls.
- Gemini Live microphone streaming and speech playback are not yet integrated in the desktop shell.