using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapsulDock.Services.EWeLink;

/// <summary>
/// Настройки eWeLink: блок «EWeLink» общего файла %AppData%\CapsulDock\settings.json. Секрет приложения и токены входа (вместе с адресом аккаунта)
/// хранятся зашифрованными DPAPI — расшифровать их может только ваша учётная запись Windows на этом компьютере.
/// Пароль eWeLink Док не видит и не хранит: вход — на странице eWeLink в браузере.
/// </summary>
public sealed class EWeLinkSettings
{
    public string AppId { get; set; } = "";
    public string AppSecretProtected { get; set; } = "";
    /// <summary>Порт адреса возврата http://127.0.0.1:порт/ewelink — тот же адрес вписан в приложение на dev.ewelink.cc.</summary>
    public int Port { get; set; } = 47811;
    /// <summary>Регион аккаунта по умолчанию (если страница входа его не вернула).</summary>
    public string Region { get; set; } = "eu";
    /// <summary>Вход (регион, токены, адрес аккаунта) — JSON, зашифрованный DPAPI.</summary>
    public string SessionProtected { get; set; } = "";
    /// <summary>Мозг помощника (Gemini Live, Groq, Claude, ChatGPT) может включать и выключать устройства.</summary>
    public bool BrainControl { get; set; } = true;

    [JsonIgnore]
    public string AppSecret
    {
        get => WikarIsland.Services.Secrets.Unprotect(AppSecretProtected);
        set => AppSecretProtected = WikarIsland.Services.Secrets.Protect(value.Trim());
    }

    [JsonIgnore]
    public EWeLinkSession? Session
    {
        get
        {
            string json = WikarIsland.Services.Secrets.Unprotect(SessionProtected);
            if (json.Length == 0) return null;
            try { return JsonSerializer.Deserialize<EWeLinkSession>(json); }
            catch (JsonException) { return null; }
        }
        set => SessionProtected = value == null ? "" : WikarIsland.Services.Secrets.Protect(JsonSerializer.Serialize(value));
    }

    [JsonIgnore]
    public string RedirectUrl => $"http://127.0.0.1:{Port}/ewelink";

    [JsonIgnore]
    public bool Configured => AppId.Trim().Length > 0 && AppSecretProtected.Length > 0;

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "ewelink.json");

    /// <summary>Блок «EWeLink» общего файла настроек (до 0.34 — отдельный ewelink.json, переносится сам).</summary>
    public static EWeLinkSettings Load() =>
        CapsulDock.Services.SettingsStore.Load<EWeLinkSettings>(CapsulDock.Services.SettingsStore.EWeLinkBlock, FilePath) ?? new();

    public void Save() => CapsulDock.Services.SettingsStore.Save(CapsulDock.Services.SettingsStore.EWeLinkBlock, this);

}

/// <summary>
/// eWeLink в Доке: вход через браузер (OAuth, ответ ловим на 127.0.0.1), список устройств с кешем и управление.
/// Голосом и для мозга его использует <see cref="EWeLinkPlugin"/>, страница настроек — <see cref="Views.EWeLinkPage"/>.
/// </summary>
public sealed class EWeLinkService
{
    private static readonly Lazy<EWeLinkService> _instance = new(() => new EWeLinkService());
    public static EWeLinkService Instance => _instance.Value;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly object _lock = new();
    private EWeLinkClient? _client;
    private IReadOnlyList<EWeLinkTarget> _targets = Array.Empty<EWeLinkTarget>();
    private DateTime _read = DateTime.MinValue;
    private Task? _refreshing;

    private EWeLinkService()
    {
        Settings = EWeLinkSettings.Load();
        Rebuild();
    }

    public EWeLinkSettings Settings { get; }

    public bool SignedIn => _client?.Session != null;
    public string Account => _client?.Session is { } s ? (s.Account.Length > 0 ? s.Account : "аккаунт eWeLink") + $" (регион {s.Region})" : "";
    public IReadOnlyList<EWeLinkTarget> Targets => _targets;
    public string? LastError { get; private set; }
    public DateTime LastRead => _read;

