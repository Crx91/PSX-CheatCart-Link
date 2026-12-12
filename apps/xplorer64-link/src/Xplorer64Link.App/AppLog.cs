namespace Xplorer64Link.App;

/// <summary>
/// A plain text log in %APPDATA%\Xplorer64Link\xplorer64link.log, with a time stamp per line.
/// Above 1 MB the file is moved to xplorer64link.old.log. Logging never throws.
/// </summary>
internal static class AppLog
{
    private const long MaxSize = 1024 * 1024;
    private static readonly object Gate = new();

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                var file = Settings.LogFile;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxSize)
                    File.Move(file, Path.ChangeExtension(file, ".old.log"), overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text.ReplaceLineEndings(" | ")}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a log must never stop the app
        }
    }
}
