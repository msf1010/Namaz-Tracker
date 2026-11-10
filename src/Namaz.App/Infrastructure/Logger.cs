using System.IO;
using System.Text;

namespace Namaz.App.Infrastructure;

/// <summary>Small rolling file log under %LOCALAPPDATA%\Namaz\logs. Never logs prayer content
/// beyond dates and prayer names, and never sends anything off the machine.</summary>
public static class Logger
{
    private static readonly object Gate = new();
    private static string? _path;

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null)
        => Write("ERROR", exception is null ? message : $"{message} :: {exception}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                _path ??= Path.Combine(AppPaths.LogDirectory,
                    $"namaz-{DateTime.Now:yyyy-MM}.log");
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never take the application down.
        }
    }
}
