# Legacy capability migration

The legacy Wikaar/Capsul-Dock repository is a reference source only. Do not copy its Dock shell or modify that repository during Capsule 2.0 development.

| Legacy capability | New destination | Migration note |
|---|---|---|
| Neural Core WPF renderer | Neural + Desktop | Preserve visual quality and states; remove global App coupling |
| AI provider router | AI | Rebuild behind provider-neutral interfaces |
| Gemini Live | Voice / AI | Isolate transport and streaming lifecycle |
| Fish Audio TTS | Voice | Configurable endpoint/model/voice; cancellation and fallback |
| Speech recognition | Voice | Provider abstraction; retain offline option |
| Conversation/settings | Memory + Infrastructure | Define schemas and migrations |
| Tool calling | Agents | Registry, permissions, cancellation and audit trail |
| Hardware monitoring | Monitor | Keep hardware library behind an adapter |

## Excluded unless separately approved
ManagedShell, Windows taskbar replacement, Dock/Launchpad and legacy window-management behavior.

## Porting rules
1. Inspect each legacy component before porting.
2. Reuse useful algorithms and visual behavior, not global state or hidden dependencies.
3. Keep provider secrets out of source control.
4. Add tests for state transitions, cancellation, provider failures and serialization.
5. Track parity gaps here.
