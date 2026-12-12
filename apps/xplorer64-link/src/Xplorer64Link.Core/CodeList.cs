using System.Text;

namespace Xplorer64Link;

/// <summary>
/// The Xplorer 64's game and code list, as stored in its ROM at 30000h-3DFFFh (read by the
/// firmware at 80007434h in v1.067e):
/// <code>
/// game:   name 00, cheat count (1 byte)
/// cheat:  name 00, line count (1 byte; bit 7 is a flag, the firmware masks it off), lines
/// line:   6 bytes, address (4) + value (2), plain or Xploder-encrypted
/// end:    FFh (or 00h) where the next game name would start
/// </code>
/// A cheat with no lines is a heading. In names the bytes F7h-FFh stand for words
/// (<see cref="NameTokens"/>). Names are kept as their raw bytes, so <see cref="ToBytes"/> gives
/// back exactly what was read.
/// </summary>
public sealed class CodeList
{
    /// <summary>Where the list starts in the ROM image (cartridge address B0430000h).</summary>
    public const int Offset = 0x30000;

    /// <summary>Room for the list: up to the settings at 3E000h.</summary>
    public const int Capacity = 0xE000;

    /// <summary>Name bytes F7h-FFh and the words the firmware shows for them (table at 80014084h).</summary>
    public static readonly IReadOnlyDictionary<byte, string> NameTokens = new Dictionary<byte, string>
    {
        [0xF7] = "Infinite ", [0xF8] = "Always ", [0xF9] = "Player", [0xFA] = "Unlimited ", [0xFB] = "Activate ",
        [0xFC] = "Health", [0xFD] = "Energy", [0xFE] = "Lives", [0xFF] = "Have ",
    };

    /// <summary>
    /// Longest name, stored and as shown: the firmware copies a name into a 32-byte buffer
    /// (80007268h, 0 written at buffer + 20h), and no list made by Datel goes beyond 32.
    /// </summary>
    public const int MaxNameLength = 32;

    /// <summary>Most code lines in one cheat: the count byte's bit 7 is a flag.</summary>
    public const int MaxLines = 127;

    /// <summary>Most cheats in one game (one count byte).</summary>
    public const int MaxCheats = 255;

    public List<CodeGame> Games { get; } = [];

    /// <summary>Bytes the list takes, end marker included.</summary>
    public int Size => ToBytes().Length;

