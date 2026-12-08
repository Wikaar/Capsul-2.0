# Development

## Prerequisites
- Windows 10/11 x64
- .NET 10 SDK
- Visual Studio with .NET desktop development workload, or compatible editor

## Commands
```powershell
dotnet restore .\Capsule.slnx
dotnet build .\Capsule.slnx
dotnet run --project .\src\Capsule.Desktop\Capsule.Desktop.csproj
```

Use async APIs for I/O, pass CancellationToken through service boundaries, keep UI-thread work short, and isolate external providers behind interfaces. Never commit secrets or machine-specific configuration.

## Encoding, localization and secrets
Source and documentation files use UTF-8. Conversation JSON is emitted as readable UTF-8 so Russian text remains visible in files and round-trips through the store. The desktop starts in Russian and offers English through the interface-language toggle; speech-recognizer culture remains a separate RU/EN setting.

Fish Audio credentials are protected with Windows DPAPI (`CurrentUser`) before settings are written. Do not log decrypted credentials or include them in diagnostic output. The smoke-test project covers Cyrillic/emoji persistence, DPAPI round trips, Fish Audio parsing and provider behavior.

## GitHub Actions
Pull requests run the Windows build workflow: restore, Release build, smoke tests and self-contained `win-x64` publish. Pushing the free `2.0.0` tag runs the release workflow, which repeats those checks and creates the GitHub Release only after all pass. It attaches `Capsule-2.0.0-win-x64.zip`.
