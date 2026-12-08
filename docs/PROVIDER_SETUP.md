# Provider setup

## OpenAI-compatible endpoints

The desktop app reads its default provider configuration from `%LOCALAPPDATA%\\Wikaar\\Capsule\\settings.json`. Open **SETTINGS** in the application to change provider name, endpoint and model. Environment variables override the saved values when present:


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

`Capsule.Voice.FishAudioProvider` implements the Fish Audio `/v1/tts` MP3 synthesis request. Set `FISH_AUDIO_API_KEY` and `FISH_AUDIO_VOICE_ID` in the process environment before launching the app. After an assistant reply, use the **VOICE** button to synthesize and play the response. Press **STOP** to end playback. Credentials are not saved to the settings file or source control.

## Current limitations

- Desktop chat uses one active provider at a time; the provider can be changed in Settings.
- Fish Audio output playback is integrated; microphone capture, speech recognition and Gemini Live are not yet integrated.
- Gemini Live requires a separate authenticated WebSocket session and is not represented as available until implemented and tested.