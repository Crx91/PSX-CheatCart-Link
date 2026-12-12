using XplorerLink;

namespace Xplorer64Link;

/// <summary>
/// The Xplorer 64 / Xploder 64 (N64) over the LPTUSB adapter. The wire protocol is the PSX
/// Xplorer's (see README.md), but the cartridge only listens in its own menu and knows three
/// commands there: 'W' (ping), 'U' (receive and flash a ROM) and 'X' (receive and run code).
/// Implemented: the ping and 'X' (a test program, and a reader for N64 memory and the
/// cartridge ROM); 'U' is not used.
/// </summary>
public sealed class Xplorer64Client : IDisposable
{
    /// <summary>The menu's answer to 'W' ("6").</summary>
    public const byte PingAnswer = 0x36;

    /// <summary>How long a ping waits for the cartridge: the menu polls the port every frame.</summary>
    private const int PingTimeoutMs = 3000;

    private readonly LptUsbLink _link;

    private Xplorer64Client(LptUsbLink link) => _link = link;

    public string PortName => _link.PortName;

    /// <summary>The adapter's identification, e.g. "LPTUSB7".</summary>
    public string AdapterFirmware => _link.Firmware;

    /// <summary>
    /// True when the adapter runs with the Xplorer options (LPTUSB9 or later): ACK must be stable
    /// before it counts and SELECT IN is driven high. Without them reading from the cartridge
    /// loses bits (see README, "Receiving: lost bits"); the ping still works.
    /// </summary>
    public bool StableLink { get; }

    /// <summary>
    /// Options sent with 'o': stable ACK (bit 0), SELECT IN driven high (bit 1), and the stable
    /// time in bits 4-7: 2 us (older LPTUSB9 builds ignore those bits and use 10 us). Measured on
    /// the ROM: 10 us 18.1 s, 2 us 9.8 s, 1 us 8.2 s, all byte-identical; 2 us keeps a margin.
    /// </summary>
    private const byte LinkOptions = 0x23;

    private Xplorer64Client(LptUsbLink link, bool stable) : this(link) => StableLink = stable;

