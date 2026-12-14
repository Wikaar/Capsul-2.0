# Первичный обзор
|Приоритет|Файл|Причина и эффект|Мера и проверка|
|---|---|---|---|
|High|Dock/src/CapsulDock/Capsul/Services/UpdateService.cs|Канал обновлений другой программы может заменить сборку|Изолировать канал, проверить ссылки|
|High|.github/workflows/release.yml|Тег запускает публикацию Desktop|Убрать автоматический запуск, проверить YAML|
|Medium|src/Capsule.Desktop/App.xaml|Два Application и независимые ресурсы|Перенести кисти в хост, проверить Windows|
|Medium|Dock/src/CapsulDock/CapsulDock.csproj|fxc зависит от Windows SDK|Проверять шейдер на Windows runner|
|High|src/Capsule.Desktop/MainWindow.xaml.cs|Исключение для открытия и закрытия программ из диалога подтверждения|Убрано в обоих обработчиках, сборка Desktop успешна, нужен UI-тест|
|Medium|там же|После закрытия окна мог повторно запуститься таймер|Добавлены проверка состояния и отписка, нужен тест закрытия при загрузке|
|Medium|там же|CS0649, Gemini Live не подключался|Отдельная кнопка с согласием, CS0649 устранено, сеанс не проверен|
|Low|Dock/tests/CapsulDock.Tests/SettingsFileTests.cs|xUnit2029, косвенная проверка отсутствия|Assert.DoesNotContain, тесты прошли|

Канал обновлений проверен четырьмя тестами выбора URL. Workflow публикации перемещён в docs с расширением disabled. Ограничение fxc остаётся. Обзор выборочный, оценка Critical по всему коду не выполнена.
