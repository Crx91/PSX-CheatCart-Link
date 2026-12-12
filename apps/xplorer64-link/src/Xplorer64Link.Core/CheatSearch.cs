using System.Buffers.Binary;
using System.Text.Json;
using XplorerLink;

namespace Xplorer64Link;

/// <summary>
/// A memory search over N64 RAM, kept in a folder between rounds: the first round stores a full
/// dump, every next round reads the candidates' memory again and keeps those that pass a filter
/// (changed, increased, equal to a value, ...). Values are big-endian, 1, 2 or 4 bytes, unsigned,
/// at addresses aligned to their size. The reading itself is up to the caller (<see cref="ReadPlan"/>
/// says what to read), so this class needs no cartridge.
/// </summary>
public sealed class CheatSearch
{
    public sealed record State(uint Start, int Length, int Size, int Round, string? LastFilter);

    public const string StateFile = "search.json";
    const string DumpFile = "dump.bin";
    const string CandidatesFile = "candidates.bin";

    public string Folder { get; }
    public State Info { get; private set; }

    /// <summary>Offsets (from Start) of the candidates, or null: every aligned address is one.</summary>
    uint[]? _offsets;
    /// <summary>The candidates' last values (parallel to _offsets), or the full dump when _offsets is null.</summary>
    uint[]? _values;
    byte[]? _dump;

    CheatSearch(string folder, State info) { Folder = folder; Info = info; }

    public static CheatSearch Create(string folder, uint start, int length, int size, byte[] dump)
    {
        if (size is not (1 or 2 or 4)) throw new ArgumentException("Size must be 1, 2 or 4.");
        if (dump.Length != length) throw new ArgumentException("The dump does not have the search length.");
        Directory.CreateDirectory(folder);
        foreach (var f in new[] { DumpFile, CandidatesFile }) File.Delete(Path.Combine(folder, f));
        var s = new CheatSearch(folder, new State(start, length, size, 0, null)) { _dump = dump };
        s.Save();
        return s;
    }

