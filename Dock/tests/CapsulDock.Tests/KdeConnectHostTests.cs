using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using CapsulDock.Services.Phone;
using Xunit;

namespace CapsulDock.Tests;

/// <summary>Два «устройства» KDE Connect на loopback: TLS в обе стороны, обмен пакетами, передача файла, доверие по сертификату.</summary>
public class KdeConnectHostTests
{
    private static (string Id, X509Certificate2 Cert) NewDevice()
    {
        string id = KdeProtocol.NewDeviceId();
        return (id, KdeCert.Load(KdeCert.CreatePfx(id)));
    }

    [Fact]
    public void Certificate_names_device()
    {
        var (id, cert) = NewDevice();
        Assert.Equal(id, KdeCert.IdOf(cert));
        Assert.True(cert.HasPrivateKey);
        Assert.Contains("O=KDE", cert.Subject);
    }

    [Fact]
    public async Task Link_packets_and_file()
    {
        var a = NewDevice();
        var b = NewDevice();
        using var hostA = new KdeConnectHost(a.Id, "Компьютер", a.Cert, _ => null);
        using var hostB = new KdeConnectHost(b.Id, "Телефон", b.Cert, _ => null);
        var aSees = new TaskCompletionSource<KdeLink>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bSees = new TaskCompletionSource<KdeLink>(TaskCreationOptions.RunContinuationsAsynchronously);
        var aGot = new TaskCompletionSource<KdePacket>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bGot = new TaskCompletionSource<KdePacket>(TaskCreationOptions.RunContinuationsAsynchronously);
        hostA.Connected += l => aSees.TrySetResult(l);
        hostB.Connected += l => bSees.TrySetResult(l);
        hostA.Packet += (_, p) => aGot.TrySetResult(p);
        hostB.Packet += (_, p) =>
        {
            if (p.Type == KdeProtocol.Share) bGot.TrySetResult(p);
        };
        hostA.Start(udpPort: 0);
        hostB.Start(udpPort: 0);

        await hostB.ConnectAsync(IPAddress.Loopback, hostA.TcpPort, a.Id); // B открывает TCP — B TLS-сервер
        KdeLink linkA = await aSees.Task.WaitAsync(TimeSpan.FromSeconds(15));
        KdeLink linkB = await bSees.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(b.Id, linkA.DeviceId);
        Assert.Equal("Телефон", linkA.Name);
        Assert.Equal(a.Id, linkB.DeviceId);
        Assert.Equal(b.Cert.RawData, linkA.Certificate.RawData);

        Assert.True(await linkB.SendAsync(KdeProtocol.PairRequest(DateTimeOffset.UtcNow)));
        KdePacket pair = await aGot.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(KdeProtocol.IsFreshPairRequest(pair, DateTimeOffset.UtcNow));

        // A отправляет файл B, B качает как KDE Connect: TLS-клиент со своим сертификатом
        string file = Path.Combine(Path.GetTempPath(), $"kde-test-{Guid.NewGuid():N}.bin");
        byte[] data = new byte[300_000];
        new Random(5).NextBytes(data);
        await File.WriteAllBytesAsync(file, data);
        try
        {
            Task send = linkA.SendFileAsync(file);
            KdePacket share = await bGot.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(Path.GetFileName(file), share.Str("filename"));
            Assert.Equal(data.Length, share.PayloadSize);
            int port = (int)share.PayloadTransferInfo!["port"]!;
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            await using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, _) => c != null);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = a.Id,
                ClientCertificates = new X509CertificateCollection { b.Cert },
                LocalCertificateSelectionCallback = (_, _, _, _, _) => b.Cert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });
            var got = new MemoryStream();
            await ssl.CopyToAsync(got).WaitAsync(TimeSpan.FromSeconds(15));
            await send.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(data, got.ToArray());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Rejects_device_with_other_certificate()
    {
        var a = NewDevice();
        var b = NewDevice();
        // A уже сопряжён с B и помнит его сертификат; подключается «B» с чужим ключом
        using var hostA = new KdeConnectHost(a.Id, "Компьютер", a.Cert, id => id == b.Id ? b.Cert.RawData : null);
        var fakeCert = KdeCert.Load(KdeCert.CreatePfx(b.Id));
        using var hostFake = new KdeConnectHost(b.Id, "Подделка", fakeCert, _ => null);
        var connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        hostA.Connected += _ => connected.TrySetResult(true);
        hostA.Start(udpPort: 0);
        hostFake.Start(udpPort: 0);
        await hostFake.ConnectAsync(IPAddress.Loopback, hostA.TcpPort, a.Id);
        await Task.WhenAny(connected.Task, Task.Delay(3000));
        Assert.False(connected.Task.IsCompleted);
        Assert.Empty(hostA.Links);
    }
}
