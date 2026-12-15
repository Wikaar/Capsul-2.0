using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace CapsulSensors;

/// <summary>
/// Помощник датчиков Capsul Dock. Работает с правами администратора (задача планировщика «при входе в систему»),
/// потому что температура процессора без них не читается, а сам Док от администратора запускать нельзя:
/// Windows (UIPI) не даёт перетаскивать файлы из Проводника в окна с повышенными правами.
///
/// Что делает: по запросу Дока читает датчики LibreHardwareMonitor (температура, частота, мощность, нагрузка CPU и GPU)
/// и отдаёт одну строку JSON в именованный канал. Канал доступен только текущему пользователю и не по сети;
/// помощник из канала ничего не читает — команд нет, только показания. Датчики опрашиваются только при запросе.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(1.2);

    /// <summary>Папка Дока: помощник установлен отдельно (Program Files), а ждёт CapsulDock.exe из папки, где лежит Док.</summary>
    private static string _dockFolder = AppContext.BaseDirectory.TrimEnd('\\');

    private static int Main(string[] args)
    {
        int i = Array.IndexOf(args, "--dock");
        if (i >= 0 && i + 1 < args.Length && args[i + 1].Trim().Length > 0) _dockFolder = args[i + 1].Trim().TrimEnd('\\');

        using var single = new Mutex(true, @"Local\CapsulDock.Sensors", out bool first);
        if (!first) return 0; // уже работает

        SecurityIdentifier user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("нет пользователя");
        string pipe = "CapsulDock.Sensors." + user.Value;

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny)); // только с этого компьютера

        // Док закрыт — выходим, чтобы обновление Дока могло заменить файлы в его папке (помощник держит их открытыми).
        // Док при запуске снова запускает задачу; при входе в систему ждём его до 3 минут.
        new Thread(WatchDock) { IsBackground = true }.Start();

        Computer computer = Open();
        string json = "";
        DateTime readAt = DateTime.MinValue;
        int errors = 0;

        while (true)
        {
            try
            {
                using NamedPipeServerStream server = NamedPipeServerStreamAcl.Create(pipe, PipeDirection.Out, 1,
                    PipeTransmissionMode.Byte, PipeOptions.None, 0, 4096, security);
                server.WaitForConnection();
                if (DateTime.Now - readAt > Fresh)
                {
                    json = Read(computer);
                    readAt = DateTime.Now;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
                server.Write(bytes, 0, bytes.Length);
                server.Flush();
                try { server.WaitForPipeDrain(); } catch (IOException) { /* Док уже прочитал и закрыл */ }
                errors = 0;
            }
            catch (Exception ex)
            {
                Log(ex);
                // канал занят чужим процессом или что-то сломалось — не крутимся вхолостую
                Thread.Sleep(Math.Min(60_000, 1000 * ++errors));
            }
        }
    }

    private static void WatchDock()
    {
        string folder = _dockFolder;
        DateTime started = DateTime.Now;
        bool seen = false;
        int missing = 0;
        while (true)
        {
            Thread.Sleep(2000);
            bool dock = DockRunning(folder);
            seen |= dock;
            missing = dock ? 0 : missing + 1;
            // Док был и пропал на 4 секунды — или так и не появился за 3 минуты после старта
            if ((seen && missing >= 2) || (!seen && DateTime.Now - started > TimeSpan.FromMinutes(3)))
                Environment.Exit(0);
        }
    }

    /// <summary>Запущен CapsulDock.exe именно из нашей папки (при обновлении новая версия работает из временной папки — её не считаем).</summary>
    private static bool DockRunning(string folder)
    {
        foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("CapsulDock"))
        {
            using (p)
            {
                try
                {
                    string? exe = p.MainModule?.FileName;
                    if (exe != null && string.Equals(Path.GetDirectoryName(exe)?.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch
                {
                    return true; // не смогли прочитать путь — лучше считать, что Док есть
                }
            }
        }
        return false;
    }

    private static Computer Open()
    {
        var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true };
        try
        {
            computer.Open();
        }
        catch (Exception ex)
        {
            Log(ex);
        }
        return computer;
    }

    private static void Update(IHardware hw)
    {
        hw.Update();
        foreach (IHardware sub in hw.SubHardware) Update(sub);
    }

    private static IEnumerable<ISensor> All(IHardware hw) => hw.Sensors.Concat(hw.SubHardware.SelectMany(All));

    private static double? Value(List<ISensor> sensors, SensorType type, params string[] names)
    {
        foreach (string name in names)
        {
            ISensor? s = sensors.FirstOrDefault(x => x.SensorType == type && x.Value.HasValue && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (s == null) continue;
            // без драйвера PawnIO датчики процессора отдают 0 — это «нет данных» (нагрузка 0% — честные данные)
            if (type != SensorType.Load && s.Value <= 0) return null;
            return Math.Round(s.Value!.Value, 1);
        }
        return null;
    }

    private static string Read(Computer computer)
    {
        var root = new JsonObject
        {
            ["at"] = DateTime.Now.ToString("o"),
            ["admin"] = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),
        };
        try
        {
            JsonObject? gpu = null;
            HardwareType gpuType = HardwareType.GpuIntel;
            foreach (IHardware hw in computer.Hardware)
            {
                Update(hw);
                List<ISensor> s = All(hw).ToList();
                if (hw.HardwareType == HardwareType.Cpu && root["cpu"] == null)
                {
                    double? temp = Value(s, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core (Tdie)", "Core (Tctl)", "Core Average", "Core Max");
                    temp ??= s.Where(x => x.SensorType == SensorType.Temperature && x.Value is > 0 and < 150).Select(x => (double?)Math.Round(x.Value!.Value, 1)).Max();
                    double? clock = s.Where(x => x.SensorType == SensorType.Clock && x.Name.StartsWith("Core", StringComparison.Ordinal) && x.Value > 0)
                        .Select(x => (double?)Math.Round(x.Value!.Value)).Max();
                    root["cpu"] = Chip(hw.Name, temp, clock, Value(s, SensorType.Power, "Package", "CPU Package"), Value(s, SensorType.Load, "CPU Total"));
                }
                else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel
                         && (gpu == null || (gpuType == HardwareType.GpuIntel && hw.HardwareType != HardwareType.GpuIntel)))
                {
                    gpuType = hw.HardwareType;
                    gpu = Chip(hw.Name,
                        Value(s, SensorType.Temperature, "GPU Core", "GPU Hot Spot"),
                        Value(s, SensorType.Clock, "GPU Core"),
                        Value(s, SensorType.Power, "GPU Package", "GPU Power", "GPU Core"),
                        Value(s, SensorType.Load, "GPU Core", "D3D 3D"));
                }
            }
            if (gpu != null) root["gpu"] = gpu;
            // права есть, а температуры процессора нет — не установлен драйвер PawnIO
            root["driver"] = root["cpu"]?["temp"] != null;
        }
        catch (Exception ex)
        {
            Log(ex);
            root["error"] = ex.Message;
        }
        return root.ToJsonString();
    }

    private static JsonObject Chip(string name, double? temp, double? clock, double? power, double? load) => new()
    {
        ["name"] = name,
        ["temp"] = temp,
        ["clock"] = clock,
        ["power"] = power,
        ["load"] = load,
    };

    private static void Log(Exception ex)
    {
        try
        {
            // журнал — рядом с помощником (Program Files, писать туда может только администратор):
            // в папку пользователя процесс администратора не пишет — её можно подменить ссылкой на системный файл
            string file = Path.Combine(AppContext.BaseDirectory, "sensors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex.GetType().Name}: {ex.Message}\n");
        }
        catch
        {
            // журнал не главное
        }
    }
}
