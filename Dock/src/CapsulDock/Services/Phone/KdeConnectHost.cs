using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CapsulDock.Services.Phone;

/// <summary>
/// Сеть KDE Connect: объявление по UDP 1716, TCP-подключения в обе стороны, TLS с самоподписанными сертификатами
/// (кто открыл TCP — тот TLS-сервер, как в KDE Connect), обмен личностями и пакетами, передача файла.
/// Без WPF — интерфейс и настройки живут в <see cref="PhoneService"/>.
/// </summary>
public sealed class KdeConnectHost : IDisposable
{
    private readonly string _id;
    private readonly string _name;
    private readonly X509Certificate2 _cert;
    private readonly Func<string, byte[]?> _trusted;
    private readonly ConcurrentDictionary<string, KdeLink> _links = new();
    private readonly ConcurrentDictionary<string, DateTime> _connecting = new();
    private readonly CancellationTokenSource _stop = new();
    private UdpClient? _udp;
    private TcpListener? _tcp;

    /// <summary>Порт, на котором ждём телефоны.</summary>
    public int TcpPort { get; private set; }

    public event Action<KdeLink>? Connected;
    public event Action<KdeLink>? Disconnected;
    public event Action<KdeLink, KdePacket>? Packet;
    public event Action<string>? Log;

    /// <param name="trusted">Сертификат сопряжённого устройства (DER) по его id; null — устройство не сопряжено.</param>
    public KdeConnectHost(string deviceId, string name, X509Certificate2 cert, Func<string, byte[]?> trusted)
    {
        _id = deviceId;
        _name = name;
        _cert = cert;
        _trusted = trusted;
    }

    public IReadOnlyCollection<KdeLink> Links => _links.Values.ToList();

    public KdeLink? Link(string deviceId) => _links.TryGetValue(deviceId, out KdeLink? l) ? l : null;

