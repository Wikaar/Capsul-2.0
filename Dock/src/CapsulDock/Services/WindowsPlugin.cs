using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CapsulDock.Plugins;
using CapsulDock.Views;

namespace CapsulDock.Services;

/// <summary>
/// Встроенный плагин «Окна»: голосом и в чате — «покажи все окна», «обзор окон»; для мозга — инструмент window_overview.
/// </summary>
public sealed class WindowsPlugin : ICapsulPlugin
{
    public string Id => "dock-windows";
    public string Name => "Окна";
    public string Description => "Обзор всех окон монитора плиткой (как Mission Control) — голосом, в чате и мозгом помощника.";

    public void Start(IPluginHost host)
    {
        host.AddCommand(new[]
        {
            "покажи все окна", "покажи окна", "обзор окон", "все окна", "покажи открытые окна", "разложи окна плиткой", "окна плиткой",
        }, _ => Task.FromResult<string?>(ShowOverview()), "Обзор окон");

        host.AddBrainTool("window_overview",
            "Показать обзор окон (как Mission Control): все окна текущего монитора плиткой, пользователь выберет нужное. " +
            "Вызывай, когда просят показать все окна или «где моё окно».",
            new Dictionary<string, string>(),
            _ => Task.FromResult(ShowOverview()));
    }

    private static string ShowOverview()
    {
        if (!App.Config.OverviewEnabled) return "Обзор окон выключен в настройках дока.";
        Application.Current.Dispatcher.BeginInvoke(() => WindowOverview.Toggle());
        return "";
    }

    public void Stop() { }
}
