# Первичный обзор
|Приоритет|Файл|Причина и эффект|Мера и проверка|
|---|---|---|---|
|High|Dock/src/CapsulDock/Capsul/Services/UpdateService.cs|Канал обновлений другой программы может заменить сборку|Изолировать канал, проверить ссылки|
|High|.github/workflows/release.yml|Тег запускает публикацию Desktop|Убрать автоматический запуск, проверить YAML|
|Medium|src/Capsule.Desktop/App.xaml|Два Application и независимые ресурсы|Перенести кисти в хост, проверить Windows|
|Medium|Dock/src/CapsulDock/CapsulDock.csproj|fxc зависит от Windows SDK|Проверять шейдер на Windows runner|