    /// <summary>Reads the list from a whole ROM image (256 KB, as DumpRom gives it).</summary>
    public static CodeList FromRom(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < Offset + Capacity)
            throw new FormatException($"Not an Xplorer 64 ROM image: {rom.Length} bytes, the list needs {Offset + Capacity}.");
        return Parse(rom.Slice(Offset, Capacity));
    }

    /// <summary>Reads the list from its own area (starting at the first game).</summary>
    public static CodeList Parse(ReadOnlySpan<byte> area)
    {
        var list = new CodeList();
        int p = 0;
        while (p < area.Length && area[p] != 0x00 && area[p] != 0xFF)
        {
            var game = new CodeGame(Name(area, ref p));
            int cheats = Byte(area, ref p);
            for (int c = 0; c < cheats; c++)
            {
                var cheat = new Cheat(Name(area, ref p), Byte(area, ref p));
                for (int l = 0; l < (cheat.CountByte & 0x7F); l++)
                {
                    if (p + 6 > area.Length) throw new FormatException("The code list runs past its area.");
                    cheat.Lines.Add(new CodeLine(area.Slice(p, 6).ToArray()));
                    p += 6;
                }
                game.Cheats.Add(cheat);
            }
            list.Games.Add(game);
        }
        return list;
    }

    private static byte Byte(ReadOnlySpan<byte> a, ref int p)
    {
        if (p >= a.Length) throw new FormatException("The code list runs past its area.");
        return a[p++];
    }

    private static byte[] Name(ReadOnlySpan<byte> a, ref int p)
    {
        int start = p;
        while (p < a.Length && a[p] != 0) p++;
        if (p >= a.Length) throw new FormatException("The code list runs past its area (name without end).");
        var name = a[start..p].ToArray();
        p++;
        return name;
    }

    /// <summary>The list as stored, with the FFh end marker.</summary>
    public byte[] ToBytes()
    {
        var ms = new MemoryStream();
        foreach (var g in Games)
        {
            ms.Write(g.RawName); ms.WriteByte(0);
            if (g.Cheats.Count > MaxCheats) throw new FormatException($"{g.Name}: more than {MaxCheats} cheats.");
            ms.WriteByte((byte)g.Cheats.Count);
            foreach (var c in g.Cheats)
            {
                ms.Write(c.RawName); ms.WriteByte(0);
                if (c.Lines.Count > MaxLines) throw new FormatException($"{g.Name} / {c.Name}: more than {MaxLines} code lines.");
                ms.WriteByte((byte)((c.CountByte & 0x80) | c.Lines.Count));
                foreach (var l in c.Lines) ms.Write(l.Raw);
            }
        }
        ms.WriteByte(0xFF);
        return ms.ToArray();
    }

    /// <summary>
    /// A copy of a ROM image (256 KB, e.g. the cartridge's own dump) with this list in place of
    /// the old one; the rest of the list area is filled with FFh as on the cartridge.
    /// Throws when <see cref="Validate"/> finds a problem.
    /// </summary>
    public byte[] ToRom(ReadOnlySpan<byte> baseRom)
    {
        if (baseRom.Length != Xplorer64Client.RomSize)
            throw new FormatException($"The ROM image has {baseRom.Length} bytes, not {Xplorer64Client.RomSize}.");
        var problems = Validate();
        if (problems.Count > 0) throw new FormatException(string.Join(Environment.NewLine, problems));
        var rom = baseRom.ToArray();
        var list = ToBytes();
        rom.AsSpan(Offset, Capacity).Fill(0xFF);
        list.CopyTo(rom, Offset);
        return rom;
    }

    /// <summary>Everything the firmware could not take; empty when the list can be written.</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (Games.Count == 0) problems.Add("The list has no games.");
        foreach (var g in Games)
        {
            CheckName(g.RawName, $"Game \"{g.Name}\"");
            if (g.Cheats.Count > MaxCheats) problems.Add($"Game \"{g.Name}\": {g.Cheats.Count} cheats, at most {MaxCheats}.");
            foreach (var c in g.Cheats)
            {
                CheckName(c.RawName, $"{g.Name} / \"{c.Name}\"");
                if (c.Lines.Count > MaxLines) problems.Add($"{g.Name} / {c.Name}: {c.Lines.Count} code lines, at most {MaxLines}.");
            }
        }
        int size = 1 + Games.Sum(g => g.RawName.Length + 2 + g.Cheats.Sum(c => c.RawName.Length + 2 + 6 * c.Lines.Count));
        if (size > Capacity) problems.Add($"The list takes {size:N0} bytes, {size - Capacity:N0} more than the {Capacity:N0} there is room for.");
        return problems;

        void CheckName(byte[] raw, string what)
        {
            if (raw.Length == 0) problems.Add($"{what}: the name is empty.");
            else if (raw[0] == 0xFF && what.StartsWith("Game")) problems.Add($"{what}: a game name may not start with \"Have \" (FFh ends the list).");
            if (raw.Length > MaxNameLength) problems.Add($"{what}: {raw.Length} characters, at most {MaxNameLength}.");
            else if (NameText(raw).Length > MaxNameLength)
                problems.Add($"{what}: {NameText(raw).Length} characters as shown, at most {MaxNameLength}.");
        }
    }

    /// <summary>
    /// A name for editing, exact: a word byte as {word} with the word exactly as the firmware
    /// shows it ("{Infinite }Lives"), a byte it cannot print as &lt;XX&gt;, and '{', '}', '&lt;'
    /// written as &lt;XX&gt; too, and so are spaces at the start or end (an editor may trim them).
    /// <see cref="NameBytes"/> reads it back to the same bytes.
    /// </summary>
    public static string NameEditText(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder();
        int first = 0, last = raw.Length - 1;
        while (first < raw.Length && raw[first] == ' ') first++;
        while (last >= first && raw[last] == ' ') last--;
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            if (b == ' ' && (i < first || i > last)) sb.Append("<20>");   // leading/trailing: kept visible
            else if (NameTokens.TryGetValue(b, out var word)) sb.Append('{').Append(word).Append('}');
            else if (b is >= 0x20 and < 0x7F and not (byte)'{' and not (byte)'}' and not (byte)'<') sb.Append((char)b);
            else sb.Append($"<{b:X2}>");
        }
        return sb.ToString();
    }

    /// <summary>
    /// A name typed as text, as stored: printable ASCII, {word} for one of the firmware's word
    /// bytes (<see cref="NameTokens"/>, the word exactly, e.g. "{Infinite }"), &lt;XX&gt; for byte XXh.
    /// Plain text is stored as typed (words are not shortened by themselves).
    /// </summary>
    public static byte[] NameBytes(string text)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '<' && i + 3 < text.Length && text[i + 3] == '>' &&
                byte.TryParse(text.AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
            {
                bytes.Add(b);
                i += 3;
                continue;
            }
            if (ch == '{')
            {
                int close = text.IndexOf('}', i + 1);
                if (close > i)
                {
                    string word = text[(i + 1)..close];
                    var token = NameTokens.FirstOrDefault(t => t.Value == word);
                    if (token.Value is null)
                        throw new FormatException($"\"{text}\": {{{word}}} is not one of the words " +
                                                  string.Join(", ", NameTokens.Values.Select(v => $"{{{v}}}")) + ".");
                    bytes.Add(token.Key);
                    i = close;
                    continue;
                }
            }
            if (ch is >= ' ' and <= '~') bytes.Add((byte)ch);
            else throw new FormatException($"\"{text}\": the character '{ch}' cannot be stored (only plain ASCII, <XX> for a byte, {{word}} for a word byte).");
        }
        return bytes.ToArray();
    }

    /// <summary>
    /// Reads a list back from text in the form <see cref="ToText"/> writes: a game name at the
    /// start of a line, its cheats indented by 2 spaces ("[name]" for a heading), their code lines
    /// by 4 ("AAAAAAAA VVVV", anything after it ignored). Lines starting with ';' and empty lines
    /// are skipped. Encrypted lines keep the stored form (the first code on the line). Spaces at
    /// the start or end of a name are written &lt;20&gt;, so 4 spaces always mean a code line.
    /// </summary>
    public static CodeList FromText(string text)
    {
        var list = new CodeList();
        CodeGame? game = null;
        Cheat? cheat = null;
        int n = 0;
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            n++;
            string line = rawLine.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith(';')) continue;
            try
            {
                if (line.StartsWith("    "))
                {
                    if (cheat is null || cheat.IsHeadingByName) throw new FormatException("a code line outside a cheat");
                    cheat.Lines.Add(CodeLine.Parse(line));
                }
                else if (line.StartsWith("  "))
                {
                    if (game is null) throw new FormatException("a cheat before the first game");
                    string name = line[2..];
                    bool heading = name.StartsWith('[') && name.EndsWith(']');
                    byte count = 0;
                    if (heading) name = name[1..^1];
                    else if (name.EndsWith(FlagSuffix)) { name = name[..^FlagSuffix.Length]; count = 0x80; }
                    cheat = new Cheat(NameBytes(name), count) { IsHeadingByName = heading };
                    game.Cheats.Add(cheat);
                }
                else
                {
                    game = new CodeGame(NameBytes(line));
                    list.Games.Add(game);
                    cheat = null;
                }
            }
            catch (FormatException e)
            {
                throw new FormatException($"Line {n}: {e.Message}", e);
            }
        }
        return list;
    }

    internal const string FlagSuffix = "  (flag 80h)";

    /// <summary>A name as the firmware shows it (tokens expanded).</summary>
    public static string NameText(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder();
        foreach (var b in raw)
        {
            if (NameTokens.TryGetValue(b, out var word)) sb.Append(word);
            else if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
            else sb.Append($"<{b:X2}>");
        }
        return sb.ToString();
    }

    /// <summary>The list as readable text: game, cheats indented, each code with its decrypted form.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"; Xplorer 64 code list: {Games.Count} games, {Games.Sum(g => g.Cheats.Count)} cheats, {Size} of {Capacity} bytes");
        sb.AppendLine("; encrypted codes show their decrypted (GameShark-style) form after '='");
        sb.AppendLine("; game at the line start, cheats indented 2 spaces ([name] = heading), codes 4 spaces;");
        sb.AppendLine("; in names {Infinite } {Always } {Player} {Unlimited } {Activate } {Health} {Energy} {Lives} {Have }");
        sb.AppendLine("; are the firmware's one-byte words, <XX> is byte XXh");
        foreach (var g in Games)
        {
            sb.AppendLine().AppendLine(NameEditText(g.RawName));
            foreach (var c in g.Cheats)
            {
                if (c.IsHeading) { sb.AppendLine($"  [{NameEditText(c.RawName)}]"); continue; }
                sb.AppendLine($"  {NameEditText(c.RawName)}{((c.CountByte & 0x80) != 0 ? FlagSuffix : "")}");
                foreach (var l in c.Lines)
                    sb.AppendLine(l.IsEncrypted ? $"    {l.RawText}  = {l.DecryptedText}" : $"    {l.RawText}");
            }
        }
        return sb.ToString();
    }
}

