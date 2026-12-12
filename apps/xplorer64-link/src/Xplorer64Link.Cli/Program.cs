using System.Diagnostics;
using Xplorer64Link;
using XplorerLink;

// xplorer64 [--port COMx] ping [count] | run-test | dump-rom [file]
var argList = args.ToList();
string? port = null;
int pi = argList.IndexOf("--port");
if (pi >= 0)
{
    if (pi + 1 >= argList.Count) return Usage();
    port = argList[pi + 1];
    argList.RemoveRange(pi, 2);
}
// experiments: --reader file (another reader build), --opts n (adapter Xplorer options)
string? readerFile = TakeOption("--reader");
string? optsText = TakeOption("--opts");
// search: --dir folder (default x64search), --size 1|2|4 (search-new)
string searchDir = TakeOption("--dir") ?? "x64search";
string? sizeText = TakeOption("--size");
if (argList.Count == 0) return Usage();

string? TakeOption(string name)
{
    int i = argList.IndexOf(name);
    if (i < 0 || i + 1 >= argList.Count) return null;
    var v = argList[i + 1];
    argList.RemoveRange(i, 2);
    return v;
}

Xplorer64Client OpenClient(string p)
{
    var c = Xplorer64Client.Open(p);
    if (readerFile is not null) c.ReaderCode = File.ReadAllBytes(readerFile);
    if (optsText is not null) c.SetLinkOptions(Convert.ToByte(optsText, 16));
    return c;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

try
{
    if (argList[0] == "codelist")
    {
        // codelist <rom.bin> [out.txt]: no adapter needed
        if (argList.Count < 2) return Usage();
        var rom = File.ReadAllBytes(argList[1]);
        var list = CodeList.FromRom(rom);
        var stored = rom.AsSpan(CodeList.Offset, list.Size);
        bool same = stored.SequenceEqual(list.ToBytes());
        string text = list.ToText();
        if (argList.Count > 2) File.WriteAllText(argList[2], text);
        else Console.Write(text);
        Console.Error.WriteLine($"{list.Games.Count} games, {list.Games.Sum(g => g.Cheats.Count)} cheats, " +
                                $"{list.Size} of {CodeList.Capacity} bytes; written back: {(same ? "identical" : "DIFFERENT")}");
        return same ? 0 : 1;
    }

    if (argList[0] == "codelist-build")
    {
        // codelist-build <base-rom.bin> <list.txt> <out.bin>: a ROM image with the edited list
        if (argList.Count < 4) return Usage();
        var baseRom = File.ReadAllBytes(argList[1]);
        var list = CodeList.FromText(File.ReadAllText(argList[2]));
        var problems = list.Validate();
        if (problems.Count > 0)
        {
            foreach (var pr in problems) Console.Error.WriteLine($"  {pr}");
            throw new XplorerException($"{problems.Count} problem(s): no ROM image written.");
        }
        var rom = list.ToRom(baseRom);
        var back = CodeList.FromRom(rom);
        if (!back.ToBytes().AsSpan().SequenceEqual(list.ToBytes())) throw new XplorerException("The new image does not read back the same list.");
        File.WriteAllBytes(argList[3], rom);
        int changed = 0;
        for (int i = 0; i < rom.Length; i++) if (rom[i] != baseRom[i]) changed++;
        bool outside = false;
        for (int i = 0; i < rom.Length; i++) if (rom[i] != baseRom[i] && (i < CodeList.Offset || i >= CodeList.Offset + CodeList.Capacity)) outside = true;
        Console.WriteLine($"{list.Games.Count} games, {list.Games.Sum(g => g.Cheats.Count)} cheats, {list.Size:N0} of {CodeList.Capacity:N0} bytes");
        Console.WriteLine($"{changed} bytes differ from the base image{(outside ? " (ALSO OUTSIDE THE LIST AREA)" : ", all inside the list area")} -> {Path.GetFullPath(argList[3])}");
        return 0;
    }

    port ??= LptUsbLink.FindAdapter() ?? throw new XplorerException("No LPTUSB adapter found.");
    switch (argList[0])
    {
        case "ping":
        {
            int count = argList.Count > 1 ? int.Parse(argList[1]) : 1;
            using var x = Xplorer64Client.Open(port);
            Console.WriteLine($"{port}: adapter {x.AdapterFirmware}");
            int ok = 0;
            for (int i = 0; i < count && !cts.IsCancellationRequested; i++)
            {
                var sw = Stopwatch.StartNew();
                byte answer = x.Ping(cts.Token);
                Console.WriteLine($"answer: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}  ({sw.ElapsedMilliseconds} ms)");
                if (answer == Xplorer64Client.PingAnswer) ok++;
            }
            if (count > 1) Console.WriteLine($"{ok} of {count} pings answered {Xplorer64Client.PingAnswer:X2}h");
            return ok == count ? 0 : 1;
        }
        case "run-test":
        {
            using var x = Xplorer64Client.Open(port);
            Console.WriteLine($"{port}: adapter {x.AdapterFirmware}" +
                              (x.StableLink ? " (stable link options on)" : " (no stable link options: LPTUSB9 needed, reading may lose bits)"));
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            var sw = Stopwatch.StartNew();
            var r = x.RunTest(cts.Token);
            Console.WriteLine($"test code uploaded and run ({sw.ElapsedMilliseconds} ms): answered \"HI\"");
            Console.WriteLine($"  word at 80000400h (menu code):     {r.MenuCodeWord:X8}");
            Console.WriteLine($"  word at B0400000h (cartridge ROM): {r.CartRomWord:X8}");
            sw.Restart();
            answer = x.Ping(cts.Token);
            Console.WriteLine($"ping afterwards: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}  ({sw.ElapsedMilliseconds} ms)");
            return answer == Xplorer64Client.PingAnswer ? 0 : 1;
        }
        case "probe-game-mode":
        {
            using var x = Xplorer64Client.Open(port);
            Console.WriteLine($"{port}: adapter {x.AdapterFirmware}");
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            var r = x.ProbeGameMode(cts.Token);
            Console.WriteLine("probe ran, words read:");
            for (int i = 0; i < r.Words.Length; i++)
                Console.WriteLine($"  {Xplorer64Client.ProbeWordNames[i],-42} {r.Words[i]:X8}");
            Console.WriteLine($"byte through BF300000h in game mode: {r.GameModeByte}");
            Console.WriteLine($"N64 saw the whole handshake: {(r.N64SawHandshake ? "yes" : "no")}");
            answer = x.Ping(cts.Token);
            Console.WriteLine($"ping afterwards: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}");
            return answer == Xplorer64Client.PingAnswer ? 0 : 1;
        }
        case "ingame-install":
        {
            using var x = OpenClient(port);
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            x.InstallInGameLink(cts.Token);
            Console.WriteLine("menu patched (RAM only). Start a game now (waiting up to 5 minutes for its report)...");
            var rep = x.WaitForGameStartReport(300_000, cts.Token);
            Console.WriteLine($"game start: {rep.Describe()}");
            Console.WriteLine($"  per-interrupt code at {rep.CodeAddress:X8}h, {rep.CodeLength:X}h bytes, {rep.CodeUsed:X}h used (before the poll)");
            string blockFile = Path.GetFullPath("gamestart-block.bin");
            File.WriteAllBytes(blockFile, rep.Block);
            Console.WriteLine($"  block as flashed (ROM 3E000h-40000h) -> {blockFile}");
            if (rep.Status == 0) Console.WriteLine("then try: ingame-ping");
            return rep.Status == 0 ? 0 : 1;
        }
        case "ingame-ping":
        case "ingame-read":
        case "ingame-write":
        {
            // ingame-read <addr> <len> [file] | ingame-write <addr> <hex bytes>
            string cmd = argList[0];
            if (cmd == "ingame-read" && argList.Count < 3) return Usage();
            if (cmd == "ingame-write" && argList.Count < 3) return Usage();
            using var x = OpenClient(port);
            var sw = Stopwatch.StartNew();
            byte answer = x.AttachInGame(cts.Token);
            if (answer != Xplorer64Client.InGameAnswer)
            {
                Console.WriteLine(answer == Xplorer64Client.PingAnswer
                    ? "answer 36h: the N64 is in the Xplorer menu, not in a game"
                    : $"unknown answer {answer:X2}h");
                return 1;
            }
            Console.WriteLine($"in-game link answered 'g' ({sw.ElapsedMilliseconds} ms); game frozen");
            try
            {
                if (cmd == "ingame-read")
                {
                    uint addr = Convert.ToUInt32(argList[1].Replace("0x", "").TrimEnd('h', 'H'), 16);
                    int len = (int)ParseSize(argList[2]);
                    sw.Restart();
                    var data = x.Read(addr, len, null, cts.Token);
                    Console.WriteLine($"{len} bytes at {addr:X8}h in {sw.Elapsed.TotalSeconds:F1} s");
                    if (argList.Count > 3) { File.WriteAllBytes(argList[3], data); Console.WriteLine($"-> {Path.GetFullPath(argList[3])}"); }
                    else
                        for (int i = 0; i < data.Length; i += 16)
                        {
                            var row = data.AsSpan(i, Math.Min(16, data.Length - i)).ToArray();
                            string ascii = new(row.Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray());
                            Console.WriteLine($"  {addr + (uint)i:X8}  {Convert.ToHexString(row),-32}  {ascii}");
                        }
                }
                else if (cmd == "ingame-write")
                {
                    uint addr = Convert.ToUInt32(argList[1].Replace("0x", "").TrimEnd('h', 'H'), 16);
                    var bytes = Convert.FromHexString(string.Concat(argList.Skip(2)).Replace(" ", ""));
                    x.Write(addr, bytes, cts.Token);
                    Console.WriteLine($"{bytes.Length} bytes written at {addr:X8}h");
                }
            }
            finally
            {
                x.StopReader();
                Console.WriteLine("game runs on ('Q')");
            }
            return 0;
        }
        case "search-new":
        case "search":
        {
            // search-new [start len] | search <filter> [value]
            CheatSearch search;
            List<(uint Address, int Length)> plan;
            string? filter = null;
            uint? value = null, value2 = null;
            if (argList[0] == "search-new")
            {
                uint start = argList.Count > 2 ? ParseAddress(argList[1]) : 0x80000000;
                int len = argList.Count > 2 ? (int)ParseSize(argList[2]) : 0x400000;
                if ((start & 3) != 0 || (len & 3) != 0 || len <= 0) throw new XplorerException("Start and length must be multiples of 4.");
                plan = [(start, len)];
                search = null!;
            }
            else
            {
                if (argList.Count < 2) return Usage();
                filter = argList[1].ToLowerInvariant();
                if (!CheatSearch.Filters.Contains(filter)) throw new XplorerException($"Unknown filter '{filter}' ({string.Join(", ", CheatSearch.Filters)}).");
                if (CheatSearch.FilterNeedsValue(filter))
                {
                    if (argList.Count < 3) throw new XplorerException($"Filter '{filter}' needs a value (decimal, or hex with h / 0x).");
                    value = ParseValue(argList[2]);
                }
                if (CheatSearch.FilterNeedsSecondValue(filter))
                {
                    if (argList.Count < 4) throw new XplorerException($"Filter '{filter}' needs two values: from and to.");
                    value2 = ParseValue(argList[3]);
                }
                search = CheatSearch.Load(searchDir);
                plan = search.ReadPlan();
            }
            long total = plan.Sum(r => (long)r.Length);
            Console.WriteLine($"reading {(total >= 1024 ? $"{total / 1024.0:F0} KB" : $"{total} bytes")} in {plan.Count} range(s); the game freezes while a part is read");
            var sw = Stopwatch.StartNew();
            var reads = ReadInGame(port, plan, cts.Token);
            Console.WriteLine($"read in {sw.Elapsed.TotalSeconds:F1} s");
            if (argList[0] == "search-new")
            {
                int size = sizeText is null ? 1 : int.Parse(sizeText);
                search = CheatSearch.Create(searchDir, plan[0].Address, plan[0].Length, size, reads[0].Data);
                Console.WriteLine($"new search, {size}-byte values, {plan[0].Address:X8}h-{plan[0].Address + (uint)plan[0].Length - 1:X8}h: " +
                                  $"{search.Count:N0} candidates -> {Path.GetFullPath(searchDir)}");
                Console.WriteLine($"next: change the value in the game, then search changed / inc / dec / eq <value> ...");
                return 0;
            }
            long left = search.Apply(filter!, value, reads, value2);
            Console.WriteLine($"round {search.Info.Round} ({search.Info.LastFilter}): {left:N0} candidates left");
            PrintCandidates(search, 20);
            return 0;
        }
        case "search-list":
        {
            var search = CheatSearch.Load(searchDir);
            int n = argList.Count > 1 ? int.Parse(argList[1]) : 100;
            Console.WriteLine($"round {search.Info.Round} ({search.Info.LastFilter ?? "start"}), {search.Info.Size}-byte values: {search.Count:N0} candidates");
            PrintCandidates(search, n);
            return 0;
        }
        case "read":
        {
            // read <address hex> <length> [file]: any memory the N64 CPU can read with lw
            if (argList.Count < 3) return Usage();
            uint addr = Convert.ToUInt32(argList[1].Replace("0x", "").TrimEnd('h', 'H'), 16);
            int len = (int)ParseSize(argList[2]);
            using var x = OpenClient(port);
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            var sw = Stopwatch.StartNew();
            x.StartReader(cts.Token);
            byte[] data;
            try { data = x.Read(addr, len, null, cts.Token); }
            finally { x.StopReader(); }
            Console.WriteLine($"{len} bytes at {addr:X8}h in {sw.Elapsed.TotalSeconds:F1} s");
            if (argList.Count > 3) { File.WriteAllBytes(argList[3], data); Console.WriteLine($"-> {Path.GetFullPath(argList[3])}"); }
            else
                for (int i = 0; i < data.Length; i += 16)
                {
                    var row = data.AsSpan(i, Math.Min(16, data.Length - i)).ToArray();
                    string ascii = new(row.Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray());
                    Console.WriteLine($"  {addr + (uint)i:X8}  {Convert.ToHexString(row),-32}  {ascii}");
                }
            return 0;
        }
        case "upload-test":
        {
            // the transfer of flash, as a dry run: same image via 'X' to RAM behind "jr ra"
            if (argList.Count < 2) return Usage();
            var image = File.ReadAllBytes(argList[1]);
            using var x = OpenClient(port);
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer) throw new XplorerException($"Ping answered {answer:X2}h: is the Xplorer 64 in its menu?");
            Console.WriteLine($"sending {image.Length:N0} bytes with 'X' to RAM (nothing is flashed)...");
            var t = x.UploadTest(image, cts.Token);
            Console.WriteLine($"received intact by the cartridge (its checksum matched): {t.TotalSeconds:F1} s, {image.Length / 1024.0 / t.TotalSeconds:F1} KB/s");
            answer = x.Ping(cts.Token);
            Console.WriteLine($"ping afterwards: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}");
            return 0;
        }
        case "verify-rom":
        {
            // read the ROM and compare it with an image
            if (argList.Count < 2) return Usage();
            var image = File.ReadAllBytes(argList[1]);
            using var x = OpenClient(port);
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer) throw new XplorerException($"Ping answered {answer:X2}h: is the Xplorer 64 in its menu?");
            var rom = x.DumpRom(null, cts.Token);
            var diff = Xplorer64Client.CompareRom(rom, image);
            Console.WriteLine(diff.Bytes == 0 ? "the cartridge's ROM is identical to the image"
                : $"{diff.Bytes} bytes differ ({diff.Pages256} blocks of 256, first at {diff.FirstOffset:X5}h, {diff.BytesOutsideList} outside the code list)");
            return diff.Bytes == 0 ? 0 : 1;
        }
        case "flash":
        {
            // flash <image.bin> [--yes] [--allow-outside-list]: without --yes only the checks
            if (argList.Count < 2) return Usage();
            bool yes = argList.Remove("--yes");
            bool allowOutside = argList.Remove("--allow-outside-list");
            var image = File.ReadAllBytes(argList[1]);
            if (image.Length != Xplorer64Client.RomSize) throw new XplorerException($"The image has {image.Length} bytes, not {Xplorer64Client.RomSize}.");
            var list = CodeList.FromRom(image);   // must at least hold a readable list
            using var x = OpenClient(port);
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer) throw new XplorerException($"Ping answered {answer:X2}h: is the Xplorer 64 in its menu?");
            Console.WriteLine("reading the cartridge's ROM to compare...");
            var rom = x.DumpRom(null, cts.Token);
            var diff = Xplorer64Client.CompareRom(rom, image);
            Console.WriteLine($"image: {list.Games.Count} games, {list.Games.Sum(g => g.Cheats.Count)} cheats");
            if (diff.Bytes == 0) { Console.WriteLine("the cartridge already holds this image: nothing to flash"); return 0; }
            Console.WriteLine($"{diff.Bytes} bytes differ, in {diff.Pages256} blocks of 256 bytes (first at {diff.FirstOffset:X5}h); " +
                              $"{diff.BytesOutsideList} outside the code list area");
            if (diff.BytesOutsideList > 0 && !allowOutside)
                throw new XplorerException("The image also differs outside the code list area (firmware or settings): not flashed. " +
                                           "Make the image from a fresh dump of this cartridge.");
            if (!yes)
            {
                Console.WriteLine("checks passed; add --yes to flash (only those blocks are rewritten; the firmware verifies afterwards)");
                return 0;
            }
            var sw = Stopwatch.StartNew();
            bool ok = x.FlashImage(image, Console.WriteLine);
            Console.WriteLine(ok
                ? $"FLASHED and verified by the cartridge (\"OF\") in {sw.Elapsed.TotalSeconds:F0} s. It shows \"Flash Completed\": press RESET, then run verify-rom."
                : "FLASH FAILED (\"FF\"): the cartridge shows \"Flash Failure!!! Comms available\". Leave it ON and run flash again with the same image.");
            return ok ? 0 : 1;
        }
        case "recover":
        {
            // after a dump that was killed half-way: let the reader finish its block, then 'Q'
            using var x = Xplorer64Client.Open(port);
            int n = x.RecoverReader(cts.Token);
            Console.WriteLine($"reader stopped ({n} bytes it still sent were thrown away)");
            byte answer = x.Ping(cts.Token);
            Console.WriteLine($"ping: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}");
            return 0;
        }
        case "dump-game":
        {
            string? file = argList.Count > 1 ? argList[1] : null;
            using var x = OpenClient(port);
            Console.WriteLine($"{port}: adapter {x.AdapterFirmware}");
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            var sw = Stopwatch.StartNew();
            int size = 0, lastPct = -1;
            var progress = new ConsoleProgress(done =>
            {
                int pct = (int)(done * 100L / size);
                if (pct / 5 != lastPct / 5)
                {
                    double rate = done / 1024.0 / sw.Elapsed.TotalSeconds;
                    double left = (size - done) / 1024.0 / rate;
                    Console.WriteLine($"  {pct,3}%  {done / 1024} KB  ({sw.Elapsed:mm\\:ss}, {rate:F1} KB/s, about {TimeSpan.FromSeconds(left):mm\\:ss} left)");
                }
                lastPct = pct;
            });
            var rom = x.DumpGame(s =>
            {
                size = s;
                Console.WriteLine($"game ROM size: {s >> 20} MB");
                sw.Restart();
            }, progress, cts.Token);
            string title = Xplorer64Client.GameTitle(rom);
            string code = System.Text.Encoding.ASCII.GetString(rom, 0x3B, 4);
            file ??= $"{string.Concat(title.Split(Path.GetInvalidFileNameChars())).Replace(' ', '_')}-{code}.z64";
            File.WriteAllBytes(file, rom);
            Console.WriteLine($"game read: \"{title}\" ({code}, rev {rom[0x3F]:X2}), {rom.Length >> 20} MB in {sw.Elapsed:mm\\:ss} -> {Path.GetFullPath(file)}");
            Console.WriteLine($"  SHA-1 {Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(rom))}");
            string? cic = N64Checksum.Verify(rom);
            Console.WriteLine(cic is not null
                ? $"  header checksum {rom[0x10]:X2}{rom[0x11]:X2}{rom[0x12]:X2}{rom[0x13]:X2} matches (CIC {cic}): dump OK"
                : "  header checksum does NOT match any CIC: bad dump (or an unusual CIC)");
            answer = x.Ping(cts.Token);
            Console.WriteLine($"ping afterwards: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}");
            return cic is not null ? 0 : 1;
        }
        case "dump-rom":
        {
            string file = argList.Count > 1 ? argList[1] : "xplorer64-rom.bin";
            using var x = Xplorer64Client.Open(port);
            Console.WriteLine($"{port}: adapter {x.AdapterFirmware}");
            byte answer = x.Ping(cts.Token);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h, not {Xplorer64Client.PingAnswer:X2}h: is the Xplorer 64 in its menu?");
            var sw = Stopwatch.StartNew();
            int lastPct = -1;
            var progress = new ConsoleProgress(done =>
            {
                int pct = done * 100 / Xplorer64Client.RomSize;
                if (pct / 10 != lastPct / 10) Console.WriteLine($"  {pct,3}%  {done / 1024} KB  ({sw.Elapsed.TotalSeconds:F1} s)");
                lastPct = pct;
            });
            var rom = x.DumpRom(progress, cts.Token);
            File.WriteAllBytes(file, rom);
            Console.WriteLine($"ROM read: {rom.Length} bytes in {sw.Elapsed.TotalSeconds:F1} s -> {Path.GetFullPath(file)}");
            Console.WriteLine($"  SHA-1 {Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(rom))}");
            answer = x.Ping(cts.Token);
            Console.WriteLine($"ping afterwards: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}");
            return 0;
        }
        default:
            return Usage();
    }
}
catch (Exception e) when (e is XplorerException or FormatException or IOException or UnauthorizedAccessException or OperationCanceledException)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}