    /// <param name="udpPort">0 — без UDP (тесты, ручное подключение).</param>
    public void Start(int udpPort = KdeProtocol.UdpPort)
    {
        for (int port = KdeProtocol.MinTcpPort; port <= KdeProtocol.MaxTcpPort; port++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, port);
                l.Start();
                _tcp = l;
                TcpPort = port;
                break;
            }
            catch (SocketException)
            {
                // порт занят (например, другой KDE Connect) — следующий
            }
        }
        if (_tcp == null) throw new IOException("Нет свободного порта 1716–1764");
        _ = AcceptLoop(_tcp);

        if (udpPort == 0) return;
        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));
            _udp = udp;
            _ = UdpLoop(udp);
        }
        catch (SocketException ex)
        {
            // UDP 1716 занят — нас всё равно найдут по нашему объявлению, а мы — по их подключению
            Log?.Invoke("UDP 1716 занят: " + ex.Message);
        }
        Announce(udpPort);
    }

    /// <summary>Объявить себя в сети: телефоны с KDE Connect сами подключатся.</summary>
    public void Announce(int udpPort = KdeProtocol.UdpPort)
    {
        byte[] data = Encoding.UTF8.GetBytes(KdeProtocol.Serialize(KdeProtocol.IdentityPacket(_id, _name, TcpPort)));
        foreach (IPAddress target in BroadcastAddresses())
        {
            try
            {
                using var s = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
                s.Send(data, data.Length, new IPEndPoint(target, udpPort));
            }
            catch (Exception ex)
            {
                Log?.Invoke($"объявление на {target}: {ex.Message}");
            }
        }
    }

    /// <summary>Подключиться к телефону по адресу (если широковещание в сети не проходит).</summary>
    public Task ConnectAsync(IPAddress address, int port, string? expectedId = null) => Dial(address, port, expectedId);

    private static IEnumerable<IPAddress> BroadcastAddresses()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork || a.IPv4Mask == null) continue;
                    byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes();
                    if (mask.All(b => b == 0)) continue;
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                    list.Add(new IPAddress(b));
                }
            }
        }
        catch
        {
            // без списка сетей — только общий адрес
        }
        return list.Distinct();
    }

    private async Task UdpLoop(UdpClient udp)
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try
            {
                r = await udp.ReceiveAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue; // ICMP «порт недоступен» после своей отправки
            }
            if (r.Buffer.Length > 8192) continue;
            KdePacket? p = KdeProtocol.Parse(Encoding.UTF8.GetString(r.Buffer));
            if (p == null || !KdeProtocol.IsUsableAnnouncement(p, _id, out string deviceId, out int port)) continue;
            if (_links.ContainsKey(deviceId)) continue;
            IPAddress address = r.RemoteEndPoint.Address.IsIPv4MappedToIPv6 ? r.RemoteEndPoint.Address.MapToIPv4() : r.RemoteEndPoint.Address;
            _ = Dial(address, port, deviceId);
        }
    }

    // ---------- мы подключаемся (мы — TLS-сервер) ----------

    private async Task Dial(IPAddress address, int port, string? deviceId)
    {
        string key = deviceId ?? address.ToString();
        DateTime now = DateTime.UtcNow;
        if (_connecting.TryGetValue(key, out DateTime since) && (now - since).TotalSeconds < 10) return; // уже пробуем
        _connecting[key] = now;
        var tcp = new TcpClient();
        try
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                await tcp.ConnectAsync(address, port, cts.Token);
            }
            Tune(tcp);
            NetworkStream raw = tcp.GetStream();
            byte[] hello = Encoding.UTF8.GetBytes(KdeProtocol.Serialize(KdeProtocol.IdentityPacket(_id, _name, TcpPort, deviceId)));
            await raw.WriteAsync(hello, _stop.Token);

            var remote = new Peer();
            var ssl = new SslStream(raw, false, (_, c, _, _) => Accept(c, deviceId, remote));
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _cert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, _stop.Token).WaitAsync(TimeSpan.FromSeconds(10));
            await Finish(tcp, ssl, remote, deviceId, address);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"подключение к {address}:{port} не удалось: {ex.Message}");
            tcp.Dispose();
        }
        finally
        {
            _connecting.TryRemove(key, out _);
        }
    }

    // ---------- к нам подключаются (мы — TLS-клиент) ----------

    private async Task AcceptLoop(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try
            {
                tcp = await listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }
            _ = Incoming(tcp);
        }
    }

    private async Task Incoming(TcpClient tcp)
    {
        IPAddress address = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
        try
        {
            Tune(tcp);
            NetworkStream raw = tcp.GetStream();
            string? line = await ReadLineAsync(raw, 8192, TimeSpan.FromSeconds(5));
            KdePacket? p = line == null ? null : KdeProtocol.Parse(line);
            string deviceId = p?.Str("deviceId") ?? "";
            string target = p?.Str("targetDeviceId") ?? "";
            if (p == null || p.Type != KdeProtocol.Identity || !KdeProtocol.IsValidDeviceId(deviceId) || deviceId == _id
                || p.Long("protocolVersion") < KdeProtocol.ProtocolVersion || (target.Length > 0 && target != _id))
            {
                tcp.Dispose();
                return;
            }
            var remote = new Peer();
            var ssl = new SslStream(raw, false, (_, c, _, _) => Accept(c, deviceId, remote), (_, _, _, _, _) => _cert);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = deviceId,
                ClientCertificates = new X509CertificateCollection { _cert },
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, _stop.Token).WaitAsync(TimeSpan.FromSeconds(10));
            await Finish(tcp, ssl, remote, deviceId, address);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"входящее подключение {address} не удалось: {ex.Message}");
            tcp.Dispose();
        }
    }

    /// <summary>
    /// Сертификат телефона: у сопряжённого — ровно тот, что запомнили при сопряжении; у нового — любой самоподписанный
    /// (доверие появится только после сопряжения, которое подтверждают на обоих устройствах).
    /// </summary>
    private sealed class Peer
    {
        public X509Certificate2? Cert;
    }

    private bool Accept(X509Certificate? cert, string? deviceId, Peer remote)
    {
        if (cert == null) return false;
        var c = new X509Certificate2(cert);
        remote.Cert = c;
        string cn = c.GetNameInfo(X509NameType.SimpleName, false);
        if (deviceId != null && cn != deviceId) return false;
        byte[]? known = deviceId == null ? null : _trusted(deviceId);
        return known == null || known.AsSpan().SequenceEqual(c.RawData);
    }

    /// <summary>После TLS обе стороны ещё раз шлют полную личность — уже шифрованно.</summary>
    private async Task Finish(TcpClient tcp, SslStream ssl, Peer peer, string? expectedId, IPAddress address)
    {
        X509Certificate2? remote = peer.Cert;
        byte[] me = Encoding.UTF8.GetBytes(KdeProtocol.Serialize(KdeProtocol.IdentityPacket(_id, _name)));
        await ssl.WriteAsync(me, _stop.Token);
        await ssl.FlushAsync(_stop.Token);
        string? line = await ReadLineAsync(ssl, 8192, TimeSpan.FromSeconds(5));
        KdePacket? id = line == null ? null : KdeProtocol.Parse(line);
        string deviceId = id?.Str("deviceId") ?? "";
        if (id == null || id.Type != KdeProtocol.Identity || remote == null
            || (expectedId != null && deviceId != expectedId)
            || remote.GetNameInfo(X509NameType.SimpleName, false) != deviceId
            || (_trusted(deviceId) is { } known && !known.AsSpan().SequenceEqual(remote.RawData)))
        {
            Log?.Invoke($"{address}: личность после TLS не сходится — отключаюсь");
            ssl.Dispose();
            tcp.Dispose();
            return;
        }
        var link = new KdeLink(this, tcp, ssl, remote, deviceId, KdeProtocol.CleanName(id.Str("deviceName") ?? ""),
            id.Str("deviceType") ?? "phone", address);
        if (_links.TryRemove(deviceId, out KdeLink? old)) old.Close(silent: true);
        _links[deviceId] = link;
        Log?.Invoke($"на связи: {link.Name} ({address})");
        Connected?.Invoke(link);
        _ = link.ReadLoop(_stop.Token);
    }

    internal void OnPacket(KdeLink link, KdePacket p) => Packet?.Invoke(link, p);

    internal void OnClosed(KdeLink link, bool silent)
    {
        _links.TryRemove(new KeyValuePair<string, KdeLink>(link.DeviceId, link));
        if (!silent) Disconnected?.Invoke(link);
    }

    internal X509Certificate2 Certificate => _cert;
    internal CancellationToken Stopping => _stop.Token;

    private static void Tune(TcpClient tcp)
    {
        tcp.NoDelay = true;
        try
        {
            Socket s = tcp.Client;
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
            s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch
        {
            // старая Windows без этих настроек — обычный keep-alive
        }
    }

    /// <summary>Строка до '\n' (не больше max байт). null — время вышло, соединение закрылось или строка слишком длинная.</summary>
    internal static async Task<string?> ReadLineAsync(Stream s, int max, TimeSpan? timeout, CancellationToken token = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (timeout != null) cts.CancelAfter(timeout.Value);
        var buf = new MemoryStream();
        var one = new byte[1];
        try
        {
            while (true)
            {
                int n = await s.ReadAsync(one, cts.Token);
                if (n == 0) return null;
                if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(buf.GetBuffer(), 0, (int)buf.Length);
                buf.WriteByte(one[0]);
                if (buf.Length > max) return null;
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _udp?.Dispose(); } catch { /* уже закрыт */ }
        try { _tcp?.Stop(); } catch { /* уже закрыт */ }
        foreach (KdeLink l in _links.Values.ToList()) l.Close(silent: true);
    }
}

/// <summary>Шифрованное соединение с одним устройством.</summary>
public sealed class KdeLink
{
    private readonly KdeConnectHost _host;
    private readonly TcpClient _tcp;
    private readonly SslStream _ssl;
    private readonly SemaphoreSlim _write = new(1, 1);
    private int _closed;

    internal KdeLink(KdeConnectHost host, TcpClient tcp, SslStream ssl, X509Certificate2 cert, string id, string name, string type, IPAddress address)
    {
        _host = host;
        _tcp = tcp;
        _ssl = ssl;
        Certificate = cert;
        DeviceId = id;
        Name = name.Length > 0 ? name : "Телефон";
        DeviceType = type;
        Address = address;
    }

    public string DeviceId { get; }
    public string Name { get; }
    public string DeviceType { get; }
    public IPAddress Address { get; }
    public X509Certificate2 Certificate { get; }
    public bool IsOpen => _closed == 0;

    public async Task<bool> SendAsync(KdePacket p)
    {
        if (_closed != 0) return false;
        byte[] data = Encoding.UTF8.GetBytes(KdeProtocol.Serialize(p));
        await _write.WaitAsync();
        try
        {
            await _ssl.WriteAsync(data);
            await _ssl.FlushAsync();
            return true;
        }
        catch
        {
            Close(silent: false);
            return false;
        }
        finally
        {
            _write.Release();
        }
    }

    internal async Task ReadLoop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                // 1 МБ на пакет с запасом: уведомления с длинным текстом
                string? line = await KdeConnectHost.ReadLineAsync(_ssl, 1 << 20, null, token);
                if (line == null) break;
                if (line.Trim().Length == 0) continue;
                KdePacket? p = KdeProtocol.Parse(line);
                if (p != null) _host.OnPacket(this, p);
            }
        }
        catch
        {
            // разрыв
        }
        Close(silent: false);
    }

    public void Close(bool silent)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;
        try { _ssl.Dispose(); } catch { /* уже закрыт */ }
        try { _tcp.Dispose(); } catch { /* уже закрыт */ }
        _host.OnClosed(this, silent);
    }

    /// <summary>
    /// Отправить файл: открываем порт 1739–1764, шлём пакет с размером и портом, телефон подключается и сам качает
    /// (мы — TLS-сервер, его сертификат должен совпасть с сертификатом этого соединения).
    /// </summary>
    public async Task SendFileAsync(string path, IProgress<double>? progress = null, CancellationToken token = default)
    {
        var info = new FileInfo(path);
        TcpListener? listener = null;
        int port = 0;
        for (int p = KdeProtocol.MinPayloadPort; p <= KdeProtocol.MaxPayloadPort && listener == null; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, p);
                l.Start();
                listener = l;
                port = p;
            }
            catch (SocketException)
            {
                // занят
            }
        }
        if (listener == null) throw new IOException("Нет свободного порта для передачи файла");
        try
        {
            if (!await SendAsync(KdeProtocol.ShareFile(info.Name, info.Length, port, info.CreationTime, info.LastWriteTime)))
                throw new IOException("Телефон отключился");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            TcpClient client;
            while (true)
            {
                client = await listener.AcceptTcpClientAsync(cts.Token);
                IPAddress from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
                if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
                if (from.Equals(Address)) break;
                client.Dispose(); // чужой адрес — не наш телефон
            }
            using (client)
            {
                var ssl = new SslStream(client.GetStream(), false,
                    (_, c, _, _) => c != null && c.GetRawCertData().AsSpan().SequenceEqual(Certificate.RawData));
                await using (ssl)
                {
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _host.Certificate,
                        ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    }, token);
                    await using FileStream file = File.OpenRead(path);
                    var buffer = new byte[81920];
                    long sent = 0;
                    int n;
                    while ((n = await file.ReadAsync(buffer, token)) > 0)
                    {
                        await ssl.WriteAsync(buffer.AsMemory(0, n), token);
                        sent += n;
                        progress?.Report(info.Length == 0 ? 1 : sent / (double)info.Length);
                    }
                    await ssl.FlushAsync(token);
                    await ssl.ShutdownAsync();
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }
}
