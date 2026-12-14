# Voice, Wake Word, Languages and PC Control

## Implemented

### Offline speech and wake phrase
- Offline dictation uses NAudio/WASAPI capture and the local Vosk model. Microphone audio stays on the PC in this mode.
- Enable local name detection in Settings → Assistant. Default name is Капсулка. The final recognized phrase must start with the configured name as a whole word. Partial hypotheses and alternate names do not wake the assistant.
- Configure a local Russian model under vosk/model or use the settings download button. The shared cache is under %LOCALAPPDATA%/Capsule/Models.
- Keyboard and Dock shortcuts only open the interface. An ordinary spoken command returns to name detection after the reply. Selecting dictation or a Live session waits up to 20 seconds for the name. A Live session may continue until stopped.
- Commands may use configured cloud services after recognition. Dictation goes into the composer. Text chat does not initialize Vosk.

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
2. With voice disabled, send a typed message without installing Vosk. Enable voice, choose a name and confirm idle background listening.
3. Try a different name, a longer word, a phrase containing the name in the middle and then the correct name followed by a request.
4. After the reply, verify that a second request requires the name. Check mute and unmute. Select dictation and wait 20 seconds in silence. Verify no capture session starts. Retry and speak the name, then dictate and review the draft.
5. Press RU / EN, dictate an English app name, switch back and dictate a Russian sentence with an English proper noun. Add an alias if the recognizer mishears the name.
6. Test "open Discord", "open Steam", "close Discord" and "close it" against the applications installed on that PC.
7. Test **LIVE** with Fish Audio configured; verify a concise butler-style reply is spoken, the Neural Core pulses with the audio, and local Vosk listening resumes.

## Переключение микрофона
Встроенные режимы Dock Voice, диктофон с микрофоном, Desktop Vosk и Gemini Live занимают микрофон по очереди. Если видите «Микрофон занят», остановите указанный режим и повторите запуск. Для Dock Voice отключите голосового помощника в настройках Капсулы. Отключение звука без остановки сохраняет устройство за текущим режимом. Запись только звука компьютера доступна независимо.
