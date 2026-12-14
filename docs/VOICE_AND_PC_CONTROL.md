# Voice, Wake Word, Languages and PC Control

## Implemented

### Offline speech and wake phrase
- Offline dictation uses NAudio/WASAPI capture and the local Vosk model. Microphone audio stays on the PC in this mode.
- The user turns the name listener on and off with the **WAKE** (RU: **ПО ИМЕНИ**) button. The choice is saved: if it was on when Capsule closed, it resumes on the next launch.
- Wake phrase is configurable in Settings (default: `Капсула`). Matching tolerates the inflections and splits Vosk produces (`капсулу`, `капсуле`, `кап сула`) by comparing words with a small edit distance. Russian mode also matches Russian acoustic spellings for Latin phrases (`Jarvis` matches `джарвис`); English mode matches the Latin form of a Cyrillic name (`Капсула` matches `capsule` / `kapsula`). The unrestricted Vosk recognizer inspects partial results rather than restricting decoding to a phrase-only grammar.
- Vosk downloads its model on first use and caches it under `%LOCALAPPDATA%\Capsule\Models`; no Windows Speech language pack is needed.
- When the name is recognized Capsule plays a short system sound and opens a 12-second command window. The command (spoken in the same sentence or after a pause) is sent to the assistant automatically; the answer is read aloud with Fish Audio when it is configured. Listening pauses while Capsule thinks and speaks, so it does not hear itself, then resumes waiting for the name. Each command needs the name again.
- After 12 seconds without a command, the listener returns to waiting for the name. Pressing the button again turns the microphone off.
- Wake-word listening is opt-in: it only runs after the user pressed WAKE (or enabled it in Settings), and it stays on until turned off.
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
- Opening and closing apps are treated as direct user-intended commands. Other local inspection tools retain explicit confirmation. No arbitrary shell execution or unrestricted system administration is exposed.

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
3. Press **WAKE**, speak and confirm the status reports microphone signal detected, then say the configured phrase and a short command. Confirm the sound plays, the command is sent and answered (aloud with Fish Audio), and the listener then waits for the name again.
4. Say only the name, wait 12 seconds and confirm the listener returns to waiting for the name; press the button again and confirm the microphone stops. Restart Capsule and confirm the listener resumes if it was left on.
5. Press RU / EN, dictate an English app name, switch back and dictate a Russian sentence with an English proper noun. Add an alias if the recognizer mishears the name.
6. Test "open Discord", "open Steam", "close Discord" and "close it" against the applications installed on that PC.
7. Test **LIVE** with Fish Audio configured; verify a concise butler-style reply is spoken, the Neural Core pulses with the audio, and local Vosk listening resumes.
