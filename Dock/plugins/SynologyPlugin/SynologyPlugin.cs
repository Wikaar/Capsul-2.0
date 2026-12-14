using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CapsulDock.Plugins;

namespace SynologyPlugin;

/// <summary>
/// Synology NAS в Доке: «как там нас», «сколько места на нас», «загрузка нас», «кто в впн», «что с докером»,
/// «контейнер valheim» — голосом и в чате; виджет «Synology NAS»; инструмент мозга synology_status;
/// карточки, если контейнер остановился, место кончается или NAS пропал.
/// </summary>
public sealed class SynologyPlugin : ICapsulPlugin
{
    private IPluginHost? _host;
    private NasSettings _settings = new();
    private SynologyClient? _client;
    private NasSnapshot? _last;
    private DateTime _lastRead;
    private DispatcherTimer? _watch;
    private bool _offlineReported;
    private readonly HashSet<string> _lowReported = new();

    public string Id => "synology-nas";
    public string Name => "Synology NAS";
    public string Description => "Загрузка, свободное место, VPN и контейнеры Docker вашего NAS — голосом, виджетом и для мозга.";

    /// <summary>Свежий снимок пришёл — виджеты перерисовываются.</summary>
    internal event Action<NasSnapshot?, string?>? Updated;

    internal NasSettings Settings => _settings;

    public void Start(IPluginHost host)
    {
        _host = host;
        _settings = NasSettings.Load(host.DataFolder);
        _client = new SynologyClient(_settings);

        host.AddCommand(new[] { "как там нас", "статус нас", "что с нас", "как там сервер", "как там synology", "что с синолоджи", "как там синолоджи" },
            _ => AnswerAsync("all"), "Сводка по NAS");
        host.AddCommand(new[] { "сколько места на нас", "место на нас", "свободное место на нас", "сколько свободно на нас" },
            _ => AnswerAsync("storage"), "Свободное место");
        host.AddCommand(new[] { "загрузка нас", "нагрузка нас", "как нагружен нас", "загрузка сервера" },
            _ => AnswerAsync("load"), "Процессор, память, сеть");
        host.AddCommand(new[] { "что с впн", "кто в впн", "кто подключен к впн", "статус впн", "впн на нас" },
            _ => AnswerAsync("vpn"), "Подключения VPN");
        host.AddCommand(new[] { "что с докером", "статус контейнеров", "какие контейнеры работают", "контейнеры на нас" },
            _ => AnswerAsync("docker"), "Контейнеры Docker");
        host.AddCommand(new[] { "контейнер *", "работает ли контейнер *", "что с контейнером *" },
            async ctx =>
            {
                if (ctx.Text.Length == 0) return null;
                try { return OneContainer(await SnapshotAsync(), ctx.Text); }
                catch (Exception ex) { return "NAS: " + ex.Message; }
            }, "Один контейнер по имени");
        host.AddCommand(new[] { "настрой нас", "настройки нас", "настрой synology" }, _ =>
        {
            Application.Current.Dispatcher.BeginInvoke(() => OpenSettings());
            return Task.FromResult<string?>("Открываю настройки NAS, сэр.");
        });

        host.AddBrainTool("synology_status",
            "Состояние Synology NAS пользователя: загрузка процессора и памяти, свободное место на томах, подключения VPN, контейнеры Docker. " +
            "Вызывай, когда спрашивают про NAS, «нас», сервер Synology, место на нём, VPN или контейнеры (Valheim-сервер и т. п.).",
            new Dictionary<string, string> { ["section"] = "all, storage, load, vpn или docker" },
            async args => await AnswerAsync(args.TryGetValue("section", out string? sec) ? sec : "all") ?? "");

        host.AddWidget("status", "Synology NAS", () => new NasWidget(this));

        // фоновая проверка раз в 5 минут — для карточек о проблемах
        _watch = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _watch.Tick += async (_, _) => await RefreshAsync(force: true);
        _watch.Start();
        _ = RefreshAsync(force: true);
        host.Log(_settings.Configured ? "запущен, NAS: " + _settings.Url : "запущен, NAS ещё не настроен");
    }

    public void Stop()
    {
        _watch?.Stop();
        _watch = null;
    }

    internal void OpenSettings()
    {
        var w = new NasSettingsWindow(_settings, _host!.DataFolder);
        if (w.ShowDialog() != true) return;
        _client = new SynologyClient(_settings);
        _ = RefreshAsync(force: true);
    }

    /// <summary>Ответ голосом: сводка раздела или понятная причина, почему NAS не прочитался.</summary>
    private async Task<string?> AnswerAsync(string section)
    {
        try
        {
            return Say(await SnapshotAsync(), section);
        }
        catch (Exception ex)
        {
            return "NAS: " + ex.Message;
        }
    }

    /// <summary>Снимок не старше 20 секунд (виджет и голос не дёргают NAS по десять раз).</summary>
    private async Task<NasSnapshot> SnapshotAsync()
    {
        if (_last != null && (DateTime.Now - _lastRead).TotalSeconds < 20) return _last;
        await RefreshAsync(force: true);
        return _last ?? throw new NasException(_lastError ?? "NAS не ответил");
    }

    private string? _lastError;

