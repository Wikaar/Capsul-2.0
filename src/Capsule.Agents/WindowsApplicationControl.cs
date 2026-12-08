using System.Diagnostics;
using System.Text.Json;

namespace Capsule.Agents;

/// <summary>
/// Basic Windows application control: launch a registered app/URL or request
/// graceful closure of matching top-level application windows.
/// </summary>
public sealed class WindowsApplicationControl
{
    public Task<string> OpenAsync(string target, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var value = target.Trim();
        if (value.Length > 512) throw new ArgumentOutOfRangeException(nameof(target));
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = value,
            UseShellExecute = true
        });
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            status = process is null ? "requested" : "started",
            target = value,
            processId = process?.Id
        }));
    }

    public Task<string> CloseAsync(string processOrWindowName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(processOrWindowName);
        var query = Path.GetFileNameWithoutExtension(processOrWindowName.Trim());
        if (query.Length > 128) throw new ArgumentOutOfRangeException(nameof(processOrWindowName));

        var matches = new List<object>();
        foreach (var process in Process.GetProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!process.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !process.MainWindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (process.MainWindowHandle == IntPtr.Zero)
                    continue;

                var title = process.MainWindowTitle;
                var pid = process.Id;
                var requested = process.CloseMainWindow();
                matches.Add(new { processId = pid, processName = process.ProcessName,
                    windowTitle = title, closeRequested = requested });
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally { process.Dispose(); }
        }

        return Task.FromResult(JsonSerializer.Serialize(new
        {
            status = matches.Count == 0 ? "not_found" : "close_requested",
            query,
            matches
        }));
    }
}
