using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using WikarIsland.Services;

namespace CapsulDock.Services.Phone;

/// <summary>Сопряжённый телефон: id, имя и его сертификат (по нему узнаём телефон при каждом подключении).</summary>
public sealed class PhoneDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Сертификат телефона (DER, base64).</summary>
    public string Cert { get; set; } = "";
}

/// <summary>Телефон в списке настроек.</summary>
internal sealed record PhoneState(string Id, string Name, bool Paired, bool Connected, int? Charge, bool Charging, bool PairPending);

/// <summary>
/// Телефон через KDE Connect (официальное приложение для Android): сопряжение, уведомления с телефона карточкой над глазами,
/// заряд, «найди телефон», отправка файлов. События <see cref="Changed"/> — в потоке интерфейса.
/// </summary>
internal static class PhoneService
{
    private static KdeConnectHost? _host;
    private static readonly Dictionary<string, (int Charge, bool Charging)> Batteries = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> PairRequested = new();
    private static readonly HashSet<string> AskingUser = new();

    public static event Action? Changed;

    public static bool Running => _host != null;

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "phone");

    /// <summary>Включить или выключить по настройке.</summary>
    public static void Apply()
    {
        if (App.Config.PhoneEnabled && _host == null) Start();
        else if (!App.Config.PhoneEnabled && _host != null) Stop();
        Raise();
    }

    private static void Start()
    {
        try
        {
            X509Certificate2 cert = LoadIdentity();
            var host = new KdeConnectHost(App.Config.PhoneDeviceId, Environment.MachineName, cert, Trusted);
            host.Log += m => Log.Write("телефон: " + m);
            host.Connected += OnConnected;
            host.Disconnected += _ => Raise();
            host.Packet += OnPacket;
            host.Start();
            _host = host;
            Log.Write($"телефон: KDE Connect слушает порт {host.TcpPort}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _host = null;
        }
    }

    public static void Stop()
    {
        try { _host?.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        _host = null;
        Raise();
    }

    /// <summary>Сертификат компьютера: создаётся один раз, хранится зашифрованным Windows (DPAPI).</summary>
    private static X509Certificate2 LoadIdentity()
    {
        Directory.CreateDirectory(DataDir);
        string file = Path.Combine(DataDir, "identity.bin");
        if (KdeProtocol.IsValidDeviceId(App.Config.PhoneDeviceId) && File.Exists(file))
        {
            try
            {
                byte[] pfx = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                X509Certificate2 cert = KdeCert.Load(pfx);
                if (KdeCert.IdOf(cert) == App.Config.PhoneDeviceId) return cert;
            }
            catch (Exception ex)
            {
                Log.Error(ex); // испорчен или с другого компьютера — новый (телефон придётся сопрячь заново)
            }
        }
        string id = KdeProtocol.NewDeviceId();
        byte[] fresh = KdeCert.CreatePfx(id);
        File.WriteAllBytes(file, ProtectedData.Protect(fresh, null, DataProtectionScope.CurrentUser));
        App.Config.PhoneDeviceId = id;
        App.Config.PhoneDevices.Clear(); // старые сопряжения были с другим сертификатом
        App.Config.Save();
        return KdeCert.Load(fresh);
    }

    private static byte[]? Trusted(string deviceId)
    {
        PhoneDevice? d = App.Config.PhoneDevices.FirstOrDefault(x => x.Id == deviceId);
        if (d == null || d.Cert.Length == 0) return null;
        try
        {
            return Convert.FromBase64String(d.Cert);
        }
        catch
        {
            return null;
        }
    }

    public static bool IsPaired(string id) => App.Config.PhoneDevices.Any(d => d.Id == id);

    /// <summary>Сопряжённые и найденные в сети телефоны.</summary>
    public static List<PhoneState> Devices()
    {
        var list = new List<PhoneState>();
        IReadOnlyCollection<KdeLink> links = _host?.Links ?? Array.Empty<KdeLink>();
        foreach (PhoneDevice d in App.Config.PhoneDevices)
        {
            KdeLink? l = links.FirstOrDefault(x => x.DeviceId == d.Id);
            (int Charge, bool Charging)? b = Batteries.TryGetValue(d.Id, out var v) ? v : null;
            list.Add(new PhoneState(d.Id, l?.Name ?? d.Name, true, l != null, b?.Charge, b?.Charging ?? false, false));
        }
        foreach (KdeLink l in links.Where(l => !IsPaired(l.DeviceId)))
            list.Add(new PhoneState(l.DeviceId, l.Name, false, true, null, false, PairPending(l.DeviceId)));
        return list;
    }

    /// <summary>Первый сопряжённый телефон на связи (для значка в доке, «найди телефон», отправки файлов).</summary>
    public static KdeLink? Primary() =>
        App.Config.PhoneDevices.Select(d => _host?.Link(d.Id)).FirstOrDefault(l => l != null);

    private static bool PairPending(string id) =>
        PairRequested.TryGetValue(id, out DateTime t) && (DateTime.UtcNow - t).TotalSeconds < KdeProtocol.PairTimeoutSeconds;

    public static void Announce() => _host?.Announce();

    /// <summary>Подключиться по адресу (когда телефон не находится сам: гостевая сеть, VPN).</summary>
    public static async Task<string> ConnectAsync(string text)
    {
        if (_host == null) return "Телефон выключен в настройках.";
        string s = text.Trim();
        int port = KdeProtocol.MinTcpPort;
        int colon = s.LastIndexOf(':');
        if (colon > 0 && int.TryParse(s[(colon + 1)..], out int p))
        {
            port = p;
            s = s[..colon];
        }
        if (!IPAddress.TryParse(s, out IPAddress? ip)) return "Это не похоже на IP-адрес (пример: 192.168.1.23).";
        await _host.ConnectAsync(ip, port);
        await Task.Delay(1500);
        return _host.Links.Any(l => l.Address.Equals(ip)) ? "Подключено." : "Не отвечает. Проверьте, что KDE Connect открыт на телефоне.";
    }

    /// <summary>Попросить телефон о сопряжении (подтверждают на телефоне).</summary>
    public static async Task<bool> PairAsync(string id)
    {
        KdeLink? link = _host?.Link(id);
        if (link == null) return false;
        PairRequested[id] = DateTime.UtcNow;
        Raise();
        bool ok = await link.SendAsync(KdeProtocol.PairRequest(DateTimeOffset.UtcNow));
        _ = Task.Delay(TimeSpan.FromSeconds(KdeProtocol.PairTimeoutSeconds + 1)).ContinueWith(_ => Raise());
        return ok;
    }

    public static async Task UnpairAsync(string id)
    {
        KdeLink? link = _host?.Link(id);
        if (link != null) await link.SendAsync(KdeProtocol.Unpair());
        Forget(id);
    }

    private static void Forget(string id)
    {
        Run(() =>
        {
            App.Config.PhoneDevices.RemoveAll(d => d.Id == id);
            App.Config.Save();
            Batteries.Remove(id);
        });
        Raise();
    }

    private static void Trust(KdeLink link)
    {
        Run(() =>
        {
            PairRequested.TryRemove(link.DeviceId, out _);
            App.Config.PhoneDevices.RemoveAll(d => d.Id == link.DeviceId);
            App.Config.PhoneDevices.Add(new PhoneDevice { Id = link.DeviceId, Name = link.Name, Cert = Convert.ToBase64String(link.Certificate.RawData) });
            App.Config.Save();
        });
        Log.Write($"телефон: сопряжён с {link.Name}");
        Notify(link.Name, "Телефон подключён к доку");
        _ = link.SendAsync(KdeProtocol.Request(KdeProtocol.BatteryRequest));
        Raise();
    }

    private static void OnConnected(KdeLink link)
    {
        if (IsPaired(link.DeviceId))
        {
            // имя на телефоне могли поменять
            Run(() =>
            {
                PhoneDevice? d = App.Config.PhoneDevices.FirstOrDefault(x => x.Id == link.DeviceId);
                if (d != null && d.Name != link.Name)
                {
                    d.Name = link.Name;
                    App.Config.Save();
                }
            });
            _ = link.SendAsync(KdeProtocol.Request(KdeProtocol.BatteryRequest));
        }
        Raise();
    }

    private static void OnPacket(KdeLink link, KdePacket p)
    {
        try
        {
            if (p.Type == KdeProtocol.Pair)
            {
                OnPair(link, p);
                return;
            }
            // всё остальное — только от сопряжённого телефона
            if (!IsPaired(link.DeviceId)) return;
            if (KdeProtocol.ParseBattery(p) is { } battery)
            {
                Run(() => Batteries[link.DeviceId] = battery);
                Raise();
                return;
            }
            if (p.Type == KdeProtocol.Ping)
            {
                Notify(link.Name, p.Str("message") is { Length: > 0 } m ? m : "Пинг с телефона");
                return;
            }
            if (KdeProtocol.ParseNotification(p) is { } n) ShowNotification(link, n);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void OnPair(KdeLink link, KdePacket p)
    {
        bool paired = IsPaired(link.DeviceId);
        if (!p.Bool("pair"))
        {
            PairRequested.TryRemove(link.DeviceId, out _);
            if (paired)
            {
                Log.Write($"телефон: {link.Name} отменил сопряжение");
                Forget(link.DeviceId);
            }
            else Raise();
            return;
        }
        if (PairPending(link.DeviceId))
        {
            Trust(link); // телефон подтвердил наш запрос
            return;
        }
        if (paired && !p.Has("timestamp")) return; // повторное «да» от уже сопряжённого
        if (!KdeProtocol.IsFreshPairRequest(p, DateTimeOffset.UtcNow))
        {
            Log.Write($"телефон: запрос сопряжения от {link.Name} без времени или часы расходятся больше чем на 30 минут");
            return;
        }
        if (paired) Forget(link.DeviceId); // телефон сбросил сопряжение у себя и просит заново
        AskUser(link);
    }

    /// <summary>Телефон просит сопряжения — решает человек (окно с вопросом, 30 секунд, как в KDE Connect).</summary>
    private static void AskUser(KdeLink link)
    {
        Application.Current.Dispatcher.BeginInvoke(async () =>
        {
            if (!AskingUser.Add(link.DeviceId)) return;
            try
            {
                DateTime asked = DateTime.UtcNow;
                MessageBoxResult r = MessageBox.Show(
                    $"Телефон «{link.Name}» ({link.Address}) хочет подключиться к Capsul Dock.\n\n" +
                    "Разрешить? Он сможет присылать уведомления, а док — отправлять на него файлы и звонить, чтобы найти.",
                    "Capsul Dock — телефон", MessageBoxButton.YesNo, MessageBoxImage.Question);
                bool late = (DateTime.UtcNow - asked).TotalSeconds > KdeProtocol.PairTimeoutSeconds;
                if (r == MessageBoxResult.Yes && !late && link.IsOpen)
                {
                    await link.SendAsync(KdeProtocol.PairAccept());
                    Trust(link);
                }
                else
                {
                    await link.SendAsync(KdeProtocol.Unpair());
                    if (late && r == MessageBoxResult.Yes) Notify(link.Name, "Запрос устарел — нажмите «Сопрячь» ещё раз в настройках дока");
                }
            }
            finally
            {
                AskingUser.Remove(link.DeviceId);
            }
        });
    }

    private static void ShowNotification(KdeLink link, PhoneNotification n)
    {
        if (!App.Config.PhoneNotifications) return;
        Run(() =>
        {
            if (!App.Config.PhoneSeenApps.Contains(n.App, StringComparer.OrdinalIgnoreCase))
            {
                App.Config.PhoneSeenApps.Add(n.App);
                App.Config.Save();
            }
        });
        if (KdeProtocol.IsMuted(App.Config.PhoneMutedApps, n.App)) return;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (!WikarIsland.App.Started) return;
            WikarIsland.App.Pill.ShowNotification(new NotificationItem
            {
                AppId = "phone:" + n.App,
                AppName = $"{n.App} · {link.Name}",
                Title = n.Title.Length > 0 ? n.Title : n.App,
                Body = n.Text,
                Time = DateTime.Now,
                Click = () => { }, // открыть на компьютере нечего — карточка просто закрывается
            });
        });
    }

    private static void Notify(string phone, string text) =>
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (!WikarIsland.App.Started) return;
            WikarIsland.App.Pill.ShowNotification(new NotificationItem
            {
                AppId = "phone",
                AppName = phone,
                Title = phone,
                Body = text,
                Time = DateTime.Now,
                Click = () => { },
            });
        });

    /// <summary>Позвонить на телефон, чтобы найти его (звонит даже в беззвучном режиме — так делает KDE Connect).</summary>
    public static async Task<string> RingAsync()
    {
        if (!App.Config.PhoneEnabled) return "Телефон выключен в настройках дока.";
        KdeLink? link = Primary();
        if (link == null) return App.Config.PhoneDevices.Count == 0
            ? "Телефон ещё не сопряжён: настройки дока → Телефон."
            : "Телефон сейчас не на связи.";
        return await link.SendAsync(KdeProtocol.FindPhone()) ? $"Звоню на {link.Name}." : "Не получилось достучаться до телефона.";
    }

    /// <summary>Что сказать про заряд.</summary>
    public static string BatterySpeech()
    {
        if (!App.Config.PhoneEnabled) return "Телефон выключен в настройках дока.";
        KdeLink? link = Primary();
        if (link == null) return "Телефон сейчас не на связи.";
        (int Charge, bool Charging)? b = null;
        Run(() => b = Battery(link.DeviceId));
        return b == null ? "Телефон не сообщил заряд." : $"На телефоне {b.Value.Charge}%" + (b.Value.Charging ? ", заряжается." : ".");
    }

    /// <summary>Отправить файлы на телефон по одному (они попадают в «Загрузки» телефона). Папки пропускаются.</summary>
    public static async Task SendFilesAsync(IEnumerable<string> paths)
    {
        KdeLink? link = Primary();
        if (link == null)
        {
            Notify("Телефон", "Телефон не на связи — файлы не отправлены");
            return;
        }
        int sent = 0, skipped = 0;
        string? error = null;
        foreach (string path in paths)
        {
            if (!File.Exists(path))
            {
                skipped++;
                continue;
            }
            try
            {
                await link.SendFileAsync(path);
                sent++;
                Log.Write($"телефон: отправлен {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Error(ex);
                break;
            }
        }
        string text = error != null
            ? $"Не получилось отправить: {error}"
            : sent == 1 ? "Файл отправлен" : $"Отправлено файлов: {sent}";
        if (skipped > 0) text += $" (папки не отправляются: {skipped})";
        Notify(link.Name, text);
    }

    /// <summary>Заряд телефона: (проценты, заряжается) или null.</summary>
    public static (int Charge, bool Charging)? Battery(string id) => Batteries.TryGetValue(id, out var b) ? b : null;

    private static void Run(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) a();
        else d.Invoke(a);
    }

    private static void Raise()
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        d.BeginInvoke(() => Changed?.Invoke());
    }
}
