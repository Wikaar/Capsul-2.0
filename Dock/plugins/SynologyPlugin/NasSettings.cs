using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SynologyPlugin;

/// <summary>Адрес NAS и вход. Хранится в папке данных плагина; пароль — зашифрованным DPAPI для вашей учётной записи Windows.</summary>
public sealed class NasSettings
{
    public string Url { get; set; } = "";
    public string User { get; set; } = "";
    public string PasswordProtected { get; set; } = "";
    /// <summary>Доверять сертификату NAS (самоподписанный в локальной сети).</summary>
    public bool TrustCertificate { get; set; }
    /// <summary>Сообщать карточкой: контейнер остановился, место кончается, NAS пропал.</summary>
    public bool Alerts { get; set; } = true;
    /// <summary>Свободно меньше этого — предупредить.</summary>
    public int LowSpacePercent { get; set; } = 10;

    [JsonIgnore]
    public string Password
    {
        get
        {
            if (PasswordProtected.Length == 0) return "";
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(PasswordProtected), null, DataProtectionScope.CurrentUser));
            }
            catch
            {
                return "";
            }
        }
        set => PasswordProtected = value.Length == 0 ? "" :
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    [JsonIgnore]
    public bool Configured => Url.Length > 0 && User.Length > 0 && PasswordProtected.Length > 0;

    public static NasSettings Load(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "settings.json");
            if (File.Exists(path)) return JsonSerializer.Deserialize<NasSettings>(File.ReadAllText(path)) ?? new NasSettings();
        }
        catch
        {
            // испорчен — начинаем заново
        }
        return new NasSettings();
    }

    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
