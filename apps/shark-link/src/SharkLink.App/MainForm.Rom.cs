namespace SharkLink.App;

/// <summary>
/// Dump ROM: the ROM of a Pro 3.2 with the extended firmware, as a backup: flash chip 1 through menu command 68h
/// and, when the firmware has 69h, the 128 KB of chip 2, together the 384 KB image Flash ROM takes. Datel's own
/// firmware does not give out its ROM (see the README, Backups).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>Where ROM backups go: %APPDATA%\SharkLink\rom.</summary>
    private static string RomDir => Path.Combine(Settings.Dir, "rom");

    private async Task DumpRomAsync()
    {
        if (_client is not GameSharkClient) return;
        Directory.CreateDirectory(RomDir);
        using var dlg = new SaveFileDialog
        {
            Filter = "ROM image (*.bin)|*.bin|All files (*.*)|*.*",
            FileName = $"rom_{DateTime.Now:yyyyMMdd_HHmmss}.bin",
            InitialDirectory = RomDir,
            Title = "Save the cartridge's ROM",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        await RunAsync("Reading the cartridge's ROM", (c, p, ct) =>
        {
            var g = c as GameSharkClient ?? throw new SharkException("Not connected to a Pro 3.x.");
            if (g.GetMode(ct) != CartMode.Menu)
                throw new SharkException("The cartridge is not in its main menu. Reset the PS1 to the menu and try again.");
            var rom = ReadRom(g, p, ct, out bool whole);
            File.WriteAllBytes(path, rom);
            string what = RomText(rom);
            uint crc = PsxBios.Crc32(rom);
            return () =>
            {
                var nl = Environment.NewLine;
                SetStatus($"ROM {(whole ? "384 KB" : "chip 1 only, 256 KB")} ({what}) CRC-32 {crc:x8} saved to {path}");
                MessageBox.Show(this,
                    (whole
                        ? $"The whole ROM, 384 KB: flash chip 1 (boot code, menu, code list) and chip 2. Flash ROM can write this file back.{nl}"
                        : $"Flash chip 1 only, 256 KB from 1F000000h: boot code, menu and code list. This firmware cannot read chip 2 " +
                          $"(menu command 69h), so the file is not a whole ROM image.{nl}") +
                    $"{what}{nl}CRC-32: {crc:x8}{nl}{nl}Saved to {path}",
                    "Dump ROM", MessageBoxButtons.OK, whole ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            };
        }, GameSharkClient.RomChip1Size + GameSharkClient.RomChip2Size);
    }

    /// <summary>
    /// Chip 1 (68h, 256 KB) and, when the firmware has 69h, chip 2 (128 KB) behind it: the 384 KB image as
    /// Flash ROM takes it. <paramref name="whole"/> is false when only chip 1 could be read.
    /// </summary>
    private byte[] ReadRom(GameSharkClient g, IProgress<int> p, CancellationToken ct, out bool whole)
    {
        int size1 = GameSharkClient.RomChip1Size, size2 = GameSharkClient.RomChip2Size;
        SetProgressMaximum(size1 + size2);
        var chip1 = g.ReadMemoryMenu(GameSharkClient.RomChip1Address, size1, p, ct);
        whole = false;
        if (g.SupportsChip2Read == false) return chip1;
        byte[] chip2;
        try { chip2 = g.ReadChip2(0, size2, new Progress<int>(n => p.Report(size1 + n)), ct); }
        catch (SharkException) when (g.SupportsChip2Read == false) { return chip1; }
        whole = true;
        return [.. chip1, .. chip2];
    }

    /// <summary>Brand and ROM text of a ROM image, for messages.</summary>
    private static string RomText(byte[] rom)
    {
        string brand = DatelRom.Brand(rom);
        return $"{(brand.Length > 0 ? brand : "unknown brand")}, ROM text \"{GameSharkRom.VersionText(rom)}\"";
    }

    /// <summary>
    /// Before a flash: saves the ROM (chip 1, and chip 2 with 69h) when the cartridge has the extended firmware.
    /// Returns the file, or null when the cartridge has Datel's firmware (then there is no ROM backup).
    /// </summary>
    private string? BackupRomBeforeFlash(GameSharkClient g, IProgress<int> p, CancellationToken ct)
    {
        if (g.SupportsMenuRead == false) return null;
        StatusFromWorker("Before flashing: reading the cartridge's ROM for a backup...");
        byte[] rom;
        bool whole;
        try { rom = ReadRom(g, p, ct, out whole); }
        catch (SharkException) when (g.SupportsMenuRead == false) { return null; }
        Directory.CreateDirectory(RomDir);
        var file = Path.Combine(RomDir, $"rom_before_flash{(whole ? "" : "_chip1")}_{DateTime.Now:yyyyMMdd_HHmmss}.bin");
        File.WriteAllBytes(file, rom);
        return file;
    }
}
