using System.Diagnostics;
using System.Text.Json;

namespace Capsule.Agents;

/// <summary>
/// Windows app control using shell execution and graceful top-level window closure.
/// Resolves common Start Menu shortcuts and conversational references.
/// </summary>
public sealed class WindowsApplicationControl
{
    private string? _lastOpenedTarget;

    public Task<string> OpenAsync(string target, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var value = target.Trim();
        if (value.Length > 512) throw new ArgumentOutOfRangeException(nameof(target));

        var resolved = ResolveStartMenuShortcut(value) ?? value;
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = resolved,
            UseShellExecute = true
        });
        _lastOpenedTarget = value;
        int? processId = null;
        try { processId = process?.Id; }
        catch (InvalidOperationException) { }
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            status = process is null ? "requested" : "started",
            target = value,
            resolvedTarget = resolved,
            processId
        }));
    }

    public Task<string> CloseAsync(string processOrWindowName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(processOrWindowName);
        var query = Path.GetFileNameWithoutExtension(processOrWindowName.Trim());
        if (query.Length > 128) throw new ArgumentOutOfRangeException(nameof(processOrWindowName));

        if (IsRecentReference(query) && !string.IsNullOrWhiteSpace(_lastOpenedTarget))
            query = Path.GetFileNameWithoutExtension(_lastOpenedTarget);

        // An empty name (for example ".exe" or "C:\") would match every window and close all of them.
        if (string.IsNullOrWhiteSpace(query))
            return Task.FromResult(JsonSerializer.Serialize(new { status = "invalid_name", query, matches = Array.Empty<object>() }));

        var processNames = ResolveProcessNames(query);
        var matches = new List<object>();
        var ownProcessId = Environment.ProcessId;
        foreach (var process in Process.GetProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Never close Capsule itself, even when the query matches its name or window title.
                if (process.Id == ownProcessId) continue;
                var processName = process.ProcessName;
                var windowTitle = process.MainWindowTitle;
                var matched = processNames.Any(name =>
                    processName.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                    windowTitle.Contains(name, StringComparison.OrdinalIgnoreCase));
                if (!matched || process.MainWindowHandle == IntPtr.Zero)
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

    private static bool IsRecentReference(string value) =>
        value.Equals("it", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("this", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("that", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("это", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("то", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("его", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("её", StringComparison.OrdinalIgnoreCase);

    private static string[] ResolveProcessNames(string query)
    {
        if (query.Equals("browser", StringComparison.OrdinalIgnoreCase) ||
            query.Equals("браузер", StringComparison.OrdinalIgnoreCase))
            return new[] { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" };
        return new[] { query };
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
