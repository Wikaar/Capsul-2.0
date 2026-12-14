# Windows x64
Установите SDK .NET 10, Windows SDK с x64 fxc.exe, PowerShell и WebView2 Runtime. В корне выполните

```powershell
dotnet restore Capsule.slnx
dotnet build Capsule.slnx -c Debug
dotnet build Capsule.slnx -c Release
dotnet test Dock/tests/CapsulDock.Tests -c Release
dotnet run --project tests/Capsule.SmokeTests -c Release
dotnet publish Dock/src/CapsulDock -c Release -r win-x64 --self-contained true -o artifacts
dotnet publish Dock/src/CapsulSensors -c Release -r win-x64 --self-contained true -o artifacts/sensors
.\artifacts\CapsulDock.exe
```

В трее откройте Neural Core. Для Gemini Live задайте GEMINI_API_KEY и GEMINI_LIVE_MODEL в окружении процесса до запуска. Кнопка Gemini Live запрашивает согласие на передачу звука. LIVE относится к Codex. См. PROVIDER_SETUP.md. Плагины собираются отдельно и автоматически в пакет не устанавливаются.
