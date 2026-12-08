# Capsule 2.0

A standalone Windows desktop AI assistant built as a modular .NET 10 application.

> Capsule 2.0 is a clean, independent application. The legacy `Capsul-Dock` repository remains untouched and is used only as a reference for selected capabilities.

## Goals

- A visual Neural Core with clear assistant states and audio-reactive animation.
- Pluggable AI providers and tool/agent orchestration.
- Low-latency voice input and output, including Fish Audio integration.
- Local-first settings and memory, with explicit controls over external services.
- System telemetry and diagnostics.
- A maintainable modular architecture with a polished desktop experience.

## Technology baseline

- .NET 10
- WPF desktop shell
- C# with nullable reference types and implicit usings
- Windows 10/11 x64

## Repository layout

```text
src/
  Capsule.Desktop/       WPF application and composition root
  Capsule.Core/          Shared contracts and domain primitives
  Capsule.AI/             Provider routing and model integration
  Capsule.Voice/          Speech recognition and text-to-speech
  Capsule.Neural/         Neural Core state and visualization contracts
  Capsule.Memory/         Conversation and local memory abstractions
  Capsule.Agents/         Agent runtime and tool orchestration
  Capsule.Monitor/        System telemetry
  Capsule.Infrastructure/ Persistence, configuration and platform adapters
docs/
  ARCHITECTURE.md
  DESIGN_SYSTEM.md
  MIGRATION.md
```

## Build

Open `Capsule.sln` in Visual Studio 2026 or build from a Windows machine with the .NET 10 SDK:

```powershell
dotnet restore .\Capsule.sln
dotnet build .\Capsule.sln -c Debug
dotnet run --project .\src\Capsule.Desktop\Capsule.Desktop.csproj
```

The initial scaffold establishes boundaries and contracts. Provider credentials and machine-specific settings must be configured locally and must never be committed.
