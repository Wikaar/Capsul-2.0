using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WikarIsland.Services;

namespace CapsulDock.Services;

/// <summary>
/// Связь с помощником датчиков CapsulSensors.exe: он работает с правами администратора (задача планировщика),
/// Док — нет. Док только читает показания из именованного канала; помощник ничего от Дока не принимает.
/// Включается один раз из настроек Дока (один запрос UAC — создать задачу планировщика).
/// </summary>
public static class SensorBridge
{
    public const string TaskName = @"Capsul Dock\CapsulSensors";
    public const string PawnIoUrl = "https://github.com/namazso/PawnIO.Setup/releases";

    private static readonly object Gate = new();
    private static (ChipStats? cpu, ChipStats? gpu)? _last;
    private static DateTime _lastAt = DateTime.MinValue;
    private static DateTime _retryAt = DateTime.MinValue;

    /// <summary>Помощник ответил в последние 10 секунд.</summary>
    public static bool Running => DateTime.Now - _lastAt < TimeSpan.FromSeconds(10);

    /// <summary>Помощник работает, а температуры CPU нет — не установлен драйвер PawnIO.</summary>
    public static bool NoDriver { get; private set; }

    /// <summary>Помощник в релизе: sensors\CapsulSensors.exe рядом с Доком (папка пользователя — только как источник копии).</summary>
    public static string BundledExe => Path.Combine(AppContext.BaseDirectory, "sensors", "CapsulSensors.exe");

    /// <summary>
    /// Куда помощник ставится: Program Files\Capsul Dock\Sensors. Писать туда может только администратор, поэтому
    /// задача «с наивысшими правами» не запустит подменённый файл (раньше она запускала exe из папки Дока,
    /// которую может менять любая программа пользователя, — это была лазейка к правам администратора).
    /// </summary>
    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Capsul Dock", "Sensors");

    public static string InstalledExe => Path.Combine(InstallDir, "CapsulSensors.exe");

    /// <summary>
    /// Задача есть, но помощник надо поставить заново: старая установка (запуск из папки Дока)
    /// или в релизе новая версия помощника. Кнопка в настройках — «Обновить помощник».
    /// </summary>
    public static bool NeedsRefresh()
    {
        try
        {
            if (!File.Exists(InstalledExe)) return true;
            if (!File.Exists(BundledExe)) return false;
            return !SameFile(InstalledExe, BundledExe);
        }
        catch
        {
            return false;
        }
    }