    internal async Task RefreshAsync(bool force = false)
    {
        if (_client == null || (!force && _last != null && (DateTime.Now - _lastRead).TotalSeconds < 20)) return;
        if (!_settings.Configured)
        {
            _lastError = "NAS не настроен — шестерёнка в виджете или «настрой нас».";
            Updated?.Invoke(null, _lastError);
            return;
        }
        try
        {
            NasSnapshot snap = await _client.ReadAsync();
            Check(snap);
            _last = snap;
            _lastRead = DateTime.Now;
            _lastError = null;
            _offlineReported = false;
        }
        catch (Exception ex)
        {
            _lastError = ex is System.Net.Http.HttpRequestException or TaskCanceledException
                ? "NAS не отвечает (" + _settings.Url + ")"
                : ex.Message;
            if (_settings.Alerts && !_offlineReported && _last != null)
            {
                _offlineReported = true;
                _host?.Notify("Synology NAS", _lastError);
            }
            _host?.Log("ошибка: " + ex.Message);
        }
        Updated?.Invoke(_last, _lastError);
    }

    /// <summary>Сравнить со старым снимком: остановившиеся контейнеры и кончающееся место — карточкой.</summary>
    private void Check(NasSnapshot snap)
    {
        if (!_settings.Alerts || _host == null) return;
        if (_last?.Containers != null && snap.Containers != null)
            foreach (Container stopped in snap.Containers.Where(c => !c.Running && _last.Containers.Any(o => o.Name == c.Name && o.Running)))
                _host.Notify("Synology NAS", $"Контейнер {stopped.Name} остановился");
        foreach (Volume v in snap.Volumes)
        {
            bool low = v.TotalGb > 0 && 100 - v.UsedPercent < _settings.LowSpacePercent;
            if (low && _lowReported.Add(v.Name)) _host.Notify("Synology NAS", $"{v.Name}: свободно всего {Gb(v.FreeGb)} ({100 - v.UsedPercent:0}%)");
            if (!low) _lowReported.Remove(v.Name);
        }
    }

    // ---------- что сказать ----------

    internal static string Say(NasSnapshot s, string section)
    {
        var parts = new List<string>();
        bool all = section is "all" or "" or null;
        if (all || section == "load")
        {
            if (s.Cpu != null) parts.Add($"Процессор {s.Cpu}%, память {s.Ram}%" +
                                         (s.RxMbps is > 1 || s.TxMbps is > 1 ? $", сеть: приём {s.RxMbps:0} Мбит/с, отдача {s.TxMbps:0} Мбит/с" : ""));
        }
        if (all || section == "storage")
        {
            if (s.Volumes.Count == 0 && !all) parts.Add("Тома не прочитались");
            foreach (Volume v in s.Volumes)
                parts.Add($"{VolName(v)}: свободно {Gb(v.FreeGb)} из {Gb(v.TotalGb)}" + (v.Status is "normal" or "" ? "" : $", состояние {v.Status}"));
        }
        if (all || section == "vpn")
        {
            if (s.Vpn == null) { if (!all) parts.Add("VPN не прочитался"); }
            else if (!s.Vpn.Available) parts.Add(s.Vpn.Note ?? "VPN Server не установлен");
            else parts.Add(s.Vpn.Connected == 0 ? "К VPN никто не подключён"
                : $"К VPN подключено {s.Vpn.Connected}" + (s.Vpn.Users.Count > 0 ? ": " + string.Join(", ", s.Vpn.Users) : ""));
        }
        if (all || section == "docker")
        {
            if (s.Containers == null) { if (!all) parts.Add("Контейнеры не прочитались"); }
            else
            {
                var run = s.Containers.Where(c => c.Running).Select(c => c.Name).ToList();
                var stop = s.Containers.Where(c => !c.Running).Select(c => c.Name).ToList();
                parts.Add(s.Containers.Count == 0 ? "Контейнеров нет"
                    : $"Работают контейнеры: {(run.Count > 0 ? string.Join(", ", run) : "ни одного")}" +
                      (stop.Count > 0 ? $". Остановлены: {string.Join(", ", stop)}" : ""));
            }
        }
        if (s.Errors.Count > 0 && (!all || parts.Count == 0)) parts.Add("Не прочиталось — " + string.Join("; ", s.Errors));
        return parts.Count == 0 ? "С NAS всё в порядке, сэр." : string.Join(". ", parts) + ".";
    }

    private static string? OneContainer(NasSnapshot s, string name)
    {
        if (s.Containers == null) return "Контейнеры не прочитались, сэр.";
        string q = name.Trim().ToLowerInvariant().Replace(" ", "");
        Container? c = s.Containers.FirstOrDefault(x => x.Name.ToLowerInvariant().Replace("-", "").Replace("_", "").Contains(q.Replace("-", "")));
        if (c == null) return null; // не нашёлся — пусть разбирается мозг (может, это вообще не про NAS)
        return c.Running ? $"Контейнер {c.Name} работает, сэр." : $"Контейнер {c.Name} остановлен, сэр.";
    }

    private static string VolName(Volume v) => v.Name.StartsWith("/volume", StringComparison.Ordinal) ? "Том " + v.Name.Replace("/volume", "") : v.Name;

    internal static string Gb(double gb) => gb >= 1000
        ? (gb / 1000).ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + " ТБ"
        : gb.ToString("0", CultureInfo.InvariantCulture) + " ГБ";
}
