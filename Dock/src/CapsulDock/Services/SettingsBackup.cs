using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CapsulDock.Services;

/// <summary>
/// Резервная копия настроек Дока и Капсулы (%AppData%\CapsulDock) в выбранную папку — например, сетевую на NAS
/// (\\NAS\backup\CapsulDock). Вручную — кнопками в настройках, по желанию — автокопия раз в день.
/// </summary>
internal static class SettingsBackup
{
    /// <summary>Сколько автокопий хранить в папке (ручные не удаляются).</summary>
    private const int KeepAuto = 14;

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(2) };
    private static bool _busy;

    public static string Root => DockConfig.Folder;

    /// <summary>Проверка автокопии: через 2 минуты после запуска, потом раз в час (NAS мог быть выключен).</summary>
    public static void Start()
    {
        Timer.Tick += async (_, _) =>
        {
            Timer.Interval = TimeSpan.FromHours(1);
            await AutoAsync();
        };
        Timer.Start();
    }

    private static async Task AutoAsync()
    {
        DockConfig c = App.Config;
        if (!c.BackupDaily || string.IsNullOrWhiteSpace(c.BackupFolder)) return;
        if (c.LastBackup is DateTime last && DateTime.Now - last < TimeSpan.FromHours(23)) return;
        try
        {
            await SaveAsync(c.BackupFolder, auto: true);
        }
        catch (Exception ex)
        {
            Log.Write("автокопия настроек не сохранилась: " + ex.Message); // попробуем через час
        }
    }

    /// <summary>Отпечаток учётной записи Windows (хэш SID, сам SID в копию не пишем).</summary>
    private static string UserTag()
    {
        try
        {
            string sid = WindowsIdentity.GetCurrent().User?.Value ?? "";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..16];
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Сохранить копию в папку. Возвращает путь к архиву.</summary>
    public static async Task<string> SaveAsync(string folder, bool auto)
    {
        if (_busy) throw new InvalidOperationException("Копия уже сохраняется");
        _busy = true;
        try
        {
            // всё, что держится в памяти, — на диск
            App.Config.Save();
            WikarIsland.App.Settings?.Save();
            WikarIsland.App.Notes?.Save();

            DateTime now = DateTime.Now;
            string name = auto ? BackupArchive.AutoName(now) : $"CapsulDock-backup-{now:yyyy-MM-dd_HHmm}.zip";
            string zip = Path.Combine(folder, name);
            var manifest = new BackupManifest
            {
                AppVersion = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "",
                Created = now,
                Machine = Environment.MachineName,
                UserTag = UserTag(),
            };
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                BackupArchive.Create(Root, zip, manifest);
                if (auto)
                    foreach (string old in BackupArchive.OldAutoCopies(Directory.GetFiles(folder, "CapsulDock-auto-*.zip"), KeepAuto))
                    {
                        try { File.Delete(old); }
                        catch (IOException) { /* занят — удалим в следующий раз */ }
                    }
            });
            App.Config.LastBackup = now;
            App.Config.Save();
            Log.Write($"копия настроек: {zip} ({manifest.Files} файлов)");
            return zip;
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Что сказать перед восстановлением. Копия с другого компьютера или другой учётной записи: ключи и входы,
    /// зашифрованные DPAPI, здесь не расшифруются — честно предупреждаем, что их нужно ввести заново.
    /// </summary>
    public static string Describe(string zip)
    {
        BackupManifest m = BackupArchive.ReadManifest(zip)
                           ?? throw new InvalidDataException("Это не резервная копия Capsul Dock — в ней нет backup.json");
        var text = new StringBuilder();
        text.Append($"Копия от {m.Created:dd.MM.yyyy HH:mm}, компьютер {m.Machine}, Capsul Dock {m.AppVersion}, файлов: {m.Files}.\n\n");
        text.Append("Текущие настройки Дока и Капсулы (док, виджеты, заметки, свои команды, напоминания…) заменятся данными из копии, " +
                    "затем Capsul Dock перезапустится.");
        bool sameUser = m.UserTag.Length > 0 && m.UserTag == UserTag();
        if (!sameUser || !string.Equals(m.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            text.Append("\n\nКопия сделана на другом компьютере или под другой учётной записью Windows. Ключи API, пароли и входы " +
                        "(ChatGPT, Google, Spotify, Яндекс, eWeLink, NAS…) зашифрованы Windows и здесь не расшифруются — " +
                        "после восстановления их нужно будет ввести заново.");
        return text.ToString();
    }

    /// <summary>Восстановить и перезапуститься. Настройки в памяти больше не сохраняются, чтобы не затереть восстановленные.</summary>
    public static void Restore(string zip)
    {
        DockConfig.Frozen = true;
        WikarIsland.Services.AppSettings.Frozen = true;
        try
        {
            int n = BackupArchive.Restore(zip, Root);
            Log.Write($"восстановлено из копии {zip}: {n} файлов");
        }
        catch
        {
            DockConfig.Frozen = false;
            WikarIsland.Services.AppSettings.Frozen = false;
            throw;
        }
        WikarIsland.App.Restart(saveSettings: false);
    }

    /// <summary>Файлы копий в папке, новые сверху (для подсказки «последняя копия»).</summary>
    public static string? Latest(string folder)
    {
        try
        {
            return Directory.GetFiles(folder, "CapsulDock-*.zip").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }
}
