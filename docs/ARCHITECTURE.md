# Capsule 2.0 — Architecture

## Principles
- Standalone Windows desktop application; legacy Capsule Dock is reference-only and remains untouched.
- Modular boundaries; WPF is confined to the Desktop composition root.
- Local-first operation with optional hosted provider adapters.
- Provider-neutral chat and speech contracts.
- Async operations, bounded timeouts, diagnostics and recoverable failures.
- Chat-provider API keys are supplied through process environment variables and are not written to the settings JSON. The Fish Audio key saved in Settings is encrypted with Windows DPAPI for the current Windows user (`WindowsSecretProtector`). Codex and Gemini CLI keep their own sign-in; Capsule never reads their tokens.

## Modules

| Project | Responsibility |
|---|---|
| Desktop | WPF shell, composition root, chat UI, tool approval prompts and audio playback |
| Core | Chat, state, speech and tool-call contracts |
| AI | OpenAI-compatible provider, Codex App Server bridge, Gemini CLI provider, provider registry and function-call serialization |
| Voice | Fish Audio TTS, NAudio/WASAPI microphone capture, local Vosk recognition, wake-word activation and an experimental Gemini Live voice bridge (not wired into the UI) |
| Neural | Neural Core animation and assistant-state visualization |
| Memory | Local JSON conversation persistence, including tool-call history |
| Agents | Agent tool registry and execution contracts |
| Monitor | Windows CPU/physical RAM telemetry and optional NVIDIA GPU/VRAM/temperature telemetry |
| Infrastructure | Local application data paths and Windows DPAPI secret protection |

## Dependency direction
- Desktop composes all modules.
- Feature modules depend on Core, not on Desktop.
- Core does not depend on WPF or provider SDKs.
- Voice and Monitor provide Windows-specific adapters; the desktop project is Windows-only.

## Runtime flows

**Text assistant:** UI → OpenAI-compatible provider → response. Function calls are serialized through the provider adapter; the Desktop allow-list and user confirmation gate execute local tools and append tool results to the conversation.

**Offline dictation:** Windows microphone → NAudio/WASAPI → mono 16 kHz PCM → local Vosk model → composer text → user presses Send → text assistant.

**Wake word:** WASAPI microphone → continuous local Vosk recognition → partial transcript phrase match → command capture. Keeping the recognizer unrestricted preserves speech spoken immediately after the wake phrase. Models are downloaded on first use and cached under `%LOCALAPPDATA%\Capsule\Models`; `CAPSULE_VOSK_MODEL_PATH` can point at an existing model folder.

**Codex LIVE:** Windows microphone → NAudio/WASAPI → local Vosk recognition → Codex text response → Fish Audio synthesis → measured MP3 playback through NAudio. Audio peak data drives the Neural Core pulse while speech plays. The assistant persona is a concise digital butler; microphone audio remains local.

**Fish Audio:** latest assistant response → Fish Audio HTTP synthesis → MP3 playback through NAudio. This is non-streaming output-only TTS.

**Telemetry:** Windows kernel/system memory APIs provide CPU and physical RAM data; NVIDIA `nvidia-smi` is queried when found in standard driver locations. Telemetry updates the Neural Core footer and is available to approved local tools.

Neural Core consumes Standby, Listening, Thinking, Speaking and Error states; it never owns AI or audio services.

## Current limitations
- Text chat and Fish Audio synthesis are non-streaming.
- Fish Audio provides speech output; microphone input is handled separately by local Vosk recognition.
- Vosk partial recognition may produce transcription mistakes; the WAKE status shows the text it currently hears so input selection and phrase pronunciation can be diagnosed.
- NVIDIA metrics require the NVIDIA driver utility; other GPUs display unavailable values.
- Only read-only local agent tools are exposed. Arbitrary command execution, file mutation and unrestricted system access are deliberately excluded.
- End-to-end audio device and cloud credential testing must be performed on the target Windows PC; CI validates compile, smoke tests and packaging.

## Excluded
ManagedShell, taskbar replacement, Dock/Launchpad behavior and legacy window-management behavior.

