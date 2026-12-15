# Плагины Capsul Dock

Плагин — обычная библиотека .NET (C#, `net10.0-windows`, WPF). Он может добавить:

- **голосовые команды** (они же работают и в чате с помощником);
- **виджеты** — для рабочего стола и Капс-экрана («Добавить виджет»);
- **инструменты мозга** — Groq, Gemini, Claude или ChatGPT сами решают, когда их вызвать.

## Как поставить

1. Откройте Центр Капсулы → «Плагины» → «Папка плагинов»
   (это `%AppData%\CapsulDock\plugins`).
2. Положите туда **папку** плагина: его DLL и библиотеки, от которых он зависит.
   Одна папка — один плагин.
3. Нажмите «Найти новые» — плагин появится в списке и запустится. Галочкой его можно выключить.

Плагин выполняет свой код с вашими правами — ставьте только те, которым доверяете.

## Как написать

Проект ссылается на `CapsulDock.PluginApi.dll` (лежит рядом с `CapsulDock.exe`), без копирования её к плагину:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="CapsulDock.PluginApi">
      <HintPath>C:\Программы\CapsulDock\CapsulDock.PluginApi.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

В библиотеке — открытый класс с `ICapsulPlugin` и конструктором без параметров:

```csharp
public sealed class MyPlugin : ICapsulPlugin
{
    public string Id => "my-plugin";            // латиницей, не меняется
    public string Name => "Мой плагин";
    public string Description => "Что умеет.";

    public void Start(IPluginHost host)
    {
        // «*» в конце — дальше любые слова, они придут в ctx.Text
        host.AddCommand(new[] { "найди рецепт *" }, async ctx =>
        {
            string answer = await host.AskBrainAsync("Короткий рецепт: " + ctx.Text);
            return answer;   // скажет голосом; "" — «Есть, сэр»; null — не моё, пусть разбирается помощник
        });

        host.AddWidget("hello", "Привет", () => new TextBlock { Text = "Привет!" });
    }

    public void Stop() { }
}
```

Что ещё есть у `IPluginHost`: `SayAsync` (сказать голосом), `Notify` (карточка над глазами дока),
`AddBrainTool` (инструмент для мозга), `DataFolder` (своя папка для настроек), `AssistantName`, `Log`.

### Своя страница в «Центре Капсулы»

Если плагину есть что настраивать, добавьте к классу необязательный интерфейс `ICapsulPluginSettings`.
Тогда в Центре Капсулы → «Плагины» рядом с плагином появится кнопка «Настройки», и его страница откроется
прямо в окне Центра. Старые плагины без этого интерфейса работают как раньше.

```csharp
public sealed class MyPlugin : ICapsulPlugin, ICapsulPluginSettings
{
    // …
    public FrameworkElement CreateSettingsPage() =>
        new StackPanel { Children = { new CheckBox { Content = "Включить что-то" } } };
}
```

Страница создаётся заново при каждом открытии; сохраняйте значения сами (например, в `DataFolder`).
Если `CreateSettingsPage` бросит исключение, Центр покажет текст ошибки вместо страницы.

Готовый пример — [HelloPlugin](HelloPlugin): «сколько дней до Нового года», «подбрось монетку»,
виджет «Время в мире», инструмент мозга `world_time` и своя страница настроек (выбор городов). Собранный пример лежит в релизе Дока
в папке `plugin-samples\HelloPlugin` — его можно сразу скопировать в папку плагинов.

## Synology NAS

[SynologyPlugin](SynologyPlugin) — готовый плагин для своего NAS (DSM 7). В релизе — `plugin-samples\SynologyPlugin`.

- Голосом и в чате: «как там нас», «сколько места на нас», «загрузка нас», «кто в впн», «что с докером»,
  «контейнер valheim», «настрой нас». Мозг понимает и свободные вопросы про NAS (инструмент `synology_status`).
- Виджет «Synology NAS»: процессор, память, сеть, тома с полоской заполнения, VPN, контейнеры (зелёный — работает).
- Карточки: контейнер остановился, свободного места меньше 10%, NAS перестал отвечать.
- Настройка — шестерёнка в виджете: адрес DSM с портом, пользователь, пароль. Нужен пользователь из группы
  administrators **без двухэтапной проверки** (лучше отдельный, только для Дока). Пароль хранится зашифрованным DPAPI.
  Плагин только читает — на NAS ничего не меняет.

Сборка: `dotnet build plugins/HelloPlugin -c Release` → `plugins/HelloPlugin/bin/Release/net10.0-windows/`.
