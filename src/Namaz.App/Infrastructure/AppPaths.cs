using System.IO;

namespace Namaz.App.Infrastructure;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Namaz");

    public static string DatabasePath => Path.Combine(Root, "namaz.db");

    public static string BackupDirectory => Path.Combine(Root, "backups");

    public static string LogDirectory => Path.Combine(Root, "logs");

    public static string ExportsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Namaz Exports");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(BackupDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
