# Provider and voice setup

Capsule's default intelligence provider is Codex App Server. Codex CLI must be installed and signed in with ChatGPT; no Gemini or OpenAI API key is required. Select an OpenAI-compatible provider in **Settings** to use Ollama or another endpoint instead. The visible interface defaults to Russian and can be switched to English; this is separate from the RU/EN offline speech-recognition selector.

## Gemini CLI

Gemini CLI can be selected as a native Capsule chat provider without a Gemini API key. Install and authenticate the official CLI in PowerShell:

```powershell
npm install -g @google/gemini-cli
gemini
```

Complete the sign-in flow in the terminal/browser, then open Capsule **Settings** and set:

- Provider name: `Gemini CLI`
- Model: `gemini-2.5-flash` for fast requests or `gemini-2.5-pro` for complex tasks

Capsule launches Gemini CLI in an isolated working directory under `%LOCALAPPDATA%\\Wikaar\\Capsule\\GeminiCliSession`. The provider uses CLI JSONL output, captures diagnostics, supports cancellation, and resumes the CLI session for follow-up turns. Authentication and Google credentials remain managed by Gemini CLI. The Gemini CLI provider does not expose Capsule's OpenAI-compatible function-call contract; its own CLI capabilities and approval behavior are controlled by Gemini CLI.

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

## Offline microphone dictation

Press **MIC** to start/stop local Vosk speech recognition. NAudio/WASAPI captures the selected Windows input device and Vosk recognizes audio on-device. Russian (`ru-RU`) is the default model; use the RU/EN speech button to switch to English (`en-US`). The selected model downloads on first use and is cached in `%LOCALAPPDATA%\Capsule\Models`; no Windows Speech language pack is needed. In the chat composer, Enter sends and Shift+Enter inserts a line break.

## Codex LIVE voice

Press **LIVE** to start a Codex voice conversation. Vosk recognizes microphone input locally, Codex generates each reply, and Fish Audio synthesizes the spoken response. Configure the Fish Audio key and Voice ID in Settings before starting. This mode does not require Gemini and keeps speech recognition on-device.

## Telemetry

Windows CPU and physical memory are sampled locally. NVIDIA GPU utilization, temperature and VRAM are read from the NVIDIA driver's `nvidia-smi.exe` when it is installed in the standard driver location. On other GPUs, GPU values display as unavailable.
