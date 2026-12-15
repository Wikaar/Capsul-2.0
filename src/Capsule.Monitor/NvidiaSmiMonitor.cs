using System.Diagnostics;
using System.Globalization;

namespace Capsule.Monitor;

/// <summary>Optional NVIDIA telemetry adapter using the driver's nvidia-smi utility.</summary>
public static class NvidiaSmiMonitor
{
    public static async Task<(double? Utilization, double? TemperatureCelsius, double? MemoryUsedBytes, double? MemoryTotalBytes)> CaptureAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var executable = FindExecutable();
        if (executable is null) return (null, null, null, null);

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = false
                }
            };
            foreach (var argument in new[]
            {
                "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu",
                "--format=csv,noheader,nounits"
            })
                process.StartInfo.ArgumentList.Add(argument);

            if (!process.Start()) return (null, null, null, null);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw;
            }
            var output = await outputTask;
            if (process.ExitCode != 0) return (null, null, null, null);

            var line = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (line is null) return (null, null, null, null);
            var values = line.Split(',').Select(x => x.Trim()).ToArray();
            if (values.Length < 4) return (null, null, null, null);

            static double? Number(string value) =>
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

            var utilization = Number(values[0]);
            var memoryUsed = Number(values[1]);
            var memoryTotal = Number(values[2]);
            var temperature = Number(values[3]);
            return (
                utilization,
                temperature,
                memoryUsed.HasValue ? memoryUsed.Value * 1024d * 1024d : null,
                memoryTotal.HasValue ? memoryTotal.Value * 1024d * 1024d : null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, null, null, null);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return (null, null, null, null);
        }
    }

    private static string? FindExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}