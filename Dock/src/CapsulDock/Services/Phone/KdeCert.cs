using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CapsulDock.Services.Phone;

/// <summary>Самоподписанный сертификат компьютера для KDE Connect: CN = id устройства, O = KDE, OU = KDE Connect.</summary>
public static class KdeCert
{
    /// <summary>Новый сертификат (RSA 2048, SHA-256, 10 лет) в виде PFX — так ключ подходит и для TLS Windows (SChannel).</summary>
    public static byte[] CreatePfx(string deviceId)
    {
        using RSA rsa = RSA.Create(2048);
        var name = new X500DistinguishedName($"CN={deviceId}, O=KDE, OU=KDE Connect");
        var req = new CertificateRequest(name, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F; // положительное число
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 cert = req.Create(name, X509SignatureGenerator.CreateForRSA(rsa, RSASignaturePadding.Pkcs1),
            now.AddYears(-1), now.AddYears(10), serial);
        using X509Certificate2 withKey = cert.CopyWithPrivateKey(rsa);
        return withKey.Export(X509ContentType.Pfx);
    }

    public static X509Certificate2 Load(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

    /// <summary>id устройства из сертификата (CN).</summary>
    public static string IdOf(X509Certificate2 cert) => cert.GetNameInfo(X509NameType.SimpleName, false);
}
