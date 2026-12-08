# Capsule 2.0 — Architecture

## Principles
- Standalone Windows desktop application; legacy Capsule Dock is reference-only and remains untouched.
- Modular boundaries; WPF is confined to the Desktop composition root.
- Local-first operation with optional hosted provider adapters.
- Provider-neutral chat and speech contracts.
- Async operations, bounded timeouts, diagnostics and recoverable failures.
- API credentials are supplied through process environment variables and are not written to the settings JSON. OS-backed credential storage is a future improvement.

## Modules

| Project | Responsibility |
|---|---|
| Desktop | WPF shell, composition root, chat UI, tool approval prompts and audio playback |
| Core | Chat, state, speech and tool-call contracts |
| AI | OpenAI-compatible provider, provider registry and function-call serialization |
| Voice | Fish Audio TTS, NAudio/WASAPI microphone capture, local Vosk recognition and wake-word activation |
| Neural | Neural Core animation and assistant-state visualization |
| Memory | Local JSON conversation persistence, including tool-call history |
| Agents | Agent tool registry and execution contracts |
| Monitor | Windows CPU/physical RAM telemetry and optional NVIDIA GPU/VRAM/temperature telemetry |
| Infrastructure | Local application data paths |

## Dependency direction
- Desktop composes all modules.
- Feature modules depend on Core, not on Desktop.
- Core does not depend on WPF or provider SDKs.
- Voice and Monitor provide Windows-specific adapters; the desktop project is Windows-only.

## Runtime flows

**Text assistant:** UI → OpenAI-compatible provider → response. Function calls are serialized through the provider adapter; the Desktop allow-list and user confirmation gate execute local tools and append tool results to the conversation.

**Offline dictation:** Windows microphone → NAudio/WASAPI → mono 16 kHz PCM → local Vosk model → composer text → user presses Send → text assistant.

**Wake word:** WASAPI microphone → Vosk grammar constrained to the configured phrase → local activation → full Vosk dictation for the command window. Models are downloaded during startup initialization or first voice use and cached under `%LOCALAPPDATA%\Capsule\Models`; `CAPSULE_VOSK_MODEL_PATH` can point at an existing model folder.

**Gemini Live:** 16 kHz mono PCM microphone capture → Gemini Live WebSocket → 24 kHz mono PCM playback. Input/output transcripts are appended to local conversation history. Gemini Live function calls pass through the same read-only allow-list and explicit approval prompt.

**Fish Audio:** latest assistant response → Fish Audio HTTP synthesis → MP3 playback through NAudio. This is non-streaming output-only TTS.

**Telemetry:** Windows kernel/system memory APIs provide CPU and physical RAM data; NVIDIA `nvidia-smi` is queried when found in standard driver locations. Telemetry updates the Neural Core footer and is available to approved local tools.

Neural Core consumes Standby, Listening, Thinking, Speaking and Error states; it never owns AI or audio services.

## Current limitations
- Text chat and Fish Audio synthesis are non-streaming.
- Fish Audio does not provide microphone input; offline Windows dictation and Gemini Live are separate modes.
- Gemini Live uses a standard API key for local development. Production client-to-server deployments should use ephemeral tokens.
- NVIDIA metrics require the NVIDIA driver utility; other GPUs display unavailable values.
- Only read-only local agent tools are exposed. Arbitrary command execution, file mutation and unrestricted system access are deliberately excluded.
- End-to-end audio device and cloud credential testing must be performed on the target Windows PC; CI validates compile, smoke tests and packaging.

## Excluded
ManagedShell, taskbar replacement, Dock/Launchpad behavior and legacy window-management behavior.

