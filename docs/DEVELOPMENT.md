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