    /// <summary>Список или вход изменились — перерисовать окна.</summary>
    public event Action? Changed;

    private void Rebuild()
    {
        EWeLinkSession? session = Settings.Session;
        _client = Settings.Configured ? new EWeLinkClient(Http, Settings.AppId, Settings.AppSecret, session) : null;
        if (_client != null) _client.SessionChanged += OnSession;
    }

    private void OnSession(EWeLinkSession? s)
    {
        lock (_lock)
        {
            Settings.Session = s;
            Settings.Save();
        }
        if (s == null) Log.Write("eWeLink: вход сброшен — нужно войти заново");
    }

    /// <summary>Сохранить APPID и секрет (пустой секрет — оставить прежний).</summary>
    public void SaveApp(string appId, string secret, int port)
    {
        bool changed = appId.Trim() != Settings.AppId || secret.Trim().Length > 0;
        Settings.AppId = appId.Trim();
        if (secret.Trim().Length > 0) Settings.AppSecret = secret;
        if (port is > 1024 and < 65536) Settings.Port = port;
        if (changed) Settings.Session = null; // другое приложение — старые токены не подойдут
        Settings.Save();
        Rebuild();
        Changed?.Invoke();
    }

    public void SignOut()
    {
        Settings.Session = null;
        Settings.Save();
        Rebuild();
        _targets = Array.Empty<EWeLinkTarget>();
        _read = DateTime.MinValue;
        LastError = null;
        Changed?.Invoke();
    }

    // ---------- вход ----------

