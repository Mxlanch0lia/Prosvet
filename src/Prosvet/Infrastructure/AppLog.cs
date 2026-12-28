using System.Diagnostics;
using System.IO;

namespace Prosvet.Infrastructure;

/// <summary>Best-effort file log. Logging must never crash the app.</summary>
public static class AppLog
{
    private static readonly Lock Gate = new();
    private static string? _directory;

    public static string LogFile
    {
        get
        {
            var dir = _directory ?? Path.Combine(Path.GetTempPath(), "Prosvet", "logs");
            return Path.Combine(dir, "app.log");
        }
    }

    public static void Configure(string directory)
    {
        lock (Gate) _directory = directory;
    }

    public static void Error(string area, Exception exception) =>
        Write($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ERROR {area}: {exception}");

    public static void Info(string message) =>
        Write($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");

    private static void Write(string line)
    {
        try
        {
            var file = LogFile;
            var dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            lock (Gate) File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"Не удалось записать журнал: {e.Message}");
        }
    }
}