// reads ranges through the in-game link (Xplorer64Client.ReadInGame), with a percentage
List<(uint Address, byte[] Data)> ReadInGame(string p, List<(uint Address, int Length)> plan, CancellationToken ct)
{
    long total = plan.Sum(r => (long)r.Length);
    using var x = OpenClient(p);
    var progress = new Progress<long>(d => { if (total > 0x40000) Console.Write($"\r  {d * 100 / total}%   "); });
    var result = x.ReadInGame(plan, progress, ct);
    if (total > 0x40000) Console.WriteLine();
    return result;
}

static void PrintCandidates(CheatSearch search, int n)
{
    string fmt = "X" + search.Info.Size * 2;
    foreach (var (a, v) in search.Candidates(n)) Console.WriteLine($"  {a:X8}  {v.ToString(fmt)}  ({v})");
    if (search.Count > n && search.Info.Round > 0) Console.WriteLine($"  ... and {search.Count - n:N0} more (search-list <n>)");
}

static uint ParseAddress(string s) => Convert.ToUInt32(s.Replace("0x", "").TrimEnd('h', 'H'), 16);

static uint ParseValue(string s) => CheatSearch.ParseValue(s);

// "64", "40000h", "256K", "8M" -> bytes
static long ParseSize(string s)
{
    s = s.Trim().ToUpperInvariant();
    long mul = s.EndsWith('K') ? 1024 : s.EndsWith('M') ? 1024 * 1024 : 1;
    if (mul > 1) s = s[..^1];
    return s.EndsWith('H') || s.StartsWith("0X")
        ? Convert.ToInt64(s.Replace("0X", "").TrimEnd('H'), 16) * mul
        : long.Parse(s) * mul;
}