    /// <summary>
    /// Opens the adapter and puts the lines in the idle state; sends nothing to the cartridge.
    /// On LPTUSB9 or later it also switches on the Xplorer options (until the port is closed).
    /// </summary>
    public static Xplorer64Client Open(string portName)
    {
        var link = LptUsbLink.Open(portName);
        try
        {
            bool stable = link.Version >= LptUsbLink.MinOptionsVersion;
            if (stable) link.SetXplorerOptions(LinkOptions);
            return new Xplorer64Client(link, stable);
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    /// <summary>Opens the adapter and checks with a ping that an Xplorer 64 answers.</summary>
    public static Xplorer64Client Connect(string portName, CancellationToken ct = default)
    {
        var client = Open(portName);
        try
        {
            byte answer = client.Ping(ct);
            if (answer == InGameAnswer && client.StableLink)
            {
                // a game with the in-game link runs: that ping froze it, let it run on
                client._readerRunning = true;
                client.StopReader(ct);
                client.ConnectedInGame = true;
                return client;
            }
            if (answer != PingAnswer)
                throw new XplorerException($"The cartridge answered {answer:X2}h instead of {PingAnswer:X2}h: not an Xplorer 64 in its menu?");
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Ping: sends 'W' (57h) and returns the answer byte; an Xplorer 64 in its menu answers 36h ("6").
    /// Two bytes, like X-Killer's "WW": the menu's command loop (80012B48h in v1.067e) takes a first
    /// byte that it throws away (80012868h) and only then the command byte (800125F4h).
    /// </summary>
    /// <exception cref="XplorerException">no answer (console off, not in the Xplorer menu, cable)</exception>
    public byte Ping(CancellationToken ct = default) => WithShortTimeouts(() =>
    {
        ct.ThrowIfCancellationRequested();
        SendOpeningByte();
        _link.Send((byte)'W');   // the command
        return Receive(1, ct)[0];
    });

    /// <summary>
    /// The opening byte of every command ('W', thrown away by the firmware), put on the lines by
    /// hand: the strobe stays high until the menu has acknowledged (ACK high), and after the
    /// release the menu clears its register (ACK low). The adapter's normal send gives up after
    /// its timeout, and it takes an acknowledge that is still high from an aborted transfer (the
    /// cartridge's port register keeps its value through a console reset) as the answer. In that
    /// case the strobe is held for a fixed time instead. After uploaded code has run the menu
    /// can take a few hundred ms before it polls the port again.
    /// </summary>
    /// <exception cref="XplorerException">the menu does not answer (not in the menu, console off)</exception>
    private void SendOpeningByte()
    {
        const byte AckBit = 0x40;
        long deadline = Environment.TickCount64 + OpeningAckTimeoutMs;
        bool staleAck = (_link.ReadStatus() & AckBit) != 0;
        for (;;)
        {
            _link.WriteRegister(0, (byte)'W');
            _link.WriteRegister(2, 0x00);   // strobe (SELECT IN) high
            _link.Flush();
            bool taken;
            try
            {
                if (staleAck) { Thread.Sleep(StaleHoldMs); taken = true; }
                else taken = WaitAck(true, OpeningHoldMs);
            }
            finally
            {
                _link.WriteRegister(2, 0x08);
                _link.WriteRegister(0, 0x00);
                _link.Flush();
            }
            if (taken) break;
            // Not seen: after a command (e.g. uploaded code that returned) the menu seems to
            // poll again only once the strobe has been low for a while. Release and retry.
            if (Environment.TickCount64 > deadline)
                throw new XplorerException("The Xplorer 64 does not answer. Is the N64 on with the cartridge in its menu?");
            Thread.Sleep(OpeningRetryMs);
        }
        if (!WaitAck(false, PingTimeoutMs))
            throw new XplorerException("The Xplorer 64 did not take the opening byte. Is it in its menu?");

        bool WaitAck(bool high, int timeoutMs)
        {
            long until = Environment.TickCount64 + timeoutMs;
            while (((_link.ReadStatus() & AckBit) != 0) != high)
            {
                if (Environment.TickCount64 > until) return false;
                Thread.Sleep(1);
            }
            return true;
        }
    }

    /// <summary>How long one try holds the opening byte: the menu normally takes it within a frame.</summary>
    private const int OpeningHoldMs = 500;

    /// <summary>Pause with the strobe low between tries.</summary>
    private const int OpeningRetryMs = 200;

    /// <summary>How long the menu may take in all to take the opening byte.</summary>
    private const int OpeningAckTimeoutMs = 10000;

    /// <summary>How long the opening byte is held when ACK was already high: several frames.</summary>
    private const int StaleHoldMs = 300;

    /// <summary>What a ping answer means.</summary>
    public static string DescribeAnswer(byte answer) =>
        answer == PingAnswer ? "Xplorer 64, in its menu" : $"unknown answer {answer:X2}h";

    /// <summary>
    /// 'X': uploads code to N64 RAM and lets the firmware call it (jalr, interrupts off). Sends
    /// 'W' 'X', address and length (big-endian), the code, then the 16-bit byte sum exchanged a
    /// byte at a time (the PC sends, the cartridge answers with its own), and waits for "OK".
    /// Use an uncached address (A0xxxxxx): the firmware stores with sb and does not flush caches.
    /// What the code sends afterwards is read with <see cref="ReceiveFromCode"/>.
    /// </summary>
    /// <exception cref="XplorerException">no answer, or the checksums differ (the cartridge then
    /// shows "CF" and stops: press RESET)</exception>
    public void RunCode(uint address, ReadOnlySpan<byte> code, CancellationToken ct = default)
    {
        if (code.Length == 0) throw new ArgumentException("No code.", nameof(code));
        ushort sum = 0;
        foreach (var b in code) sum += b;
        byte[] data = code.ToArray();

        WithShortTimeouts(() =>
        {
            ct.ThrowIfCancellationRequested();
            SendOpeningByte();
            _link.Send((byte)'X');
            _link.Send32(address);
            _link.Send32((uint)data.Length);
            _link.Send(data);
            _link.Send((byte)(sum >> 8));
            byte hi = Receive(1, ct)[0];
            _link.Send((byte)sum);
            byte lo = Receive(1, ct)[0];
            ushort theirs = (ushort)(hi << 8 | lo);
            var reply = Receive(2, ct);
            // Bytes sent by the firmware itself sometimes arrive with bit 3 cleared (the adapter
            // samples that line too early, see README), so "OK" can read as "OC" and the echoed
            // checksum can be off. The cartridge decides with what it received: "OK" or "CF".
            // Without bit 3: 'O' = 4Fh/47h, 'C' = 43h.
            if ((reply[0] | 0x08) == 'O')
                return 0;
            if (reply[0] == 'C')
                throw new XplorerException(
                    $"Checksum error: the cartridge counted about {theirs:X4}h, the PC sent {sum:X4}h. " +
                    "The cartridge has stopped (\"CF\"): press RESET.");
            throw new XplorerException($"Unexpected answer {reply[0]:X2}h {reply[1]:X2}h instead of \"OK\".");
        });
    }

    /// <summary>Where 'U' takes the ROM image before flashing it (cached RDRAM, as X-Killer).</summary>
    public const uint FlashBuffer = 0x80180000;

    /// <summary>How the image compares with the cartridge's ROM, from <see cref="CompareRom"/>.</summary>
    public sealed record RomDiff(int Bytes, int Pages256, int BytesOutsideList, int FirstOffset);

    /// <summary>
    /// Differences between an image and the current ROM: bytes, 256-byte blocks (the flash
    /// writes a 256-byte page only where something differs), and bytes outside the code list area.
    /// </summary>
    public static RomDiff CompareRom(ReadOnlySpan<byte> current, ReadOnlySpan<byte> image)
    {
        int bytes = 0, outside = 0, first = -1;
        var pages = new HashSet<int>();
        for (int i = 0; i < image.Length; i++)
        {
            if (current[i] == image[i]) continue;
            bytes++;
            pages.Add(i >> 8);
            if (first < 0) first = i;
            if (i < CodeList.Offset || i >= CodeList.Offset + CodeList.Capacity) outside++;
        }
        return new RomDiff(bytes, pages.Count, outside, first);
    }

    /// <summary>
    /// Dry run of <see cref="FlashImage"/>: sends the same image the same way, but with 'X' to
    /// uncached RAM behind a "jr ra", so the firmware receives it, checks its sum and returns to
    /// the menu. Nothing is flashed. Returns the time the transfer took.
    /// </summary>
    public TimeSpan UploadTest(ReadOnlySpan<byte> image, CancellationToken ct = default)
    {
        if (image.Length != RomSize) throw new ArgumentException($"The image must have {RomSize} bytes.");
        var payload = new byte[8 + image.Length];
        payload[0] = 0x03; payload[1] = 0xE0; payload[2] = 0x00; payload[3] = 0x08;   // jr ra (nop follows)
        image.CopyTo(payload.AsSpan(8));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        RunCode(0xA0180000, payload, ct);
        return sw.Elapsed;
    }

    /// <summary>
    /// 'U': sends a whole ROM image (256 KB) to <see cref="FlashBuffer"/> and lets the firmware
    /// flash it. The firmware (800135D8h in v1.067e) compares word by word and writes only the
    /// 256-byte pages that differ, then compares the whole flash with the image (80013548h).
    /// The cartridge shows "Receiving ROM", "Flashing ROM", then "Flash Completed. Press RESET
    /// button to restart" (answer "OF": true) or "Flash Failure!!! Comms available" (answer "FF":
    /// false; it then takes only 'U' again, so the flash can be repeated before switching off).
    /// No cancel once the image is being sent. Check first with <see cref="CompareRom"/> against a
    /// fresh dump that only the intended area differs.
    /// </summary>
    public bool FlashImage(ReadOnlySpan<byte> image, Action<string>? status = null)
    {
        if (image.Length != RomSize) throw new ArgumentException($"The image must have {RomSize} bytes.");
        if (!StableLink)
            throw new XplorerException($"Flashing needs the adapter firmware LPTUSB9 or later (found '{AdapterFirmware}').");
        ushort sum = 0;
        foreach (var b in image) sum += b;
        byte[] data = image.ToArray();

        byte sendTimeout = _link.SendTimeout;
        int idleTimeout = _link.IdleTimeoutMs;
        try
        {
            _link.SendTimeout = 30;          // 3 s per handshake step
            _link.IdleTimeoutMs = 3000;
            status?.Invoke("Sending the image (the cartridge shows \"Receiving ROM\")...");
            SendOpeningByte();
            _link.Send((byte)'U');
            _link.Send32(FlashBuffer);
            _link.Send32((uint)data.Length);
            _link.Send(data);
            _link.Send((byte)(sum >> 8));
            byte hi = Receive(1, CancellationToken.None)[0];
            _link.Send((byte)sum);
            byte lo = Receive(1, CancellationToken.None)[0];
            ushort theirs = (ushort)(hi << 8 | lo);
            if (theirs != sum)
                status?.Invoke($"The cartridge counted {theirs:X4}h, the PC {sum:X4}h: it will answer \"CF\" and flash nothing.");

            // flashing and the check after it: a few seconds for a few pages, longer for many
            status?.Invoke("Flashing (the cartridge shows \"Flashing ROM\"); do not switch off...");
            _link.IdleTimeoutMs = 180_000;
            var reply = Receive(2, CancellationToken.None);
            if (reply[0] == 'O' && reply[1] == 'F') return true;
            if (reply[0] == 'F' && reply[1] == 'F') return false;
            if (reply[0] == 'C')
                throw new XplorerException("Checksum error (\"CF\"): the image did not arrive intact and nothing was flashed. " +
                                           "The cartridge has stopped: press RESET and try again.");
            throw new XplorerException($"Unexpected answer {reply[0]:X2}h {reply[1]:X2}h after flashing: " +
                                       "read the ROM back (after RESET) to see what is on the cartridge.");
        }
        finally
        {
            _link.SendTimeout = sendTimeout;
            _link.IdleTimeoutMs = idleTimeout;
        }
    }

    /// <summary>Receives n bytes sent by uploaded code (same handshake as the firmware's).</summary>
    public byte[] ReceiveFromCode(int n, CancellationToken ct = default) =>
        WithShortTimeouts(() => Receive(n, ct));

    /// <summary>Result of <see cref="RunTest"/>.</summary>
    public readonly record struct TestResult(uint MenuCodeWord, uint CartRomWord);

    /// <summary>
    /// Uploads and runs a small test (N64Stubs.Test): it answers "HI", the word at 80000400h
    /// (start of the menu code) and the word at B0400000h (start of the cartridge ROM), then
    /// returns to the menu. Reads nothing else and writes only to N64 RAM.
    /// </summary>
    public TestResult RunTest(CancellationToken ct = default)
    {
        RunCode(N64Stubs.LoadAddress, N64Stubs.Test, ct);
        var r = ReceiveFromCode(10, ct);
        if (r[0] != 'H' || r[1] != 'I')
            throw new XplorerException($"The test code answered {r[0]:X2}h {r[1]:X2}h instead of \"HI\".");
        return new TestResult(BigEndian(r, 2), BigEndian(r, 6));
    }

    /// <summary>Result of <see cref="ProbeGameMode"/>: the words the probe read, and how its
    /// game-mode byte (sent through BF300000h) fared.</summary>
    public sealed record ProbeResult(uint[] Words, string GameModeByte, bool N64SawHandshake);

    /// <summary>Names of <see cref="ProbeResult.Words"/>, in order.</summary>
    public static readonly string[] ProbeWordNames =
    [
        "B0300000h, menu mode (port, reference)",
        "BF300000h, game mode (port?)",
        "B0300000h, game mode",
        "BF400000h, game mode (Xplorer ROM?)",
        "B0400000h, game mode",
        "B0000000h, game mode (game header?)",
        "B0400000h, back in menu mode",
    ];

    /// <summary>
    /// Runs the game-mode probe (N64Stubs.Probe, see stubs/build_stubs.py): switches the cartridge to
    /// game mode the way the firmware does before a game boot, reads some addresses, switches back,
    /// reports them, then tries to send one byte ('g') through BF300000h in game mode. Writes no flash.
    /// </summary>
    public ProbeResult ProbeGameMode(CancellationToken ct = default)
    {
        RunCode(N64Stubs.LoadAddress, N64Stubs.Probe, ct);
        var r = ReceiveFromCode(2 + 7 * 4, ct);
        if (r[0] != 'G' || r[1] != 'M')
            throw new XplorerException($"The probe answered {r[0]:X2}h {r[1]:X2}h instead of \"GM\".");
        var words = new uint[7];
        for (int i = 0; i < 7; i++) words[i] = BigEndian(r, 2 + 4 * i);

        string game;
        int idle = _link.IdleTimeoutMs;
        try
        {
            _link.IdleTimeoutMs = 1500;
            byte g = Receive(1, ct)[0];
            game = g == 'g' ? "received 'g'" : $"received {g:X2}h instead of 'g'";
        }
        catch (XplorerException e) { game = "nothing: " + e.Message; }
        finally { _link.IdleTimeoutMs = idle; }

        byte flag;
        idle = _link.IdleTimeoutMs;
        try
        {
            _link.IdleTimeoutMs = 15000;
            flag = Receive(1, ct)[0];
        }
        finally { _link.IdleTimeoutMs = idle; }
        if (flag != 'Y' && flag != 'N')
            throw new XplorerException($"Probe: game mode byte {game}; then {flag:X2}h instead of 'Y'/'N'.");
        return new ProbeResult(words, game, flag == 'Y');
    }

    /// <summary>What the in-game link answers to 'W' (the menu answers <see cref="PingAnswer"/>).</summary>
    public const byte InGameAnswer = 0x67;   // 'g'

    /// <summary>True when <see cref="Connect"/> found a game with the in-game link instead of the menu.</summary>
    public bool ConnectedInGame { get; private set; }

    /// <summary>
    /// Reads address ranges through the in-game link, one session (game frozen) per 256 KB at most,
    /// so the game runs a moment between the parts. Progress reports the bytes read so far.
    /// </summary>
    public List<(uint Address, byte[] Data)> ReadInGame(IReadOnlyList<(uint Address, int Length)> plan,
        IProgress<long>? progress = null, CancellationToken ct = default)
    {
        const int Piece = 0x10000, PerSession = 0x40000;
        var result = plan.Select(r => (r.Address, Data: new byte[r.Length])).ToList();
        var pieces = new List<(int Range, int Offset, int Length)>();
        for (int i = 0; i < plan.Count; i++)
            for (int o = 0; o < plan[i].Length; o += Piece) pieces.Add((i, o, Math.Min(Piece, plan[i].Length - o)));
        long done = 0;
        for (int k = 0; k < pieces.Count;)
        {
            InGameSession(ct, () =>
            {
                int inSession = 0;
                while (k < pieces.Count && inSession < PerSession)
                {
                    var (ri, off, len) = pieces[k];
                    Read(plan[ri].Address + (uint)off, len, null, ct).CopyTo(result[ri].Data, off);
                    inSession += len; done += len; k++;
                }
            });
            progress?.Report(done);
        }
        return result;
    }

    /// <summary>Writes bytes to N64 memory through the in-game link (one short session).</summary>
    public void WriteInGame(uint address, byte[] data, CancellationToken ct = default) =>
        InGameSession(ct, () => Write(address, data, ct));

    private void InGameSession(CancellationToken ct, Action work)
    {
        byte answer = AttachInGame(ct);
        if (answer != InGameAnswer)
            throw new XplorerException(answer == PingAnswer
                ? "The N64 is in the Xplorer menu, not in a game."
                : $"Unknown answer {answer:X2}h: no in-game link (install it in the menu, then start a game with a cheat on).");
        try { work(); }
        finally { StopReader(ct); }
    }

    /// <summary>
    /// Experimental in-game link, step 1 (in the menu): uploads N64Stubs.InGame, which patches the
    /// menu in RAM so that the next game start also puts the in-game handler into the block the menu
    /// flashes to ROM 3E000h anyway (see stubs/build_stubs.py and the README). A RESET undoes it.
    /// </summary>
    public void InstallInGameLink(CancellationToken ct = default)
    {
        RunCode(N64Stubs.InGameLoadAddress, N64Stubs.InGame, ct);
        var r = ReceiveFromCode(2, ct);
        if (r[0] == 'I' && r[1] == 'N') return;
        if (r[0] == 'I' && r[1] == 'X')
        {
            var w = ReceiveFromCode(4, ct);
            throw new XplorerException($"The menu is another version: 8000652Ch holds {BigEndian(w, 0):X8}h, " +
                                       "not jal 800135D8h. Nothing was changed.");
        }
        throw new XplorerException($"The installer answered {r[0]:X2}h {r[1]:X2}h instead of \"IN\".");
    }

    /// <summary>What the game-start patch reported (see <see cref="WaitForGameStartReport"/>).</summary>
    public sealed record GameStartReport(int Status, int CodeLength, uint CodeAddress, int CodeUsed, byte[] Block)
    {
        public string Describe() => Status switch
        {
            0 => "patched: the in-game link is in the game-start block",
            1 => "not patched: the game-start block does not look as expected",
            2 => $"not patched: no room for the poll (13 words) in the per-interrupt code " +
                 $"({CodeUsed:X}h of {CodeLength:X}h bytes used; switch some cheats off)",
            _ => $"unknown status {Status}",
        };
    }

    /// <summary>
    /// After <see cref="InstallInGameLink"/>: waits until a game is started from the menu and
    /// returns what the patch did ('T' + status + length, address and used size of the
    /// per-interrupt code), and the 2000h-byte block as it went to the flash routine. The patch gives up sending after about a second if nobody listens.
    /// </summary>
    public GameStartReport WaitForGameStartReport(int timeoutMs, CancellationToken ct = default)
    {
        int idle = _link.IdleTimeoutMs;
        try
        {
            _link.IdleTimeoutMs = timeoutMs;
            byte t = Receive(1, ct)[0];
            if (t != 'T') throw new XplorerException($"Game-start report: {t:X2}h instead of 'T'.");
            _link.IdleTimeoutMs = 3000;
            var r = Receive(9, ct);
            var block = new byte[0x2000];
            for (int i = 0; i < block.Length; i += 0x1000)
                Receive(0x1000, ct).CopyTo(block, i);
            return new GameStartReport(r[0], r[1] << 8 | r[2], BigEndian(r, 3), r[7] << 8 | r[8], block);
        }
        finally { _link.IdleTimeoutMs = idle; }
    }

    /// <summary>
    /// Opens a session with the in-game handler: sends 'W' like a ping. The game freezes until
    /// <see cref="StopReader"/> ('Q'); meanwhile <see cref="Read"/> and <see cref="Write"/> work.
    /// Returns the answer: <see cref="InGameAnswer"/>, or <see cref="PingAnswer"/> when the N64 is
    /// in the menu (then there is no session).
    /// </summary>
    public byte AttachInGame(CancellationToken ct = default)
    {
        if (!StableLink)
            throw new XplorerException($"The in-game link needs the adapter firmware LPTUSB9 or later (found '{AdapterFirmware}').");
        byte answer = Ping(ct);
        if (answer == InGameAnswer) _readerRunning = true;
        return answer;
    }

    /// <summary>
    /// Writes bytes to N64 memory through the in-game handler ('P' addr len data; byte stores, so any
    /// address and length). The handler answers the 16-bit sum of what it received.
    /// </summary>
    public void Write(uint address, ReadOnlySpan<byte> data, CancellationToken ct = default)
    {
        if (!_readerRunning) throw new InvalidOperationException("No in-game session (AttachInGame).");
        byte[] bytes = data.ToArray();
        for (int done = 0; done < bytes.Length;)
        {
            int n = Math.Min(ReadBlockSize, bytes.Length - done);
            ushort sum = 0;
            for (int i = 0; i < n; i++) sum += bytes[done + i];
            WithShortTimeouts(() =>
            {
                _link.Send((byte)'P');
                _link.Send32(address + (uint)done);
                _link.Send32((uint)n);
                _link.Send(bytes.AsSpan(done, n).ToArray());
                var r = Receive(2, ct);
                ushort theirs = (ushort)(r[0] << 8 | r[1]);
                if (theirs != sum)
                    throw new XplorerException($"Write at {address + (uint)done:X8}h: the N64 counted {theirs:X4}h, the PC sent {sum:X4}h.");
                return 0;
            });
            done += n;
        }
    }

    /// <summary>Start of the Xplorer 64's own ROM in cartridge space, as the CPU reads it.</summary>
    public const uint RomAddress = 0xB0400000;

    /// <summary>Size of the Xplorer 64 ROM (all known dumps are 256 KB).</summary>
    public const int RomSize = 0x40000;

    /// <summary>Largest block one 'G' asks for (the adapter receives at most 4096 bytes per command).</summary>
    private const int ReadBlockSize = 4096;

    private bool _readerRunning;

    /// <summary>The reader StartReader uploads; another build can be set for experiments (CLI --reader).</summary>
    public byte[] ReaderCode { get; set; } = N64Stubs.Reader;

    /// <summary>Sets the adapter's Xplorer options other than the default (CLI --opts, experiments).</summary>
    public void SetLinkOptions(byte options) => _link.SetXplorerOptions(options);

    /// <summary>
    /// Uploads and starts the reader (N64Stubs.Reader): it answers "RD" and then serves
    /// <see cref="Read"/> until <see cref="StopReader"/>. While it runs the menu is stopped.
    /// </summary>
    public void StartReader(CancellationToken ct = default)
    {
        if (_readerRunning) return;
        if (!StableLink)
            throw new XplorerException($"Reading needs the adapter firmware LPTUSB9 or later (found '{AdapterFirmware}'): " +
                                       "without its stable link options bytes from the cartridge lose bits.");
        RunCode(N64Stubs.LoadAddress, ReaderCode, ct);
        var hello = ReceiveFromCode(2, ct);
        if (hello[0] != 'R' || hello[1] != 'D')
            throw new XplorerException($"The reader answered {hello[0]:X2}h {hello[1]:X2}h instead of \"RD\".");
        _readerRunning = true;
    }

    /// <summary>Lets the reader return to the menu ('Q').</summary>
    public void StopReader(CancellationToken ct = default)
    {
        if (!_readerRunning) return;
        _readerRunning = false;
        WithShortTimeouts(() =>
        {
            _link.Send((byte)'Q');
            var r = Receive(1, ct);
            if (r[0] != 'Q') throw new XplorerException($"The reader answered {r[0]:X2}h instead of 'Q'.");
            return 0;
        });
    }

    /// <summary>
    /// For a reader left running by a program that stopped half-way (killed, unplugged): takes
    /// the bytes it still wants to send until it waits for a command, then sends 'Q' so it
    /// returns to the menu. Returns the number of bytes thrown away. Without a reader running,
    /// this fails (no answer to 'Q'): then the N64 is in its menu anyway or needs a reset.
    /// </summary>
    public int RecoverReader(CancellationToken ct = default)
    {
        int drained = 0;
        int idle = _link.IdleTimeoutMs;
        _link.IdleTimeoutMs = 400;
        try
        {
            for (int errors = 0; drained < 0x200000 && errors < 8;)
            {
                long t0 = Environment.TickCount64;
                try { _link.Receive(1, newer: false, ct); drained++; }
                catch (XplorerException) when (Environment.TickCount64 - t0 >= 400) { break; }   // nothing more: waiting for a command
                catch (XplorerException) { errors++; }   // started half-way through a byte
            }
        }
        finally { _link.IdleTimeoutMs = idle; }
        _readerRunning = true;
        StopReader(ct);
        return drained;
    }

    /// <summary>
    /// Reads length bytes at address (both multiples of 4) through the reader: N64 RDRAM, or
    /// cartridge space such as the Xplorer ROM at <see cref="RomAddress"/>. Each block carries a
    /// 16-bit sum; a block that does not match is read again (up to 3 times).
    /// </summary>
    public byte[] Read(uint address, int length, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (!_readerRunning) throw new InvalidOperationException("The reader is not running (StartReader).");
        if ((address & 3) != 0 || (length & 3) != 0 || length < 0)
            throw new ArgumentException("Address and length must be multiples of 4.");
        var result = new byte[length];
        for (int done = 0; done < length;)
        {
            ct.ThrowIfCancellationRequested();
            int n = Math.Min(ReadBlockSize, length - done);
            for (int attempt = 1; ; attempt++)
            {
                // a block is always finished (about 1 s): cancelled half-way the reader would be
                // out of step and could not be sent back to the menu
                var block = ReadBlock(address + (uint)done, n, CancellationToken.None, out bool sumOk);
                if (sumOk) { block.CopyTo(result, done); break; }
                if (attempt == 3)
                    throw new XplorerException($"Block at {address + (uint)done:X8}h: checksum wrong {attempt} times.");
            }
            done += n;
            progress?.Report(done);
        }
        return result;
    }

    private byte[] ReadBlock(uint address, int n, CancellationToken ct, out bool sumOk)
    {
        var (block, sum) = WithShortTimeouts(() =>
        {
            _link.Send((byte)'G');
            _link.Send32(address);
            _link.Send32((uint)n);
            var data = Receive(n, ct);
            var s = Receive(2, ct);
            return (data, (ushort)(s[0] << 8 | s[1]));
        });
        ushort mine = 0;
        foreach (var b in block) mine += b;
        sumOk = mine == sum;
        return block;
    }

    /// <summary>
    /// Reads the Xplorer 64's ROM (256 KB at B0400000h, in the order the CPU sees it, i.e. the
    /// decoded order of the ".bin" dumps): starts the reader, reads, and returns to the menu.
    /// </summary>
    public byte[] DumpRom(IProgress<int>? progress = null, CancellationToken ct = default)
    {
        StartReader(ct);
        try
        {
            return Read(RomAddress, RomSize, progress, ct);
        }
        finally
        {
            // back to the menu, also after a cancel; a dead link is reported by the caller's error
            try { StopReader(); } catch (XplorerException) { } catch (IOException) { }
        }
    }

    /// <summary>The game cartridge behind the Xplorer, unchanged (at B0000000h the Xplorer shows a patched header).</summary>
    public const uint GameAddress = 0xB2000000;

    /// <summary>Largest game ROM the size check looks for (as X-Killer: 64 MB).</summary>
    public const int MaxGameSize = 64 << 20;

    private const int Mb = 1 << 20;

    /// <summary>
    /// Finds the size of the game ROM, as X-Killer does: the 16 bytes at 20h (the title) are read
    /// again every 1 MB; where they repeat (the ROM mirrors) or start with 00 20h (open bus, which
    /// returns the low address bits), the ROM ends. Needs the reader running.
    /// </summary>
    public int GameRomSize(CancellationToken ct = default)
    {
        var header = Read(GameAddress, 0x40, null, ct);
        if (BigEndian(header, 0) != 0x80371240)
            throw new XplorerException($"No game cartridge found behind the Xplorer (first word {BigEndian(header, 0):X8}h, not 80371240h).");
        var title = header.AsSpan(0x20, 16).ToArray();
        for (int mb = 1; mb < MaxGameSize / Mb; mb++)
        {
            var probe = Read(GameAddress + (uint)(mb * Mb) + 0x20, 16, null, ct);
            if (probe.AsSpan().SequenceEqual(title) || (probe[0] == 0x00 && probe[1] == 0x20))
                return mb * Mb;
        }
        return MaxGameSize;
    }

    /// <summary>
    /// Starts the reader and reads the game's header (40h bytes at B2000000h), e.g. to name the
    /// file before <see cref="DumpGame"/>. The reader keeps running: call DumpGame or StopReader.
    /// Null when there is no game cartridge (the reader is then stopped again).
    /// </summary>
    public byte[]? ReadGameHeader(CancellationToken ct = default)
    {
        StartReader(ct);
        var header = Read(GameAddress, 0x40, null, ct);
        if (BigEndian(header, 0) == 0x80371240) return header;
        StopReader(ct);
        return null;
    }

    /// <summary>Game code from the header (4 letters at 3Bh, e.g. "NSMJ").</summary>
    public static string GameCode(ReadOnlySpan<byte> header) =>
        new string(header.Slice(0x3B, 4).ToArray().Select(b => b is >= 0x20 and < 0x7F ? (char)b : '_').ToArray());

    /// <summary>Game ROM name from its header (20h, 20 bytes), trimmed.</summary>
    public static string GameTitle(ReadOnlySpan<byte> header) =>
        new string(header.Slice(0x20, 20).ToArray().Select(b => b is >= 0x20 and < 0x7F ? (char)b : ' ').ToArray()).Trim();

    /// <summary>
    /// Dumps the game cartridge behind the Xplorer (big-endian .z64 order, as the CPU reads it):
    /// starts the reader, finds the size, reads 1 MB at a time and returns to the menu.
    /// sizeKnown is called once with the size before the reading starts.
    /// </summary>
    public byte[] DumpGame(Action<int>? sizeKnown = null, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        StartReader(ct);
        try
        {
            int size = GameRomSize(ct);
            sizeKnown?.Invoke(size);
            var rom = new byte[size];
            for (int done = 0; done < size; done += Mb)
            {
                int start = done;
                var part = Read(GameAddress + (uint)done, Mb,
                    progress is null ? null : new Relay(n => progress.Report(start + n)), ct);
                part.CopyTo(rom, done);
            }
            return rom;
        }
        finally
        {
            try { StopReader(); } catch (XplorerException) { } catch (IOException) { }
        }
    }

    private sealed class Relay(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private static uint BigEndian(byte[] b, int i) =>
        (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);

    // no "newer" wait: after its last 3-bit piece the cartridge leaves 100h in the register
    private byte[] Receive(int n, CancellationToken ct) => _link.Receive(n, newer: false, ct);

    private T WithShortTimeouts<T>(Func<T> action)
    {
        byte sendTimeout = _link.SendTimeout;
        int idleTimeout = _link.IdleTimeoutMs;
        _link.SendTimeout = PingTimeoutMs / 100;
        _link.IdleTimeoutMs = PingTimeoutMs;
        try { return action(); }
        finally
        {
            _link.SendTimeout = sendTimeout;
            _link.IdleTimeoutMs = idleTimeout;
        }
    }

    public void Dispose()
    {
        try { StopReader(); } catch (XplorerException) { } catch (IOException) { }
        _link.Dispose();
    }
}
