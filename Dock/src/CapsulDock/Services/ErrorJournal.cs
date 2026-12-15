using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace CapsulDock.Services;

internal sealed class ErrorJournal(string path)
{
    private readonly object _gate = new();

    public void Record(string component, Exception error)
    {
        try
        {
            var entry = new StringBuilder($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {component}");
            // Messages, file names and exception data may contain private request details.
            Exception? current = error;
            for (int i = 0; current != null && i < 5; i++, current = current.InnerException)
            {
                entry.Append($" {current.GetType().FullName} (0x{current.HResult:X8})");
                var trace = new StackTrace(current, false);
                for (int j = 0; j < Math.Min(trace.FrameCount, 8); j++)
                {
                    var method = trace.GetFrame(j)?.GetMethod();
                    if (method != null) entry.Append($"\n  {method.DeclaringType?.FullName}.{method.Name}");
                }
            }
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length >= 1_000_000)
                    File.WriteAllText(path, entry + "\n\n");
                else
                    File.AppendAllText(path, entry + "\n\n");
            }
        }
        catch (Exception) { /* A logging failure must not mask the original exception. */ }
    }
}
