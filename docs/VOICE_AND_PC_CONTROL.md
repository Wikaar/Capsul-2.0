# Voice, Wake Word, Languages and PC Control

## Implemented

### Offline speech and wake phrase
- Offline dictation uses the installed Windows Speech (SAPI) recognizer. Microphone audio stays on the PC in this mode.
- The user can start and stop a local wake phrase listener with the **WAKE** button.
- Wake phrase is configurable in Settings (default: `Jarvis`). It is compiled into a local SAPI grammar using the selected primary Windows speech culture; no cloud request or separate downloaded acoustic model is used.
- After the wake phrase is recognized, Capsule opens a 12-second command window and routes dictation into the chat composer. The command is not sent automatically; the user reviews and presses SEND.
- After 12 seconds without another recognized command, the listener returns to wake-phrase mode. The **STOP WAKE** button turns the microphone off.
- Wake-word listening is opt-in in Settings and started manually. It does not silently start on application launch.

### Russian / English speech
- Settings store primary and secondary Windows speech cultures (default `ru-RU` and `en-US`).
- The **RU / EN** button switches offline dictation between the configured primary and secondary recognizer cultures.
- The selected culture must exist in Windows Settings → Time & language → Language & region → Speech. Capsule reports installed cultures if a requested recognizer is missing.
- The personal voice dictionary normalizes spoken aliases to canonical names (for example `вандерер = Wanderer`) after dictation.
- Automatic per-utterance language detection and true mixed-language recognition inside a single offline Windows dictation session are not implemented. The auto-detect preference remains visibly disabled; use RU / EN to select the recognizer explicitly.
- Gemini Live is a separate cloud-based duplex voice mode. It sends microphone audio to Google; language behavior depends on the selected Gemini Live model.

### Windows application control
- `open_application` opens a Start Menu shortcut, file path, or URL using the Windows shell.
- `close_application` requests graceful closure of matching visible application windows; it does not force-kill processes.
- Start Menu shortcut lookup supports natural app names. Browser aliases include common Windows browsers. Conversational references such as "close it" / "закрой это" resolve to the most recently opened target.
- Both OpenAI-compatible/Codex tool calling and Gemini Live can request these tools. Local agent tools must be enabled in Settings.
- Opening and closing apps are treated as direct user-intended commands. Other local inspection tools retain explicit confirmation. No arbitrary shell execution or unrestricted system administration is exposed.

## Runtime validation still required

CI verifies compilation, smoke tests, standalone publishing and artifact upload. It cannot verify the user's microphone, Windows speech language packs, acoustic environment, installed Start Menu shortcuts, or real app window behavior. Those must be tested on the target Windows PC.

## Known limitations

- Wake phrase recognition is a constrained SAPI grammar, not a neural wake-word model. Recognition quality depends on the installed Windows speech recognizer, microphone and selected culture.
- Wake phrase and command recognition use the primary culture in wake mode. After wake, commands are dictated with the same recognizer culture. Use the RU / EN button to change the offline recognizer culture before starting wake mode.
- The offline dictation service uses one Windows recognizer per session. It does not perform automatic language identification or guarantee Russian-English code-switching in one utterance.
- Gemini Live is cloud-based and requires a Google API key and internet access. Offline dictation and wake phrase recognition do not require a cloud connection.
- PC control currently covers launching targets and graceful closure of visible windows. It does not automate arbitrary mouse/keyboard sequences or elevated system changes.

## Home-PC acceptance checklist

1. Install Russian and English Speech language components in Windows.
2. In Capsule Settings, set primary `ru-RU`, secondary `en-US`, enable local wake-word listening, and choose a wake phrase.
3. Press **WAKE**, say the configured phrase, then speak a short command. Confirm the command appears in the composer and is not sent until SEND is pressed.
4. Wait 12 seconds and confirm the listener returns to wake mode; press STOP WAKE and confirm the microphone stops.
5. Press RU / EN, dictate an English app name, switch back and dictate a Russian sentence with an English proper noun. Add an alias if the recognizer mishears the name.
6. Test "open Discord", "open Steam", "close Discord" and "close it" against the applications installed on that PC.
7. Test Gemini Live separately if cloud audio is acceptable; microphone audio is sent to Google in that mode.
