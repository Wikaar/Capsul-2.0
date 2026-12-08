# Provider and voice setup

Capsule's default intelligence provider is Codex App Server. Codex CLI must be installed and signed in with ChatGPT; no Gemini or OpenAI API key is required. Select an OpenAI-compatible provider in **Settings** to use Ollama or another endpoint instead. The visible interface defaults to Russian and can be switched to English; this is separate from the RU/EN offline speech-recognition selector.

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

OpenAI-compatible function calling is enabled for the local read-only tool set. The model can request local time, app/runtime information or CPU/RAM/GPU telemetry. Capsule asks for explicit approval before every tool execution. Arbitrary shell execution, file deletion and unrestricted system access are not exposed. The **SETTINGS** window includes an **Enable local agent tools** checkbox. Turn it off for endpoints or models that do not support OpenAI-compatible function calling; the setting applies to text chat and Gemini Live.

Hosted providers may receive conversation content. Use a local endpoint when conversations must remain on the device.

## Fish Audio output

`Capsule.Voice.FishAudioProvider` implements the Fish Audio `/v1/tts` MP3 synthesis request. Enter the key, voice ID/share URL, model, latency and speed in **Settings → Fish Audio**. The key is encrypted for the signed-in Windows account with DPAPI before it is saved. Environment variables remain supported as overrides:

```powershell
$env:FISH_AUDIO_API_KEY = 'your-api-key'
$env:FISH_AUDIO_VOICE_ID = 'your-voice-reference-id'
$env:FISH_AUDIO_MODEL = 's2.1-pro-free'
$env:FISH_AUDIO_LATENCY = 'balanced'  # balanced, low or normal
$env:FISH_AUDIO_SPEED = '1.0'        # 0.5–2.0
```

After an assistant reply, use **VOICE** to synthesize and play the response. Press **STOP** to end playback. The settings file stores only the encrypted credential; it is not committed to source control. This path is non-streaming MP3 TTS.

## Offline Windows microphone dictation

Press **MIC** to start/stop local Windows Speech recognition. Recognized text is inserted into the composer; review it and press **SEND**. It requires a Windows Speech language pack. The default recognizer culture is `ru-RU`; set `CAPSULE_SPEECH_CULTURE` to another installed culture such as `de-DE` if needed.

## Gemini Live duplex voice

Set the Google API key and, optionally, the model before launch:

```powershell
$env:GEMINI_API_KEY = 'your-gemini-api-key'
$env:GEMINI_LIVE_MODEL = 'models/gemini-4-live'
```

Press **LIVE** to stream 16 kHz mono PCM microphone audio to Gemini Live and play 24 kHz mono PCM responses. User and assistant transcripts are saved to conversation history. The last conversation turns are included as session context. Read-only local tools are declared to Gemini Live and require a confirmation prompt before execution. Press **STOP LIVE** to disconnect.

Gemini Live sends microphone audio to Google's service. Use headphones to reduce acoustic echo. The desktop currently uses a standard API key for local development; Google recommends ephemeral tokens for production client-to-server deployments. See the [Gemini Live WebSocket guide](https://ai.google.dev/gemini-api/docs/live-api/get-started-websocket) for protocol and authentication details.

## Telemetry

Windows CPU and physical memory are sampled locally. NVIDIA GPU utilization, temperature and VRAM are read from the NVIDIA driver's `nvidia-smi.exe` when it is installed in the standard driver location. On other GPUs, GPU values display as unavailable.
