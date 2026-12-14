# Voice, Wake Word, Languages and PC Control

## Implemented

### Offline speech and wake phrase
- Offline dictation uses NAudio/WASAPI capture and the local Vosk model. Microphone audio stays on the PC in this mode.
- The user can start and stop a local wake phrase listener with the **WAKE** button.
- Wake phrase is configurable in Settings (default: `Капсула`). Russian mode also matches Russian acoustic spellings for Latin phrases (for example `Jarvis` matches `джарвис`). The unrestricted Vosk recognizer inspects partial results rather than restricting decoding to a phrase-only grammar.
- Vosk downloads its model on first use and caches it under `%LOCALAPPDATA%\Capsule\Models`; no Windows Speech language pack is needed.
- After the wake phrase is recognized, Capsule opens a 12-second command window and routes dictation into the chat composer. The command is not sent automatically; the user reviews and presses SEND.
- After 12 seconds without another recognized command, the listener returns to wake-phrase mode. The **STOP WAKE** button turns the microphone off.
- Wake-word listening is opt-in in Settings and started manually. It does not silently start on application launch.
- The microphone status reports when WASAPI receives an audio signal and warns if the selected input remains silent. While waiting for the wake phrase it displays Vosk's current partial transcript, making microphone and pronunciation issues visible.

### Russian / English speech
- Settings store primary and secondary speech cultures (default `ru-RU` and `en-US`).
- The **RU / EN** button switches offline dictation between the Russian and English Vosk models.
- Vosk models are cached locally; no Windows speech language pack is required.
- The personal voice dictionary normalizes spoken aliases to canonical names (for example `вандерер = Wanderer`) after dictation.
- Automatic per-utterance language detection and true mixed-language recognition inside a single offline session are not implemented. Use RU / EN to select the model explicitly.
- **LIVE** uses local Vosk input, Codex responses and Fish Audio speech output. It does not require Gemini.

### Windows application control
- `open_application` opens a Start Menu shortcut, file path, or URL using the Windows shell.
- `close_application` requests graceful closure of matching visible application windows; it does not force-kill processes.
- Start Menu shortcut lookup supports natural app names. Browser aliases include common Windows browsers. Conversational references such as "close it" / "закрой это" resolve to the most recently opened target.
- Both OpenAI-compatible/Codex tool calling and Gemini Live can request these tools. Local agent tools must be enabled in Settings.
- Desktop asks for permission before executing each local tool call, including opening or closing applications.

## Runtime validation still required

CI verifies compilation, smoke tests, standalone publishing and artifact upload. It cannot verify the user's microphone, Vosk language models, acoustic environment, installed Start Menu shortcuts, or real app window behavior. Those must be tested on the target Windows PC.

## Known limitations

- Wake phrase recognition uses the selected local Vosk model's partial and final transcripts; it is not a dedicated acoustic wake-word model. Recognition quality depends on the model, microphone and pronunciation.
- Wake phrase and command recognition use the primary culture in wake mode. After wake, commands are dictated with the same recognizer culture. Use the RU / EN button to select the local Vosk model before starting wake mode.
- The offline dictation service loads one local Vosk model per session. It does not perform automatic language identification or guarantee Russian-English code-switching in one utterance.
- Gemini Live is cloud-based and requires a Google API key and internet access. Offline dictation and wake phrase recognition do not require a cloud connection.
- PC control currently covers launching targets and graceful closure of visible windows. It does not automate arbitrary mouse/keyboard sequences or elevated system changes.

## Home-PC acceptance checklist

1. Confirm the selected Windows input microphone is enabled and set as the default recording device.
2. In Capsule Settings, set primary `ru-RU`, secondary `en-US`, enable local wake-word listening, and choose a wake phrase.
3. Press **WAKE**, speak and confirm the status reports microphone signal detected, then say the configured phrase and a short command. Confirm the command appears in the composer and is not sent until SEND is pressed.
4. Wait 12 seconds and confirm the listener returns to wake mode; press STOP WAKE and confirm the microphone stops.
5. Press RU / EN, dictate an English app name, switch back and dictate a Russian sentence with an English proper noun. Add an alias if the recognizer mishears the name.
6. Test "open Discord", "open Steam", "close Discord" and "close it" against the applications installed on that PC.
7. Test **LIVE** with Fish Audio configured; verify a concise butler-style reply is spoken, the Neural Core pulses with the audio, and local Vosk listening resumes.

## Переключение микрофона
Встроенные режимы Dock Voice, диктофон с микрофоном, Desktop Vosk и Gemini Live занимают микрофон по очереди. Если видите «Микрофон занят», остановите указанный режим и повторите запуск. Для Dock Voice отключите голосового помощника в настройках Капсулы. Отключение звука без остановки сохраняет устройство за текущим режимом. Запись только звука компьютера доступна независимо.