public sealed class CodeGame(byte[] rawName)
{
    public byte[] RawName { get; set; } = rawName;
    public string Name => CodeList.NameText(RawName);
    public List<Cheat> Cheats { get; } = [];
    public override string ToString() => Name;
}

public sealed class Cheat(byte[] rawName, byte countByte)
{
    public byte[] RawName { get; set; } = rawName;
    public string Name => CodeList.NameText(RawName);

    /// <summary>The stored count byte; only its bit 7 (a flag) matters once read.</summary>
    public byte CountByte { get; set; } = countByte;

    public List<CodeLine> Lines { get; } = [];

    /// <summary>No code lines: shown as a heading over the cheats that follow.</summary>
    public bool IsHeading => Lines.Count == 0;

    /// <summary>Read from text as "[name]": takes no code lines.</summary>
    internal bool IsHeadingByName { get; set; }

    public override string ToString() => Name;
}

/// <summary>One code line, 6 bytes as stored: AAAAAAAA VVVV, plain or Xploder-encrypted.</summary>
public sealed class CodeLine(byte[] raw)
{
    public byte[] Raw { get; } = raw.Length == 6 ? raw : throw new ArgumentException("A code line has 6 bytes.");

    /// <summary>
    /// First bytes of encrypted lines: these decrypt to the known types 80, 81, 83, 85, 88, 89,
    /// 8B, A0, A1, A3, B3, B4 (seen in the factory list; the plain lines start with 82, 83, 2A,
    /// 2C, 3F, 50, D0... instead).
    /// </summary>
    private static readonly HashSet<byte> EncryptedTypes = [0xE8, 0xE9, 0xEB, 0xED, 0xE0, 0xE1, 0xE3, 0xC8, 0xC9, 0xCB, 0xDB, 0xDC];

