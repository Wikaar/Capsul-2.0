using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;
using CapsulDock.Services.EWeLink;

namespace CapsulDock.Views;

/// <summary>
/// Умный дом eWeLink: своё приложение разработчика (APPID и секрет с dev.ewelink.cc), вход через страницу eWeLink
/// в браузере, список устройств с кнопками «Вкл/Выкл», разрешение мозгу управлять устройствами.
/// </summary>
public sealed class EWeLinkPage : ContentControl
{
    private static EWeLinkService Svc => EWeLinkService.Instance;

    private readonly StackPanel _devices = new();
    private readonly TextBlock _status = UI.Hint("");
    private readonly WrapPanel _accountButtons = new();

    public EWeLinkPage()
    {
        var p = new StackPanel();
        var b = new Blocks(p);
        EWeLinkSettings s = Svc.Settings;

        // ---------- приложение ----------
        b.Section("Приложение eWeLink");
        b.Add(UI.Hint("Один раз: войдите на dev.ewelink.cc тем же аккаунтом, что в приложении eWeLink, создайте приложение " +
                               "(роль Standard, бесплатно) и впишите в нём адрес возврата (Redirect URL) — строку ниже. " +
                               "Потом скопируйте сюда APPID и APP SECRET."));
        b.Add(UI.Button("Открыть dev.ewelink.cc", () => WikarIsland.Services.ShellHelper.Open("https://dev.ewelink.cc/"), left: true));

        var appId = new TextBox { Style = UI.BoxStyle, Text = s.AppId, Width = 260 };
        PasswordBox secret = UI.Password();
        secret.Width = 260;
        var port = new TextBox { Style = UI.BoxStyle, Text = s.Port.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var redirect = new TextBox
        {
            Style = UI.BoxStyle,
            Text = s.RedirectUrl,
            Width = 260,
            IsReadOnly = true,
        };
        port.TextChanged += (_, _) =>
            redirect.Text = int.TryParse(port.Text, out int pp) && pp is > 1024 and < 65536 ? $"http://127.0.0.1:{pp}/ewelink" : "порт 1025–65535";
        b.Add(UI.Row("APPID", appId, null));
        b.Add(UI.Row("APP SECRET", secret, null));
        var secretNote = UI.Hint(s.AppSecretProtected.Length > 0 ? "Секрет сохранён (зашифрован). Пустое поле — оставить прежний." : "");
        secretNote.Margin = new Thickness(130, 0, 0, 4);
        b.Add(secretNote);
        b.Add(UI.Row("Адрес возврата", redirect, UI.Button("Копировать", () =>
        {
            try { Clipboard.SetText(redirect.Text); }
            catch (Exception ex) { Log.Error(ex); }
        })));
        b.Add(UI.Row("Порт", port, null));

        // ---------- вход ----------
        b.Section("Аккаунт");
        b.Add(_status);
        _accountButtons.Margin = new Thickness(0, 6, 0, 0);
        _accountButtons.Children.Add(UI.Button("Сохранить и войти через eWeLink", async () =>
        {
            int.TryParse(port.Text, out int pp);
            Svc.SaveApp(appId.Text, secret.Password, pp);
            secret.Clear();
            secretNote.Text = Svc.Settings.AppSecretProtected.Length > 0 ? "Секрет сохранён (зашифрован). Пустое поле — оставить прежний." : "";
            redirect.Text = Svc.Settings.RedirectUrl;
            _status.Text = "Открылась страница eWeLink в браузере — войдите там. Жду ответа…";
            string? err = await Svc.SignInAsync();
            Render();
            if (err != null) _status.Text = err;
        }, left: true));
        _accountButtons.Children.Add(UI.Button("Выйти", () =>
        {
            Svc.SignOut();
            Render();
        }, left: true));
        b.Add(_accountButtons);
        b.Add(UI.Hint("Пароль eWeLink вводится только на странице eWeLink — Док его не видит. Секрет приложения и токены входа " +
                               "хранятся зашифрованными для вашей учётной записи Windows (" + EWeLinkSettings.FilePath + ")."));

        // ---------- помощник ----------
        b.Section("Голосом");
        b.Add(UI.Hint("«Включи свет на кухне», «выключи чайник», «погаси весь свет», «выключи все устройства», «горит ли бра», " +
                               "«что включено». Названия — как в приложении eWeLink; каналы многоканальных реле — по их подписям."));
        b.Add(UI.Check("Мозг помощника может включать и выключать устройства (Gemini Live, Groq, Claude, ChatGPT)", s.BrainControl, v =>
        {
            Svc.Settings.BrainControl = v;
            Svc.Settings.Save();
        }));
        b.Add(UI.Hint("Нужно для Gemini Live — там команды слышит мозг. Выключите, если не хотите, чтобы мозг переключал устройства сам: " +
                               "быстрые фразы «включи …» продолжат работать, а мозг сможет только смотреть состояние."));

        // ---------- устройства ----------
        b.Section("Устройства");
        b.Add(_devices);
        b.Add(UI.Button("Обновить список", async () =>
        {
            await Svc.RefreshAsync(force: true);
            Render();
        }, left: true));

        Content = p;

        void Changed() => Dispatcher.BeginInvoke(Render);
        Svc.Changed += Changed;
        Unloaded += (_, _) => Svc.Changed -= Changed;
        Render();
        _ = Svc.RefreshAsync();
    }

    private void Render()
    {
        _status.Text = !Svc.Settings.Configured ? "Сначала вставьте APPID и APP SECRET."
            : Svc.SignedIn ? "Вход выполнен: " + Svc.Account + "."
            : "Не выполнен вход в eWeLink.";
        _accountButtons.Children[1].Visibility = Svc.SignedIn ? Visibility.Visible : Visibility.Collapsed;

        _devices.Children.Clear();
        if (!Svc.SignedIn) return;
        if (Svc.LastError != null) _devices.Children.Add(UI.Hint(Svc.LastError));
        if (Svc.Targets.Count == 0)
        {
            _devices.Children.Add(UI.Hint(Svc.LastRead == DateTime.MinValue ? "Загружаю…" : "В аккаунте нет устройств."));
            return;
        }
        foreach (EWeLinkTarget t in Svc.Targets.OrderBy(t => t.IsGroup).ThenBy(t => t.DeviceId).ThenBy(t => t.Channel ?? -1))
        {
            string state = !t.Online && !t.IsGroup ? "не в сети"
                : t.On == true ? "включено" : t.On == false ? "выключено" : t.Reading ?? "";
            if (t.Reading != null && t.On != null) state += ", " + t.Reading;
            var row = new DockPanel { Margin = new Thickness(t.Channel != null ? 18 : 0, 3, 0, 3), LastChildFill = true };
            if (t.Switchable && (t.Online || t.IsGroup))
            {
                EWeLinkTarget target = t;
                bool next = t.On != true;
                var btn = UI.Button(next ? "Вкл" : "Выкл", async () =>
                {
                    var (_, failed) = await Svc.SetPowerAsync(new[] { target }, next);
                    Render();
                    if (failed.Count > 0) _status.Text = $"«{target.Name}»: {failed[0].error}";
                });
                btn.MinWidth = 64;
                DockPanel.SetDock(btn, Dock.Right);
                row.Children.Add(btn);
            }
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            text.Inlines.Add(new System.Windows.Documents.Run((t.IsGroup ? "Группа: " : "") + t.Name));
            if (state.Length > 0)
                text.Inlines.Add(new System.Windows.Documents.Run("  " + state)
                {
                    Foreground = t.On == true ? Brushes.LightGreen : (Brush)Application.Current.Resources["TextBrush"],
                    FontSize = 12,
                });
            row.Children.Add(text);
            _devices.Children.Add(row);
        }
    }
}
