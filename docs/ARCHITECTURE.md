# Capsule 2.0 — Architecture

## Principles
- Standalone Windows desktop application; legacy Capsule Dock is reference-only.
- Modular boundaries; WPF is confined to the Desktop composition root.
- Local-first operation with optional cloud provider adapters.
- Provider-neutral AI, speech recognition and synthesis interfaces.
- Async operations, cancellation, diagnostics and recoverable failures.
- Credentials stored locally using OS-backed secure storage; never commit secrets.

## Modules
| Project | Responsibility |
|---|---|
| Desktop | WPF shell, views, view models, composition root |
| Core | Domain types, events and cross-module contracts |
| AI | Provider registry, model routing, streaming and tool-call adapters |
| Voice | Audio capture, speech recognition, TTS providers and playback |
| Neural | Neural Core state machine and visualization data |
| Memory | Conversation history and local memory abstractions |
| Agents | Agent loop, tool registry, permissions and orchestration |
| Monitor | CPU/GPU/RAM telemetry and health snapshots |
| Infrastructure | Configuration, persistence, logging and Windows adapters |

## Dependency direction
- Desktop composes all modules.
- Feature modules depend on Core, not on Desktop.
- Agents may depend on AI and Core.
- Infrastructure implements contracts defined by Core and feature modules.
- Core must not depend on WPF, provider SDKs or Infrastructure.

## Runtime flows
Assistant: UI → Agent runtime → AI router → provider → streamed response → UI. Tool calls pass through permission checks.
Voice: capture → recognition → assistant request → response text → TTS → playback. Audio metrics are published separately to Neural.
Neural Core consumes Standby, Listening, Thinking, Speaking and Error states; it never owns AI or audio services.

## Implementation order
1. Core contracts and dependency injection.
2. Isolated Neural Core renderer.
3. AI provider abstractions and streaming.
4. Voice pipeline and Fish Audio adapter.
5. Conversation persistence and settings.
6. Agent tools and permission boundaries.
7. System monitoring and diagnostics.
8. UI, accessibility, packaging and installer.

## Excluded initially
ManagedShell, taskbar replacement, Dock/Launchpad behavior and legacy window-management behavior.
