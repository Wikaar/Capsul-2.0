using System.Diagnostics;
using System.Text.Json;

namespace Capsule.Agents;

/// <summary>
/// Windows app control using shell execution and graceful top-level window closure.
/// Resolves common Start Menu shortcuts so natural names such as "Discord" work
/// even when the executable directory is not on PATH.
/// </summary>
public sealed class WindowsApplicationControl
{
    public Task<string> OpenAsync(string target, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var value = target.Trim();
        if (value.Length > 512) throw new ArgumentOutOfRangeException(nameof(target));

        var resolved = ResolveStartMenuShortcut(value) ?? value;
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = resolved,
            UseShellExecute = true
        });
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            status = process is null ? "requested" : "started",
            target = value,
            resolvedTarget = resolved,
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
                var processName = process.ProcessName;
                var windowTitle = process.MainWindowTitle;
                if (!processName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !windowTitle.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (process.MainWindowHandle == IntPtr.Zero)
                    continue;

                var pid = process.Id;
                var requested = process.CloseMainWindow();
                matches.Add(new
                {
                    processId = pid,
                    processName,
                    windowTitle,
                    closeRequested = requested
                });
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

    private static string? ResolveStartMenuShortcut(string appName)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        }.Where(Directory.Exists);

        foreach (var root in roots)
        {
            try
            {
                var match = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories)
                    .FirstOrDefault(path => Path.GetFileNameWithoutExtension(path)
                        .Equals(appName, StringComparison.OrdinalIgnoreCase));
                if (match is not null) return match;
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        return null;
    }
}
