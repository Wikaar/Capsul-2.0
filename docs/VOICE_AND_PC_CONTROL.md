# Voice, Wake Word, Languages and PC Control

This document records the implementation scope for the next Capsule milestone. It deliberately distinguishes implemented code from planned hardware-dependent behavior.

## Current verified baseline

- Windows dictation is implemented through the installed Windows Speech recognizer.
- The current service selects one recognizer culture per session (defaults to `ru-RU`).
- Fish Audio provides output TTS; Gemini Live is a separate cloud duplex voice mode.
- The agent tool registry currently exposes read-only time, system telemetry and app information tools.
- There is no always-on wake-word detector or general Windows application control in the current baseline.

## Work added in this branch

- `VoiceLanguageProfile`: persisted-contract candidate for primary/secondary cultures, auto-detection preference and mixed-language intent.
- `WakeWordProfile`: profile metadata for user-named wake words. A display name is not itself an acoustic model; a model must be trained/provided and validated.
- `PersonalVoiceDictionary`: case-insensitive, longest-first phrase normalization for names such as Discord servers, applications and projects.

## Required runtime integration

1. Add settings UI for primary/secondary speech languages and personal dictionary CRUD.
2. Select or orchestrate speech recognizers based on installed Windows language packs. True code-switching inside one utterance requires a recognizer/model that supports it; two separate language recognizers do not guarantee mixed-language accuracy.
3. Add a local wake-word engine with a model lifecycle (create/import, validate, enable/disable, sensitivity, microphone test). Arbitrary user-entered text cannot be treated as a working wake word until an acoustic model exists.
4. Add a Windows app-control service using explicit application discovery and process/window APIs. Start with open/activate/close-main-window actions and report failures. Do not equate closing a window with forcibly terminating a process.
5. Add explicit per-action confirmation for destructive or system-wide changes, plus audit logging.
6. Add unit/integration tests and validate against a real Windows microphone and installed language packs.

## Acceptance tests for the home-PC session

- Russian-only command is transcribed correctly.
- English-only app/server name is preserved in a Russian sentence.
- A mixed Russian/English command is tested; unsupported code-switching is reported rather than silently guessed.
- Dictionary maps a spoken alias to the exact canonical Discord server/project name.
- Wake word only activates when a valid acoustic model is installed and enabled.
- Open/activate and close-window commands report the actual process/window result.
- Codex receives a structured intent/action request, not raw guessed shell text.

## Implemented in the current feature branch

- Added `WindowsApplicationControl` with shell-based launch of an app/file/URL and graceful close requests for matching visible windows.
- Registered `open_application` and `close_application` as agent tools. The assistant can request these through its tool-calling interface when local agent tools are enabled.
- Added Settings fields for a custom wake-word display name, primary and secondary speech cultures, auto-detection preference, and alias dictionary. Wake-word activation and automatic language detection controls are visibly disabled until their runtime engines are integrated.
- Connected the alias dictionary to the offline Windows transcription callback.
- Added a smoke test for Russian spoken aliases mapping to canonical English Discord/server names.

## Remaining integration gaps

- Wake-word settings are profile/preferences only; there is still no acoustic wake-word detector, training workflow or always-on microphone loop.
- The current Windows speech input still instantiates one installed recognizer per session. Secondary culture and auto-detect are stored but not yet used to orchestrate recognizers; true mixed-language transcription is not guaranteed.
- Application launch and graceful window close are implemented as agent tools. Start Menu shortcut lookup and conversational references ("close it"/"закрой это") are supported; browser aliases cover common Windows browsers. Validate against installed applications and Windows packaging on the user's PC.