    public static CheatSearch Load(string folder)
    {
        string p = Path.Combine(folder, StateFile);
        if (!File.Exists(p)) throw new XplorerException($"No search in {Path.GetFullPath(folder)}: start one with search-new.");
        var info = JsonSerializer.Deserialize<State>(File.ReadAllText(p)) ?? throw new XplorerException("Bad search.json.");
        var s = new CheatSearch(folder, info);
        string cand = Path.Combine(folder, CandidatesFile);
        if (File.Exists(cand))
        {
            var raw = File.ReadAllBytes(cand);
            int n = raw.Length / 8;
            s._offsets = new uint[n];
            s._values = new uint[n];
            for (int i = 0; i < n; i++)
            {
                s._offsets[i] = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i * 8));
                s._values[i] = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i * 8 + 4));
            }
        }
        else s._dump = File.ReadAllBytes(Path.Combine(folder, DumpFile));
        return s;
    }

    /// <summary>Throws the search in a folder away (nothing else in the folder is touched).</summary>
    public static void Clear(string folder)
    {
        foreach (var f in new[] { StateFile, DumpFile, CandidatesFile })
        {
            string p = Path.Combine(folder, f);
            if (File.Exists(p)) File.Delete(p);
        }
    }

    public long Count => _offsets?.Length ?? Info.Length / Info.Size;

    /// <summary>The address ranges to read for the next round: everything at first, later the
    /// candidates grouped into 4-byte-aligned runs (a gap under maxGap bytes is read through).</summary>
    public List<(uint Address, int Length)> ReadPlan(int maxGap = 1024)
    {
        var plan = new List<(uint, int)>();
        if (_offsets is null) { plan.Add((Info.Start, Info.Length)); return plan; }
        long runStart = -1, runEnd = -1;
        foreach (var off in _offsets)
        {
            long a = off & ~3u, e = (off + Info.Size + 3) & ~3L;
            if (runStart < 0) { runStart = a; runEnd = e; continue; }
            if (a - runEnd <= maxGap) runEnd = Math.Max(runEnd, e);
            else { plan.Add(((uint)(Info.Start + runStart), (int)(runEnd - runStart))); runStart = a; runEnd = e; }
        }
        if (runStart >= 0) plan.Add(((uint)(Info.Start + runStart), (int)(runEnd - runStart)));
        return plan;
    }

    public static readonly string[] Filters = ["changed", "same", "inc", "dec", "inc-by", "dec-by", "eq", "ne", "gt", "lt", "range"];

    public static bool FilterNeedsValue(string filter) => filter is "inc-by" or "dec-by" or "eq" or "ne" or "gt" or "lt" or "range";

    /// <summary>The filter needs a second value (range: from value to value2).</summary>
    public static bool FilterNeedsSecondValue(string filter) => filter is "range";

    /// <summary>Applies a filter to the newly read memory (the ranges of <see cref="ReadPlan"/>, in order)
    /// and saves the new candidates. Returns how many are left. range keeps value..value2 (both included).</summary>
    public long Apply(string filter, uint? value, IReadOnlyList<(uint Address, byte[] Data)> reads, uint? value2 = null)
    {
        if (!Filters.Contains(filter)) throw new ArgumentException($"Unknown filter '{filter}'.");
        if (FilterNeedsValue(filter) && value is null) throw new ArgumentException($"Filter '{filter}' needs a value.");
        uint mask = Info.Size == 4 ? 0xFFFFFFFF : (1u << (Info.Size * 8)) - 1;
        if (FilterNeedsSecondValue(filter) && value2 is null) throw new ArgumentException($"Filter '{filter}' needs two values.");
        uint v = (value ?? 0) & mask;
        uint v2 = (value2 ?? 0) & mask;
        if (filter == "range" && v2 < v) (v, v2) = (v2, v);

        // the new value at an offset, from the reads
        int ri = 0;
        uint NewValue(uint off)
        {
            uint addr = Info.Start + off;
            while (ri < reads.Count && reads[ri].Address + (uint)reads[ri].Data.Length < addr + Info.Size) ri++;
            var (ra, data) = reads[ri];
            return ReadValue(data, (int)(addr - ra));
        }

        bool Keep(uint oldV, uint newV) => filter switch
        {
            "changed" => newV != oldV,
            "same" => newV == oldV,
            "inc" => newV > oldV,
            "dec" => newV < oldV,
            "inc-by" => ((newV - oldV) & mask) == v,
            "dec-by" => ((oldV - newV) & mask) == v,
            "eq" => newV == v,
            "ne" => newV != v,
            "gt" => newV > v,
            "lt" => newV < v,
            "range" => newV >= v && newV <= v2,
            _ => false,
        };

        var offs = new List<uint>();
        var vals = new List<uint>();
        if (_offsets is null)
        {
            for (uint off = 0; off + Info.Size <= Info.Length; off += (uint)Info.Size)
            {
                uint oldV = ReadValue(_dump!, (int)off), newV = NewValue(off);
                if (Keep(oldV, newV)) { offs.Add(off); vals.Add(newV); }
            }
        }
        else
        {
            for (int i = 0; i < _offsets.Length; i++)
            {
                uint newV = NewValue(_offsets[i]);
                if (Keep(_values![i], newV)) { offs.Add(_offsets[i]); vals.Add(newV); }
            }
        }
        _offsets = offs.ToArray();
        _values = vals.ToArray();
        _dump = null;
        Info = Info with { Round = Info.Round + 1, LastFilter = value is null ? filter
            : value2 is null ? $"{filter} {value:X}h" : $"{filter} {v:X}h-{v2:X}h" };
        Save();
        return _offsets.Length;
    }

    /// <summary>Takes the newly read values without filtering (the round count stays).</summary>
    public void Refresh(IReadOnlyList<(uint Address, byte[] Data)> reads)
    {
        if (_offsets is null) return;
        int ri = 0;
        for (int i = 0; i < _offsets.Length; i++)
        {
            uint addr = Info.Start + _offsets[i];
            while (ri < reads.Count && reads[ri].Address + (uint)reads[ri].Data.Length < addr + Info.Size) ri++;
            _values![i] = ReadValue(reads[ri].Data, (int)(addr - reads[ri].Address));
        }
        Save();
    }

    /// <summary>The value as big-endian bytes of the search's size.</summary>
    public byte[] ValueBytes(uint value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, value);
        return b[(4 - Info.Size)..];
    }

    /// <summary>The value as Xplorer / GameShark code lines: 80aaaaaa 00vv (byte), 81aaaaaa vvvv (16 bits),
    /// two 81 lines for 32 bits.</summary>
    public string[] CodeLines(uint address, uint value)
    {
        uint a = address & 0x00FFFFFF;
        return Info.Size switch
        {
            1 => [$"80{a:X6} 00{value & 0xFF:X2}"],
            2 => [$"81{a:X6} {value & 0xFFFF:X4}"],
            _ => [$"81{a:X6} {value >> 16:X4}", $"81{a + 2:X6} {value & 0xFFFF:X4}"],
        };
    }

    /// <summary>The first n candidates: address and last value (null while every address is one).</summary>
    public IEnumerable<(uint Address, uint Value)> Candidates(int n)
    {
        if (_offsets is null) yield break;
        for (int i = 0; i < Math.Min(n, _offsets.Length); i++) yield return (Info.Start + _offsets[i], _values![i]);
    }

    /// <summary>"100" decimal, "64h" / "0x64" hex.</summary>
    public static uint ParseValue(string s)
    {
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToUInt32(s[2..], 16);
        if (s.EndsWith('h') || s.EndsWith('H')) return Convert.ToUInt32(s[..^1], 16);
        return uint.Parse(s);
    }

    /// <summary>"64", "40000h", "256K", "4M" -> bytes.</summary>
    public static long ParseSize(string s)
    {
        s = s.Trim().ToUpperInvariant();
        long mul = s.EndsWith('K') ? 1024 : s.EndsWith('M') ? 1024 * 1024 : 1;
        if (mul > 1) s = s[..^1];
        return s.EndsWith('H') || s.StartsWith("0X")
            ? Convert.ToInt64(s.Replace("0X", "").TrimEnd('H'), 16) * mul
            : long.Parse(s) * mul;
    }

    uint ReadValue(byte[] data, int at) => Info.Size switch
    {
        1 => data[at],
        2 => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)),
        _ => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at)),
    };

    void Save()
    {
        File.WriteAllText(Path.Combine(Folder, StateFile), JsonSerializer.Serialize(Info, new JsonSerializerOptions { WriteIndented = true }));
        if (_offsets is null) { File.WriteAllBytes(Path.Combine(Folder, DumpFile), _dump!); return; }
        var raw = new byte[_offsets.Length * 8];
        for (int i = 0; i < _offsets.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 8), _offsets[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 8 + 4), _values![i]);
        }
        File.WriteAllBytes(Path.Combine(Folder, CandidatesFile), raw);
        File.Delete(Path.Combine(Folder, DumpFile));
    }
}