    /// <summary>Вход через страницу eWeLink в браузере. Возвращает текст ошибки или null.</summary>
    public async Task<string?> SignInAsync()
    {
        if (!Settings.Configured || _client == null) return "Сначала вставьте APPID и APP SECRET своего приложения с dev.ewelink.cc.";
        string state = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string redirect = Settings.RedirectUrl;
        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, Settings.Port);
            listener.Start();
        }
        catch (SocketException)
        {
            return $"Порт {Settings.Port} занят другой программой. Поменяйте порт здесь и в адресе возврата приложения на dev.ewelink.cc.";
        }
        try
        {
            string url = EWeLinkApi.LoginUrl(Settings.AppId, Settings.AppSecret, redirect, state, EWeLinkApi.Nonce(),
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            WikarIsland.Services.ShellHelper.Open(url);

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            EWeLinkApi.Callback cb;
            while (true)
            {
                using TcpClient tcp = await listener.AcceptTcpClientAsync(cts.Token);
                using NetworkStream stream = tcp.GetStream();
                var buf = new byte[8192];
                int n = await stream.ReadAsync(buf, cts.Token);
                Match line = Regex.Match(Encoding.ASCII.GetString(buf, 0, n), @"^GET\s+(\S+)\s+HTTP/");
                EWeLinkApi.Callback? got = line.Success ? EWeLinkApi.ParseCallback(line.Groups[1].Value, "/ewelink") : null;
                // чужой state — не наш вход (или подделка): не принимаем и ждём дальше
                bool ours = got != null && EWeLinkApi.StateMatches(got.State, state);
                await ReplyAsync(stream, ours, cts.Token);
                if (!ours) continue;
                cb = got!;
                break;
            }
            if (cb.Error != null || cb.Code == null) return "eWeLink не пустил: " + (cb.Error ?? "нет кода входа");
            await _client.ExchangeCodeAsync(cb.Code, cb.Region ?? Settings.Region, redirect, cts.Token);
            if (cb.Region != null) Settings.Region = EWeLinkApi.NormalizeRegion(cb.Region);
            Settings.Save();
            LastError = null;
            Log.Write("eWeLink: вход выполнен, регион " + Settings.Region);
            await RefreshAsync(force: true);
            return null;
        }
        catch (OperationCanceledException)
        {
            return "Не дождался ответа из браузера (5 минут). Попробуйте ещё раз.";
        }
        catch (EWeLinkException ex)
        {
            return ex.Message;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return "Не получилось войти: " + ex.Message;
        }
        finally
        {
            listener.Stop();
            Changed?.Invoke();
        }
    }

    private static async Task ReplyAsync(NetworkStream stream, bool ours, CancellationToken ct)
    {
        string html = ours
            ? "<html><head><meta charset='utf-8'><title>Capsul Dock</title></head><body style='font-family:Segoe UI;background:#111;color:#eee;text-align:center;padding-top:80px'>" +
              "<h2>Готово, можно закрыть эту вкладку</h2><p>Capsul Dock получил ответ eWeLink.</p></body></html>"
            : "";
        byte[] body = Encoding.UTF8.GetBytes(html);
        byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\n" +
                                              $"Content-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
    }

    // ---------- устройства ----------

    /// <summary>Перечитать список (не чаще раза в 15 секунд, если не force). Ошибка — в LastError.</summary>
    public Task RefreshAsync(bool force = false)
    {
        lock (_lock)
        {
            if (_refreshing is { IsCompleted: false }) return _refreshing;
            if (!force && (DateTime.Now - _read).TotalSeconds < 15) return Task.CompletedTask;
            _refreshing = DoRefreshAsync();
            return _refreshing;
        }
    }

    private async Task DoRefreshAsync()
    {
        if (_client?.Session == null) return;
        try
        {
            _targets = await _client.GetTargetsAsync();
            _read = DateTime.Now;
            LastError = null;
        }
        catch (Exception ex) when (ex is EWeLinkException or HttpRequestException or TaskCanceledException)
        {
            LastError = ex is EWeLinkException ? ex.Message : "eWeLink не отвечает";
            Log.Write("eWeLink: " + LastError);
        }
        Changed?.Invoke();
    }

    /// <summary>Список для голоса: из кеша; пустой — подождать загрузку, но не дольше 4 секунд.</summary>
    public async Task<IReadOnlyList<EWeLinkTarget>> TargetsForVoiceAsync()
    {
        if (!SignedIn) return Array.Empty<EWeLinkTarget>();
        Task t = RefreshAsync(force: (DateTime.Now - _read).TotalMinutes > 5);
        // ещё ни разу не читали — подождать немного; иначе (пусто, ошибка) не задерживаем «включи музыку» и прочее
        if (_targets.Count == 0 && _read == DateTime.MinValue && LastError == null) await Task.WhenAny(t, Task.Delay(4000));
        return _targets;
    }

    /// <summary>Включить/выключить цели. Возвращает, что получилось и что нет (с причиной).</summary>
    public async Task<(List<EWeLinkTarget> done, List<(EWeLinkTarget t, string error)> failed)> SetPowerAsync(IReadOnlyList<EWeLinkTarget> targets, bool on)
    {
        var done = new List<EWeLinkTarget>();
        var failed = new List<(EWeLinkTarget, string)>();
        if (_client == null) return (done, targets.Select(t => (t, "eWeLink не настроен")).ToList());
        foreach (EWeLinkTarget t in targets)
        {
            if (!t.Online && !t.IsGroup)
            {
                failed.Add((t, "не в сети"));
                continue;
            }
            try
            {
                await _client.SetPowerAsync(t, on);
                done.Add(t);
                _targets = EWeLinkApi.Apply(_targets, t, on);
            }
            catch (EWeLinkException ex)
            {
                failed.Add((t, ex.Code == 4002 ? "не в сети" : ex.Message));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                failed.Add((t, "eWeLink не отвечает"));
            }
        }
        if (done.Count > 0) Log.Write($"eWeLink: {(on ? "включено" : "выключено")} — {string.Join(", ", done.Select(d => d.Name))}");
        Changed?.Invoke();
        return (done, failed);
    }
}
