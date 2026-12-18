using System.IO;
using System.Text;

namespace Pcus.Core;

/// <summary>
/// Simple file log: %AppData%\PCUS\logs\pcus.log
/// So errors on a user's computer can be examined later. If the log can't be written, the app is not affected.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private const long MaxBytes = 1024 * 1024; // Above 1 MB the old log is kept as .old

    public static string Folder { get; } = Path.Combine(AppPaths.DataFolder, "logs");
    public static string FilePath { get; } = Path.Combine(Folder, "pcus.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var old = FilePath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // If the log can't be written (disk full, no permission), continue silently
        }
    }
}

public static class AppPaths
{
    /// <summary>%AppData%\PCUS — settings and logs.</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCUS");
}
