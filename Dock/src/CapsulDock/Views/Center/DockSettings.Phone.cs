using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services.Phone;

namespace CapsulDock.Views;

internal static partial class DockSettings
{
    /// <summary>Телефон через KDE Connect: включить, сопрячь, уведомления и какие приложения показывать.</summary>
    private static FrameworkElement PhoneSettings()
    {
        var box = new StackPanel();
        var inner = new StackPanel();
        var devices = new StackPanel();
        var apps = new StackPanel { Margin = new Thickness(22, 4, 0, 0) };
        var status = Hint("");

        void Render()
        {
            inner.IsEnabled = App.Config.PhoneEnabled;
            devices.Children.Clear();
            var list = PhoneService.Devices();
            if (!App.Config.PhoneEnabled) status.Text = "Выключено.";
            else if (!PhoneService.Running) status.Text = "Не удалось запустить (подробности в журнале дока).";
            else status.Text = list.Count == 0
                ? "Телефонов пока не видно. Откройте KDE Connect на телефоне в той же Wi-Fi сети."
                : "";
            foreach (PhoneState d in list)
            {
                string state = d.Connected ? "на связи" : "не на связи";
                if (d.Charge != null) state += $", {d.Charge}%" + (d.Charging ? " (заряжается)" : "");
                if (!d.Paired) state = d.PairPending ? "ждём подтверждения на телефоне…" : "найден, не сопряжён";
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(buttons, Dock.Right);
                string id = d.Id;
                if (!d.Paired && !d.PairPending)
                {
                    var pair = ActionButton("Сопрячь");
                    pair.Click += async (_, _) => await PhoneService.PairAsync(id);
                    buttons.Children.Add(pair);
                }
                if (d.Paired && d.Connected)
                {
                    var ring = ActionButton("Позвонить");
                    ring.ToolTip = "Найти телефон: он зазвонит даже в беззвучном режиме";
                    ring.Click += async (_, _) => status.Text = await PhoneService.RingAsync();
                    buttons.Children.Add(ring);
                }
                if (d.Paired)
                {
                    var unpair = ActionButton("Отключить");
                    unpair.ToolTip = "Отменить сопряжение";
                    unpair.Click += async (_, _) => await PhoneService.UnpairAsync(id);
                    buttons.Children.Add(unpair);
                }
                row.Children.Add(buttons);
                row.Children.Add(new TextBlock
                {
                    Text = $"{d.Name} — {state}",
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                });
                devices.Children.Add(row);
            }

            apps.Children.Clear();
            foreach (string app in App.Config.PhoneSeenApps.OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase))
            {
                string name = app;
                apps.Children.Add(Check(name, !KdeProtocol.IsMuted(App.Config.PhoneMutedApps, name), v =>
                {
                    App.Config.PhoneMutedApps.RemoveAll(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));
                    if (!v) App.Config.PhoneMutedApps.Add(name);
                    App.Config.Save();
                }));
            }
            if (App.Config.PhoneSeenApps.Count == 0)
                apps.Children.Add(Hint("Приложения появятся здесь после первых уведомлений — снимите галочку, чтобы их не показывать."));
        }

        box.Children.Add(Check("Телефон через KDE Connect (Android): уведомления, заряд, файлы, «найди телефон» (Капсе: «найди телефон», «сколько заряда на телефоне»)",
            App.Config.PhoneEnabled, v =>
            {
                App.Config.PhoneEnabled = v;
                App.Config.Save();
                PhoneService.Apply();
            }));
        box.Children.Add(Hint("Установите на телефон KDE Connect (Google Play или F-Droid), подключитесь к той же Wi-Fi сети, " +
                              "в приложении выберите этот компьютер и нажмите «Сопрячь» — или нажмите «Сопрячь» здесь. " +
                              "При первом запуске Windows спросит про доступ к сети — разрешите для частных сетей."));
        inner.Children.Add(devices);

        var find = ActionButton("Искать телефоны");
        find.Margin = new Thickness(0, 0, 8, 0);
        find.Click += (_, _) => PhoneService.Announce();
        var ip = new TextBox { Style = UI.BoxStyle, Width = 150, ToolTip = "IP-адрес телефона, например 192.168.1.23" };
        var connect = ActionButton("Подключить по IP");
        connect.Click += async (_, _) => status.Text = await PhoneService.ConnectAsync(ip.Text);
        var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        tools.Children.Add(find);
        tools.Children.Add(ip);
        tools.Children.Add(connect);
        inner.Children.Add(tools);
        inner.Children.Add(status);

        inner.Children.Add(Check("Значок телефона в доке: заряд в подсказке, перетащите файл — уйдёт на телефон",
            App.Config.PhoneDockIcon, v =>
            {
                App.Config.PhoneDockIcon = v;
                App.Config.Save();
                App.RebuildDocks();
            }));
        inner.Children.Add(Check("Уведомления с телефона карточкой над глазами", App.Config.PhoneNotifications, v =>
        {
            App.Config.PhoneNotifications = v;
            App.Config.Save();
            apps.IsEnabled = v;
        }));
        apps.IsEnabled = App.Config.PhoneNotifications;
        inner.Children.Add(apps);
        inner.Children.Add(Hint("На телефоне дайте KDE Connect доступ к уведомлениям (приложение само предложит)."));
        box.Children.Add(inner);

        Action changed = Render;
        box.Loaded += (_, _) =>
        {
            PhoneService.Changed += changed;
            Render();
        };
        box.Unloaded += (_, _) => PhoneService.Changed -= changed;
        Render();
        return box;
    }
}