    private static bool SameFile(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;
        using FileStream sa = fa.OpenRead();
        using FileStream sb = fb.OpenRead();
        return System.Security.Cryptography.SHA256.HashData(sa).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(sb));
    }

    private static string PipeName
    {
        get
        {
            try { return "CapsulDock.Sensors." + WindowsIdentity.GetCurrent().User?.Value; }
            catch { return "CapsulDock.Sensors"; }
        }
    }

    /// <summary>Для SystemMonitorService.External: показания помощника или null (нет помощника — Док обходится своими).</summary>
    public static (ChipStats? cpu, ChipStats? gpu)? Read()
    {
        lock (Gate)
        {
            if (DateTime.Now - _lastAt < TimeSpan.FromSeconds(1)) return _last;
            if (DateTime.Now < _retryAt) return Running ? _last : null;
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.In);
                client.Connect(200);
                using var reader = new StreamReader(client, Encoding.UTF8);
                Task<string?> line = reader.ReadLineAsync();
                if (!line.Wait(500) || line.Result is not { Length: > 0 } json) throw new TimeoutException();
                JsonNode? root = JsonNode.Parse(json);
                _last = (Chip(root?["cpu"]), Chip(root?["gpu"]));
                NoDriver = root?["driver"]?.GetValue<bool>() == false;
                _lastAt = DateTime.Now;
                return _last;
            }
            catch
            {
                _retryAt = DateTime.Now.AddSeconds(15); // помощника нет — не стучимся каждую секунду
                return null;
            }
        }
    }

    private static ChipStats? Chip(JsonNode? n)
    {
        if (n is not JsonObject o) return null;
        static double? D(JsonNode? v) => v is JsonValue x && x.TryGetValue(out double d) ? d : null;
        return new ChipStats
        {
            Name = o["name"]?.ToString() ?? "",
            Temperature = D(o["temp"]),
            ClockMHz = D(o["clock"]),
            Power = D(o["power"]),
            Load = D(o["load"]),
        };
    }

    // ---------- задача планировщика ----------

    /// <summary>Задача «CapsulSensors» уже создана (проверка без прав администратора).</summary>
    public static bool Installed()
    {
        try
        {
            using Process? p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (p == null) return false;
            p.WaitForExit(5000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// При запуске Дока: задача есть — запускаем помощник (без UAC: задача сама с наивысшими правами).
    /// Помощник выходит, когда Док закрыт, — иначе обновление Дока не смогло бы заменить файлы.
    /// </summary>
    public static void StartIfInstalled()
    {
        try
        {
            if (!Installed()) return;
            using Process? p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Run /TN \"{TaskName}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            p?.WaitForExit(5000);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>
    /// Скопировать помощник в Program Files, создать задачу «при входе в систему, с наивысшими правами» и сразу запустить.
    /// Один запрос UAC. false — отказались в окне UAC или нет файла помощника.
    /// </summary>
    public static bool Install(out string error)
    {
        error = "";
        string source = Path.GetDirectoryName(BundledExe)!;
        if (!File.Exists(BundledExe))
        {
            error = "Нет файла sensors\\CapsulSensors.exe рядом с Доком — переустановите Док из релиза.";
            return false;
        }
        string user;
        try { user = WindowsIdentity.GetCurrent().Name; }
        catch { user = Environment.UserDomainName + "\\" + Environment.UserName; }
        string dock = AppContext.BaseDirectory.TrimEnd('\\');

        // Всё одной командой PowerShell с повышением, без временных файлов: файл задачи во %TEMP%
        // могла бы подменить любая программа пользователя между записью и чтением с правами администратора.
        string script = $$"""
            $ErrorActionPreference = 'Stop'
            $src = {{Q(source)}}; $dst = {{Q(InstallDir)}}; $dock = {{Q(dock)}}; $user = {{Q(user)}}
            Stop-ScheduledTask -TaskPath {{Q(TaskPath)}} -TaskName {{Q(TaskLeaf)}} -ErrorAction SilentlyContinue
            Get-Process -Name CapsulSensors -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 500
            New-Item -ItemType Directory -Force -Path $dst | Out-Null
            Copy-Item -Path (Join-Path $src '*') -Destination $dst -Recurse -Force
            $exe = Join-Path $dst 'CapsulSensors.exe'
            $action = New-ScheduledTaskAction -Execute $exe -Argument ('--dock "' + $dock + '"') -WorkingDirectory $dst
            $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
            $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero)
            Register-ScheduledTask -TaskPath {{Q(TaskPath)}} -TaskName {{Q(TaskLeaf)}} -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'Capsul Dock: датчики температуры CPU/GPU (только чтение, для виджета «Система»).' -Force | Out-Null
            # старый помощник лежал прямо в папке Дока — убираем, чтобы его больше никто не запускал
            Remove-Item -LiteralPath (Join-Path $dock 'CapsulSensors.exe') -Force -ErrorAction SilentlyContinue
            Start-ScheduledTask -TaskPath {{Q(TaskPath)}} -TaskName {{Q(TaskLeaf)}}
            """;
        return RunElevatedPowerShell(script, out error);
    }

    /// <summary>Остановить помощник, удалить задачу и его папку в Program Files. Один запрос UAC.</summary>
    public static bool Uninstall(out string error)
    {
        string script = $$"""
            $ErrorActionPreference = 'Stop'
            Stop-ScheduledTask -TaskPath {{Q(TaskPath)}} -TaskName {{Q(TaskLeaf)}} -ErrorAction SilentlyContinue
            Get-Process -Name CapsulSensors -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            Unregister-ScheduledTask -TaskPath {{Q(TaskPath)}} -TaskName {{Q(TaskLeaf)}} -Confirm:$false -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 500
            Remove-Item -LiteralPath {{Q(InstallDir)}} -Recurse -Force -ErrorAction SilentlyContinue
            """;
        bool ok = RunElevatedPowerShell(script, out error);
        if (ok)
        {
            lock (Gate)
            {
                _last = null;
                _lastAt = DateTime.MinValue;
            }
        }
        return ok;
    }

    private const string TaskPath = @"\Capsul Dock\";
    private const string TaskLeaf = "CapsulSensors";

    /// <summary>Строка PowerShell в одинарных кавычках (внутри одинарная кавычка удваивается).</summary>
    internal static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    private static bool RunElevatedPowerShell(string script, out string error)
    {
        error = "";
        try
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            using Process? p = Process.Start(new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded)
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) return false;
            p.WaitForExit(60000);
            if (p.HasExited && p.ExitCode != 0) error = $"PowerShell завершился с кодом {p.ExitCode}";
            return p.HasExited && p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            error = "Отменено в окне UAC.";
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            error = ex.Message;
            return false;
        }
    }
}