static int Usage()
{
    Console.Error.WriteLine("""
        usage: xplorer64 [--port COMx] ping [count]
               xplorer64 [--port COMx] run-test
               xplorer64 [--port COMx] probe-game-mode
               xplorer64 [--port COMx] ingame-install
               xplorer64 [--port COMx] ingame-ping
               xplorer64 [--port COMx] ingame-read <addr> <len> [file]
               xplorer64 [--port COMx] ingame-write <addr> <hex bytes>
               xplorer64 [--port COMx] [--dir d] [--size 1|2|4] search-new [start len]
               xplorer64 [--port COMx] [--dir d] search <filter> [value]
               xplorer64 [--dir d] search-list [n]
               xplorer64 [--port COMx] read <addr> <len> [file]
               xplorer64 [--port COMx] dump-game [file]
               xplorer64 [--port COMx] dump-rom [file]
               xplorer64 [--port COMx] upload-test <image.bin>
               xplorer64 [--port COMx] flash <image.bin> [--yes]
               xplorer64 [--port COMx] verify-rom <image.bin>
               xplorer64 codelist <rom.bin> [out.txt]
               xplorer64 codelist-build <rom.bin> <list.txt> <out.bin>

          ping [count]   send 'W' and show the answer (36h = Xplorer 64 in its menu);
                         count > 1 repeats it, e.g. to test the cable
          run-test       upload a small test program with 'X' (N64 RAM only) and show
                         what it sends back; then ping to check the menu runs again
          probe-game-mode  switch the cartridge to game mode and back (as before a
                         game boot), report what it reads there and try the port at
                         BF300000h; N64 RAM and the port only, no flash
          ingame-install  (experimental) patch the menu in RAM so the next game
                         start also flashes the in-game link handler into the game
                         start block (ROM 3E000h, rewritten on every game start)
          ingame-ping / ingame-read / ingame-write  talk to that handler while a
                         game runs (game frozen meanwhile); addresses 80xxxxxx
          search-new     (in game, via the in-game link) start a memory search: dump RAM
                         (default 80000000h, 4 MB; about 3.5 min) into folder d (default
                         x64search); --size: value size in bytes (default 1)
          search <filter> [value]  read the candidates again and keep those that pass:
                         changed, same, inc, dec (against the last round), inc-by n,
                         dec-by n, eq n, ne n, gt n, lt n, range n m (n decimal, or
                         hex with h)
          search-list [n]  show the first n candidates (default 100)
          read <addr> <len> [file]  read N64 memory (hex address, length in bytes or
                         with K/M) and show it or save it; e.g. read B2000000 64
          dump-game [file]  dump the game cartridge behind the Xplorer (size found
                         by mirroring, checked with the header checksum) to a .z64
          codelist <rom> [txt]  show the game and code list of a ROM image (from
                         dump-rom) as text, encrypted codes also decrypted; no adapter
          codelist-build <rom> <txt> <out>  a copy of ROM image rom with the list from
                         txt (as codelist writes it, edited) -> out; no adapter
          upload-test <image>  dry run of flash: send the image with 'X' to RAM; the
                         cartridge checks it, nothing is flashed
          flash <image> [--yes]  flash a ROM image: reads the ROM first and refuses if
                         the image differs outside the code list; without --yes only checks
          verify-rom <image>  read the ROM and compare it with an image
          recover        after a read that was killed half-way: stop the reader on the
                         N64 and bring the menu back (instead of a reset)
          dump-rom [file]  read the Xplorer 64 ROM (256 KB at B0400000h) to a file
                         (default xplorer64-rom.bin); needs adapter firmware LPTUSB9

        The N64 must be on with the Xplorer 64 in its own menu. Without --port the
        first LPTUSB adapter found is used.
        """);
    return 2;
}

// Reports on the calling thread, right away and in order (Progress<T> posts to the thread pool).
sealed class ConsoleProgress(Action<int> report) : IProgress<int>
{
    public void Report(int value) => report(value);
}
