namespace Xplorer64Link;

/// <summary>
/// The N64 boot checksum (CRC1/CRC2 at 10h in the header) over 1 MB from 1000h, the way the
/// boot code of each CIC computes it. Used to check a game dump: a good dump matches its header
/// for one of the CIC variants.
/// </summary>
public static class N64Checksum
{
    private static readonly (string Cic, uint Seed)[] Variants =
    [
        ("6102", 0xF8CA4DDC),   // also 6101
        ("6103", 0xA3886759),
        ("6105", 0xDF26F436),
        ("6106", 0x1FEA617A),
    ];

    /// <summary>The checksum for one CIC variant ("6102", "6103", "6105", "6106").</summary>
    public static (uint Crc1, uint Crc2) Compute(ReadOnlySpan<byte> rom, string cic)
    {
        if (rom.Length < 0x101000) throw new ArgumentException("The checksum needs at least 1 MB + 4 KB of ROM.");
        uint seed = Variants.First(v => v.Cic == cic).Seed;
        uint t1 = seed, t2 = seed, t3 = seed, t4 = seed, t5 = seed, t6 = seed;
        for (int i = 0x1000; i < 0x101000; i += 4)
        {
            uint d = Word(rom, i);
            if (t6 + d < t6) t4++;
            t6 += d;
            t3 ^= d;
            uint r = System.Numerics.BitOperations.RotateLeft(d, (int)(d & 0x1F));
            t5 += r;
            if (t2 > d) t2 ^= r;
            else t2 ^= t6 ^ d;
            if (cic == "6105") t1 += Word(rom, 0x0750 + (i & 0xFF)) ^ d;
            else t1 += t5 ^ d;
        }
        return cic switch
        {
            "6103" => ((t6 ^ t4) + t3, (t5 ^ t2) + t1),
            "6106" => (t6 * t4 + t3, t5 * t2 + t1),
            _ => (t6 ^ t4 ^ t3, t5 ^ t2 ^ t1),
        };
    }

    /// <summary>
    /// Checks the dump against its header: the CIC variant whose checksum matches, or null if none
    /// does (bad dump, or a ROM with an unusual CIC).
    /// </summary>
    public static string? Verify(ReadOnlySpan<byte> rom)
    {
        uint crc1 = Word(rom, 0x10), crc2 = Word(rom, 0x14);
        foreach (var (cic, _) in Variants)
            if (Compute(rom, cic) == (crc1, crc2)) return cic;
        return null;
    }

    private static uint Word(ReadOnlySpan<byte> b, int i) =>
        (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);
}
