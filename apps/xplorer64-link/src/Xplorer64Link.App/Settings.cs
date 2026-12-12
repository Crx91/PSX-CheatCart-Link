namespace Xplorer64Link.App;

/// <summary>Tiny settings store in %APPDATA%\Xplorer64Link (apart from Xplorer Link's folder).</summary>
internal static class Settings
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Xplorer64Link");

    private static string PortFile => Path.Combine(Dir, "lastport.txt");

    /// <summary>The log: status lines and errors (see <see cref="AppLog"/>).</summary>
    public static string LogFile => Path.Combine(Dir, "xplorer64link.log");

    private static string FolderFile => Path.Combine(Dir, "lastfolder.txt");

    public static string? LastPort
    {
        get => Load(PortFile);
        set => Save(PortFile, value);
    }

    /// <summary>Folder of the last saved ROM, if it still exists.</summary>
    public static string? LastFolder
    {
        get => Load(FolderFile) is { Length: > 0 } f && Directory.Exists(f) ? f : null;
        set => Save(FolderFile, value);
    }

    private static string? Load(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
        catch { return null; }
    }

    private static void Save(string file, string? value)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(file, value ?? "");
        }
        catch
        {
            // not important
        }
    }
}