    public bool IsEncrypted => EncryptedTypes.Contains(Raw[0]);

    /// <summary>The Xploder64 decryption (EnHacklopedia): byte 0 XOR 68h, byte i (1-5) (b + 2Bh) XOR (80h + i).</summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> code)
    {
        var d = new byte[6];
        d[0] = (byte)(code[0] ^ 0x68);
        for (int i = 1; i < 6; i++) d[i] = (byte)((code[i] + 0x2B) ^ (0x80 + i));
        return d;
    }

    /// <summary>The inverse of <see cref="Decrypt"/>.</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> code)
    {
        var e = new byte[6];
        e[0] = (byte)(code[0] ^ 0x68);
        for (int i = 1; i < 6; i++) e[i] = (byte)((code[i] ^ (0x80 + i)) - 0x2B);
        return e;
    }

    /// <summary>The code to apply: decrypted if encrypted, else as stored.</summary>
    public byte[] Plain => IsEncrypted ? Decrypt(Raw) : Raw;

    public string RawText => Format(Raw);
    public string DecryptedText => Format(Plain);

    /// <summary>
    /// A code typed as text: "AAAAAAAA VVVV" (also without the space, or with ':' or '-');
    /// whatever follows the 12 hex digits after a space, '=' or ';' is ignored. Stored as given:
    /// a plain code stays plain, an encrypted one (as exported) stays encrypted.
    /// </summary>
    public static bool TryParse(string text, out CodeLine line)
    {
        try { line = Parse(text); return true; }
        catch (FormatException) { line = null!; return false; }
    }

    public static CodeLine Parse(string text)
    {
        var digits = new StringBuilder();
        foreach (char ch in text.Trim())
        {
            if (Uri.IsHexDigit(ch)) digits.Append(ch);
            else if (ch is ' ' or ':' or '-') { if (digits.Length == 12) break; continue; }
            else if (digits.Length == 12) break;
            else throw new FormatException($"\"{text.Trim()}\" is not a code (AAAAAAAA VVVV, hex digits).");
            if (digits.Length == 12) break;
        }
        if (digits.Length != 12) throw new FormatException($"\"{text.Trim()}\" is not a code: it needs 12 hex digits (AAAAAAAA VVVV).");
        return new CodeLine(Convert.FromHexString(digits.ToString()));
    }

    public static string Format(ReadOnlySpan<byte> b) =>
        $"{b[0]:X2}{b[1]:X2}{b[2]:X2}{b[3]:X2} {b[4]:X2}{b[5]:X2}";

    public override string ToString() => IsEncrypted ? $"{RawText} = {DecryptedText}" : RawText;
}
