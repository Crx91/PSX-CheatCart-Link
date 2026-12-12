# Xplorer64 Link

A Windows tool for the Xplorer 64 / Xploder 64 (N64 cheat cartridge by FCD for Blaze), in the layout
and theme of [Xplorer Link](../xplorer-link/README.md). It talks to the cartridge through the same
LPTUSB adapter and shares its adapter code (`LptUsbLink` in `XplorerLink.Core`) and its look
(`Theme.cs` and the icon, linked from `../xplorer-link`).

**Needs the RP2350-Plus adapter** with firmware `LPTUSB9`
([`../../firmware-rp2350`](../../firmware-rp2350/README.md)). Reading from the cartridge depends on
its Xplorer options `o` (see [Receiving: lost bits](#receiving-lost-bits-fixed-with-lptusb9)); with
the Pro Micro (`LPTUSB7`) or `LPTUSB8` only the ping is reliable.

Status: tested with an Xplorer 64 v1.067e b2515 in its main menu. Ping, running uploaded code, ROM
dump (256 KB in about 10-19 s, two dumps identical), game dump (Super Mario 64 Shindou, 8 MB in
9 min 30 s, header checksum matching), flashing an edited code list and back, and the in-game link
with memory search on Super Mario 64 all work. The code list editor window is not yet tested.

## Using it

1. Switch on the N64 with the Xplorer 64 and stay in its own menu: the cartridge does not listen in
   a game (until the in-game link is installed, see below).
2. Start `Xplorer64Link.exe` and click **Connect**. The adapter is found automatically; a ping must
   answer 36h.

| Feature | Command | State |
|---|---|---|
| Connect, Ping (button / `xplorer64 ping [count]`): shows the answer byte and the time | `WW` | done, tested |
| Code list (button / `xplorer64 codelist <rom> [txt]`): the game and code list of the cartridge or a ROM image, encrypted codes decrypted, export as text | – (reads the ROM) | done, tested |
| Edit the code list (window / `xplorer64 codelist-build <rom> <txt> <out>`): add, rename, delete, move games, cheats, headings and codes; import/export text; save a new ROM image (only the list area changes) | – (PC only) | done; CLI tested (all known ROMs rebuild byte-identical through text), window not yet |
| Flash an edited ROM image (Code list window: **Flash to cartridge**; `xplorer64 flash`), see [Flashing](#flashing-u) | `U` | done, tested (flash + flash back, verified after RESET) |
| Dump ROM (button / `xplorer64 dump-rom [file]`): the Xplorer 64's own 256 KB ROM, with the game list and codes | `WX` + reader | done, tested |
| Dump game (button / `xplorer64 dump-game [file]`): the game cartridge behind the Xplorer, from B2000000h, checked with the header checksum | `WX` + reader | done, tested |
| Read memory (`xplorer64 read <addr> <len> [file]`): in the menu, any address `lw` can read | `WX` + reader | done, tested (CLI) |
| In-game link: **Install link** / **Test link**, read and write memory in a running game | `X` + hook | experimental, works (needs at least one cheat on) |
| Memory search in a running game (main window, as in Xplorer Link) | in-game link | experimental, works (lives and coins found in Super Mario 64) |
| Recover (`xplorer64 recover`): stop a reader left running by a killed read, back to the menu | `Q` | done, tested |
| Run test (`xplorer64 run-test`): upload `N64Stubs.Test` with `X`, read what it sends | `WX` | done, tested (CLI only) |

### In-game link and memory search

The Xplorer 64 menu has no command to read memory in a game, so Xplorer64 Link adds its own: in the
menu, **Install link** patches the menu in RAM; then start a game with **at least one cheat on**.
At the game start the cartridge copies a small hook along with the cheats. **Test link** checks that
the game answers. Nothing in the menu part of the ROM changes. Details are in
[In-game link](#in-game-link-experimental-works-2026-12-12).

The search is on the main window, laid out as in Xplorer Link: the possibilities list at the top
(it also shows the last search offline, to copy codes), then "Search Operation" with Begin, Size
(8 / 16 / 32 bit), Clear, Possibilities, Greater / Less / Equal / Different and Value / Ranged, and
Refresh values. Right-click an address for Set Value (also on double-click), Copy Code and Copy
Address. The search is kept in `%APPDATA%\Xplorer64Link\search`. Reading the full 4 MB RAM takes
about 3.5 minutes; later steps read only the memory around the candidates left.

## Projects

- `src/Xplorer64Link.Core`: `Xplorer64Client` (the cartridge commands), `CodeList`, `CheatSearch`
  and `N64Checksum`, on top of `LptUsbLink` from `../xplorer-link/src/XplorerLink.Core`.
- `src/Xplorer64Link.App`: the WinForms app (`Xplorer64Link.exe`); settings and log in
  `%APPDATA%\Xplorer64Link`.
- `src/Xplorer64Link.Cli`: the command-line tool (`xplorer64.exe`):

```
xplorer64 [--port COM9] ping [count]
xplorer64 [--port COM9] read <addr> <len> [file]
xplorer64 [--port COM9] dump-rom [file]
xplorer64 [--port COM9] dump-game [file]
xplorer64 [--port COM9] recover
xplorer64 codelist <rom.bin> [out.txt]
xplorer64 codelist-build <rom.bin> <list.txt> <out.bin>
xplorer64 [--port COM9] flash <image.bin> [--yes]       without --yes it only checks
xplorer64 [--port COM9] upload-test <image.bin>         dry run of the flash transfer
xplorer64 [--port COM9] verify-rom <image.bin>          compare the ROM with an image after RESET
xplorer64 [--port COM9] ingame-install                  in the menu; then start a game
xplorer64 [--port COM9] ingame-ping
xplorer64 [--port COM9] ingame-read <addr> <len> [file]
xplorer64 [--port COM9] ingame-write <addr> <hex bytes>
xplorer64 [--port COM9] [--dir d] [--size 1|2|4] search-new [start len]
xplorer64 [--port COM9] [--dir d] search <filter> [value]
xplorer64 [--dir d] search-list [n]
xplorer64 [--port COM9] run-test
xplorer64 [--port COM9] probe-game-mode                 research
```

- `stubs/build_stubs.py`: assembles the N64 code uploaded with `X` (keystone-engine) into
  `src/Xplorer64Link.Core/N64Stubs.g.cs`.

Build: `dotnet build Xplorer64Link.sln -c Release` (.NET 10 SDK). Running it needs the .NET 10
Desktop Runtime.

## Research notes

Sources: X-Killer v0.60 (Tim Schuerewegen, 12-01-2000), the only old PC tool that supports the
Xplorer64 (X-Link 95 and the DOS X-Link have no N64 code at all), and the Xplorer64 firmware itself
(the LibreShark dumps, disassembled; see [Firmware dumps](#firmware-dumps)).

**In short:** the wire protocol is the PSX Xplorer's, but the Xplorer64 menu answers only three
commands: `W` (ping, reply `6`), `U` (receive and flash a ROM) and `X` (receive and run code).
It has no memory read, so X-Killer's backup, memory editor and game dump (which use `WG`) get no
answer from a stock cartridge.

### Ping and the opening `W`

The N64 must be on with the Xplorer 64 in its own menu: the cartridge does not listen in a game.
The ping sends `WW`, like X-Killer: the menu's command loop throws the first byte away and takes the
second as the command (see "Command loop" below). It reads and writes nothing on the cartridge.
A single `W` leaves the cartridge waiting for the command byte; the next ping then gets out of step
and the menu can hang until RESET.

The opening `W` of every command is put on the lines by hand (`SendOpeningByte`): the strobe
stays high until the menu acknowledges, and after the release the menu must clear its register.
Two reasons. The cartridge's port register keeps its last value through a console reset, so after
an aborted transfer its acknowledge can still be high; the adapter's normal send would take that as
the answer (then the strobe is held 300 ms instead). And after uploaded code has returned, the menu
does not take a byte while the strobe stays high; it does after the strobe has been low a while, so
a try that gets no acknowledge within 500 ms is released and repeated (up to 10 s; in practice the
ping after `run-test` takes about 750 ms).

### Receiving: lost bits (fixed with LPTUSB9)

Bytes from the cartridge sometimes arrive with a 1 read as 0 (mostly SLCT, bit 3 of a byte), and
in longer transfers the adapter gets a handshake step out of step ("no start marker"). Stepping the
same transfer by hand (strobe toggled every 30 ms, lines read in between) gives every bit right.
Likely cause: slow or bouncing edges. The adapter has only internal pull-ups where a PC port has
a few kΩ, it released SELECT IN to that pull-up for "high", and it samples right after the
acknowledge edge, so it read too early or saw a false edge (and the cartridge may have seen extra
strobe edges). Pull-up resistors were not wanted, since the adapter also serves the PSX carts.

Fix: the RP2350 firmware `LPTUSB9` has the Xplorer options command `'o'` (see
`firmware-rp2350/README.md`). Xplorer64 Link switches on both when it opens the adapter: ACK only
counts after a stable time at its new level (2 µs; 10 µs on older `LPTUSB9` builds), and
SELECT IN is driven high. They are cleared when the port
closes, so Xplorer Link and Shark Link see the old behaviour. With them, `run-test` reads every
byte right.

Before that fix two workarounds went in and stayed: the test code puts the data bits on the lines
first and the handshake in a second write after a pause (`put` in `stubs/build_stubs.py`; the pause
can be shortened for speed), and `RunCode` tells "OK" and "CF" apart by the first byte only
(4Fh/47h against 43h), in case bit 3 of a firmware-sent byte is lost.

### Link protocol: the same as the PSX Xplorer

X-Killer uses one set of parallel port routines for the PSX Xplorer and the Xplorer64; nothing in
the transfer code depends on the cartridge type:

- A byte goes out on the data lines (base port), then a strobe on the control port (base+2: 00h, then 08h),
  each half waiting for the cartridge's handshake bit (status bit, value 8 after the lookup below).
- Reading: status port (base+1) bits 4-7, translated by the table `04 05 06 07 0C 0D 0E 0F 00 01 02 03 08 09 0A 0B`
  (bit 3 = handshake, bits 0-2 = data); a byte is three 3-bit pieces. This is the same nibble scheme
  `LptUsbLink` / `XplorerClient` already use for the PSX cartridge.
- Every command starts with `W` (57h), then the command letter. Addresses and lengths are 32-bit,
  big-endian (sent high byte first). A read ends with a 16-bit checksum; X-Killer repeats a block on a mismatch.

| Command | Use on the Xplorer64 (X-Killer) |
|---|---|
| 5757h `WW` | status: the cartridge answers one byte |
| 5747h `WG` addr32 len32 | read memory (GetMem); the only read X-Killer uses on the Xplorer64 (not in the firmware, see below) |
| 5755h `WU` addr32 len32 data | upload (ROM upgrade: the ROM file goes to 80180000h) |
| 5754h `WT` | TurboGetMem: X-Killer switches it off for the Xplorer64 (and for X-Flash) and uses `WG` |
| 5742h `WB` | used after an upload only for the PSX (burn); never sent to the Xplorer64 |

#### Status byte (5757h)

| Byte | Meaning (X-Killer text) |
|---|---|
| 36h ("6") | Xplorer64 - in menu |
| 58h ("X") | Xplorer PSX - in menu |
| 47h ("G") | Xplorer PSX - in game |
| E0h | X-Run |
| F0h | X-Flash CD v0.1 |
| F1h | X-Flash CD v1.0 |

There is no "Xplorer64 - in game" state: X-Killer only talks to the Xplorer64 in its menu.

### N64 addresses used by X-Killer (KSEG1, as sent in `WG`)

| Range | Contents |
|---|---|
| B0400000h-B043FFFFh | Xplorer64 ROM (256 KB; ROM backup reads 40000h bytes from here) |
| B2000000h-B5FFFFFFh | game cartridge ROM (4 x 16 MB in the memory editor) |
| 80180000h | N64 RAM: target of the ROM upgrade upload |
| 80100000h | N64 RAM: speed test (1 MB) |

- **ROM info:** reads 100h bytes at B0400000h, a 16-bit word at B04040DEh, then 100h bytes at
  B0400000h + 13CB8h + that word.
- **Game ROM dump:** reads 16 bytes at B2000020h (the game title in the N64 header), then the same
  16 bytes every 1 MB further on; where they repeat (mirror) or start with `00 20`, the ROM ends (max 64 MB).
  It then reads the game ROM in 1 MB `WG` blocks from B2000000h ("Dumping part nn/nn").
- **ROM upgrade:** only checks that the file is an Xplorer64 ROM, uploads it with `WU` to 80180000h and
  sends nothing more: the firmware burns it on `U` by itself (see below).
- `headers.bin` (XOR with (offset + 3Bh), CR-separated) is only a list of PSX firmware releases for ROM
  recognition; it has nothing to do with the N64.

### The firmware side

Same in all six dumps (1.000E b1772 to 1.067U b1864); addresses below are from 1.067E b2515 (orange).
The decoded ROM (`xplorer64-*.bin`) is big-endian MIPS: file 4000h-18000h runs at 80000400h
(VA = file offset + 7FFFC400h), the in-game trainer block at file 28000h runs at 80751000h.

**Port register:** one 32-bit cartridge register at B0300000h (base B0000000h, a constant in the data
at 8001DFB0h, + 300000h), read and written
through the PI (80011524h read, 800114A4h write).
- PC to N64: bits 0-7 = data byte, bit 10 (400h) = the PC's strobe. A byte is taken on strobe high and
  acknowledged by writing 800h, then 0.
- N64 to PC: three pieces per byte (bits 7-6, 5-3, 2-0) in bits 8-10, with bit 11 (800h) as the
  handshake bit: 1, 0, 1, then 100h (handshake 0) at the end; the first piece also has 400h set (the
  "start marker" the adapter checks). Between pieces it waits for the PC's strobe to toggle. This is the
  adapter's normal receive (`'y'` without the "newer" wait: the register keeps 100h afterwards).

**Command loop** (80012B48h, called from the menu's main loop and from the flash screens):
1. Poll: only when the register reads `457h` twice (strobe + `W`) is a command accepted.
2. Read two bytes (with interrupts off): the first (80012868h, the same strobe as the poll) is thrown
   away, the second (800125F4h) is the command. Hence X-Killer's `WW`; confirmed on hardware.
   - `W` (57h): reply `36h` ("6").
   - `U` (55h) or `X` (58h): go to the transfer routine (80012968h).
   - anything else: ignored (no reply). There is no `G`, `T`, `S` or `B` in the menu.
3. Transfer routine: addr32, len32 (big-endian), then len data bytes, stored at addr in N64 RAM.
   The checksum is the 16-bit sum of the data bytes; the two bytes are exchanged high byte first
   (the N64 receives one and sends its own at the same time). A mismatch gives `CF` and a hang.
   - `X`: reply `OK`, then jump to addr (run the uploaded code).
   - `U`: shows "Receiving ROM" before the data and "Flashing ROM" after it, writes the buffer to
     the flash from offset 0 (800135D8h), then verifies it (80013548h).
     Success: `OF`, "Flash Completed. Press RESET button to restart" (the command loop keeps
     running). Failure: `FF`, "Flash Failure!!! Comms available": the loop keeps running but a flag
     (8001DFB4h) makes it ignore everything except `U`, so a new image can be sent.
   - (The routine also has an `S` branch that replies `OK`, but the loop never sends `S` to it.)

**ROM image for `U`:** the `.bin` and `.scrambled.bin` dumps hold the same bytes in another order
(pure address scrambling on the board). The CPU runs the decoded order, so the flash routine most
likely writes what the N64 sees, i.e. the decoded `.bin` form. Not tested; but reading B0400000h
from code run with `X` gives 28432920h ("(C) "), the first word of the decoded `.bin`.

**`X` on hardware:** works as read from the firmware: `W` `X`, address, length (big-endian), data,
checksum exchange, "OK", then `jalr` to the address with interrupts off; code that returns with
`jr ra` lands back in the menu. The firmware stores the data with `sb` and flushes no cache, so
upload to an uncached address: Xplorer64 Link uses A0180000h (X-Killer's 80180000h, uncached).

**Reader (`N64Stubs.Reader`, run with `X`):** moves itself to the cached view (see Speed), answers "RD", then serves commands until `Q`:
`G` addr32 len32 sends len bytes from addr (multiples of 4; RDRAM, or cartridge space such as the
ROM at B0400000h, read with `lw`) followed by their 16-bit sum, high byte first; `Q` answers `Q`
and returns to the menu; anything else answers `?`. `Xplorer64Client.Read` asks for 4 KB blocks
(the adapter's largest receive), checks the sum and reads a bad block again. A cancel takes effect
between blocks, so the reader can always be sent back to the menu. About 26 KB/s with the 2 µs stable
time (14.5 KB/s with 10 µs).

ROM dump of the test cartridge (v1.067e b2515 orange): code identical to the LibreShark dump; it
differs only at 30A22h-33C92h (the game and code list), 3EF03h-3EF2Bh and 3F000h-3F4A7h (settings
or user data).

**Game dump (`dump-game`):** the game cartridge sits behind the Xplorer at B2000000h-B5FFFFFFh,
unchanged; at B0000000h the console sees the same ROM with a different header checksum (the
Xplorer patches the header). The size is found as X-Killer does it: the title (16 bytes at 20h)
is read every 1 MB; where it repeats (mirror) or starts with 00 20h (open bus returns the low
address bits) the ROM ends, at most 64 MB. The dump is saved big-endian (.z64) and checked with
`N64Checksum`: the boot checksum over 1000h-100FFFh for the CIC 6102/6103/6105/6106 variants must
match CRC1/CRC2 in the header.

**Speed.** Reading 64 KB from the game cartridge (adapter options 03h):

| Reader build | 64 KB | KB/s |
|---|---|---|
| first version: uncached (A0180000h), put delay 16, data first | 14.3 s | 4.5 |
| uncached, put delay 1, data first | 8.2 s | 8.0 |
| uncached, put delay 1, no data first | 7.2 s | 9.1 |
| **cached (80180000h), no data first** (now the default) | 4.5 s | 14.5 |
| without the adapter's stable-ACK option | out of step | – |

The code arrives uncached, where every instruction fetch goes to RDRAM, so the first version spent
most of its time running its own loops. Now `start` invalidates the I- and D-cache lines over
80180000h-801807FFh and jumps to the cached view. What is left is mostly the adapter: four
handshake edges per byte, each stable for a while before it counts. The adapter took 10 µs
(`XOPT_STABLE_US`); now it takes the time from bits 4-7 of `'o'` (same ID `LPTUSB9`: the legacy
shim reads only one digit, so `LPTUSB10` would break GSPro / GSCC / X-Link 95). Measured on the whole ROM
(256 KB, every read byte-identical to the 10 µs read) and the 256 KB upload (`upload-test`):

| `'o'` | stable time | ROM read | upload |
|---|---|---|---|
| 03h | 10 µs (bits 4-7 = 0, or an older `LPTUSB9` build) | 18.1 s | 20.7 s |
| 53h | 5 µs | 12.8 s | – |
| 33h | 3 µs | 10.4 s | – |
| **23h** | **2 µs (now the default)** | 9.8 s | 11.4 s |
| 13h | 1 µs (four reads, all right) | 8.2 s | 10.5 s |

2 µs keeps a margin over the shortest time that worked. Older `LPTUSB9` builds ignore bits 4-7, so the same
options work there at the old speed. An 8 MB game took 9 min 30 s at 10 µs (Super Mario 64 Shindou,
NSMJ rev 03, 14.4 KB/s, CRC matches CIC 6102, SHA-1 3F319AE697533A255A1003D09202379D78D5A2E0);
with 2 µs it takes about 5 minutes (measured in the app; the ROM dump there took 10 s).

**Experiments:** `python stubs/build_stubs.py --bin FILE [--put-delay N] [--no-data-first]` builds
only the reader; the CLI takes `--reader FILE` (upload that reader instead) and `--opts XX` (other
adapter Xplorer options) before the command, e.g.
`xplorer64 --reader r.bin --opts 13 read B2000000 64K out.bin`.

**`xplorer64 recover`:** after a read that was killed half-way the reader on the N64 still waits
to send the rest of its block; `recover` takes those bytes, sends `Q` and pings, so the menu comes
back without a reset.

### The code list in the ROM

The game and code list is part of the Xplorer 64's flash, at 30000h-3DFFFh of the ROM image
(cartridge B0430000h, 56 KB; the 8 KB after it, 3E000h-3FFFFh, hold settings). The firmware
copies it to RAM and walks it at 80007434h (v1.067e); `CodeList` in Core reads and writes it:

| Part | Bytes |
|---|---|
| game | name, 00h, number of cheats (1 byte) |
| cheat | name, 00h, number of code lines (1 byte; bit 7 is a flag, masked off), the lines |
| code line | 6 bytes: address (4) + value (2) |
| end | FFh (or 00h) where the next game name would start |

- A cheat with no lines is a heading ("Trick Attack Stop Timer Codes").
- In names, F7h-FFh stand for words (table at 80014084h): "Infinite ", "Always ", "Player",
  "Unlimited ", "Activate ", "Health", "Energy", "Lives", "Have ".
- Code lines are stored either Xploder-encrypted or plain. Decryption, from
  [EnHacklopedia](https://doc.kodewerx.org/hacking_n64.html): byte 0 XOR 68h; byte i (1-5)
  (b + 2Bh) XOR (80h + i). The factory list's E8/C8/EB/CB/DB/ED/E3/E0 lines decrypt to types 80,
  A0, 83, A3, B3, 85, 8B, 88 (e.g. `E8674247 5959` = `8013EFF1 0001`, Aero Gauge "Always Finish
  First"); lines starting 82, 83, 2A, 2C, 3F, 50, D0, ... are plain (`837FC896 0063` = DK64
  99 coins). The firmware does not decrypt when loading the list (80006e98h copies the 6 bytes);
  where it tells the forms apart is not yet found, so `CodeLine.IsEncrypted` goes by the first
  byte.
- All known ROMs parse and write back byte-identical: v1.000e b1772 (35 games), b1834 (50),
  v1.067e b2510 (8), b2515 (80 games, 453 cheats), v1.067g b1930 (121 games, 2615 cheats, 56154
  of 57344 bytes), v1.067u b1864 (155); the test cartridge: 90 games, 552 cheats (10 games added
  by hand, plain codes).

**Text form** (`codelist`, Export text; read back by `codelist-build`, Import text): a game name at
the line start, its cheats indented 2 spaces (`[name]` = heading), code lines 4 spaces
(`AAAAAAAA VVVV`, anything after the 12 hex digits ignored, so `E87D49BE 59C8  = 8029F66A 0076`
keeps the stored, encrypted form). In names `{Infinite }`, `{Health}`, ... are the one-byte words,
`<XX>` is byte XXh, and spaces at the start or end are written `<20>`; so every known ROM
exports and rebuilds byte-identical. New codes are stored as typed (plain), as the cartridge does
with codes entered by hand.

**Limits** (`CodeList.Validate`): names at most 32 characters, stored and as shown (the firmware
copies a name into a 32-byte buffer; no Datel list goes beyond 32); at most 255 cheats per game and
127 code lines per cheat; the whole list at most 57,344 bytes. A game name may not start with
`{Have }` (FFh ends the list). The rest of the area is filled with FFh, as on the cartridge.

**Saving** writes a copy of the base ROM image (the cartridge's own dump) with only 30000h-3DFFFh
changed; it is checked to read back the same list and to differ nowhere else. Writing it to the
cartridge needs the firmware's flash upgrade (`U`, the whole 256 KB), see below.

## Flashing (`U`)

From the firmware (v1.067e; transfer routine 80012968h):

- `W` `U` addr32 len32, the image, then the 16-bit byte sum exchanged as for `X`. The hook at
  80000A08h shows "Receiving ROM", then "Flashing ROM". A wrong sum answers "CF" and stops before
  anything is flashed.
- 800135D8h finds the chip type (autoselect 90h; DADAh, A4A4h, D5D5h, or SST BFBFh after 80h/60h),
  then compares the image with the flash word by word and rewrites a page (128 or 256 words,
  AAh/55h/A0h, toggle poll) only where something differs. Changing only the code list rewrites
  only pages inside 30000h-3DFFFh: the boot code and menu pages are not touched.
- 80013548h compares the whole flash with the image: "OF" + "Flash Completed. Press RESET button
  to restart", or "FF" + "Flash Failure!!! Comms available". The menu runs from RDRAM, so after a
  failure the comms loop still runs and only takes `U` again: flash once more without switching off.
- The cartridge itself writes into the same area when codes are entered by hand, and X-Killer
  uses `U` the same way (buffer 80180000h).

`xplorer64 flash <image>` reads the ROM first and refuses an image that differs outside the code
list area; without `--yes` it only checks. `upload-test <image>` is a dry run of the transfer: the
same 256 KB via `X` to RAM behind a `jr ra` (20.7 s, received intact, menu back).
`verify-rom <image>` compares after RESET.

In the window, **Flash to cartridge** does the same: it builds the image from the list (on the
ROM it was read from), reads the cartridge's ROM, refuses differences outside the list area,
shows how many blocks change and asks; after "OF" it asks for RESET and reads the ROM back.

Tested: one game added ("Xplorer64 Link test", 44 bytes, one 256-byte block at 33C93h): "OF"
after 23 s (about 21 s sending), and after RESET the ROM read back identical to the image. Flashing the original dump back: the same
block, "OF", and the ROM read back identical to the original again.

**What this means for a PC tool:**
- Ping (`WW`) and ROM upgrade (`U` to a RAM buffer, e.g. 80180000h as X-Killer) need nothing more.
- Reading anything (ROM backup, memory, game ROM dump) needs our own code: upload a small MIPS
  routine with `X` that answers `G` (and anything else we want) with the same register and handshake.
  The firmware also has a plugin loader ("Plugin Available. Press L + R to launch Plugin").

## In game: how the cheats run (research for live code search)

Read from 1.067E b2515 (`rom1.bin`, the cartridge here) and the orange dump. The register addresses
and the in-game link below are tested on hardware.

**Cartridge modes.** A read of B02F0000h switches the cartridge to game mode: the game ROM appears at
B0000000h. A read of BF200000h switches back. In game mode the Xplorer ROM stays visible at
**BF400000h** (offset 0 = BF400000h), and the CPU runs hook code straight from it (BF43Fxxxh).

**Game start** (8000653Ch-80006620h, then 80005D5Ch, 80005C98h, 80005A90h):
1. 80005D5Ch copies the hook template (800066B0h-80006AB0h, 400h bytes) to a buffer, and 8000850Ch
   compiles the active codes behind it.
2. The menu then **flashes 2000h bytes to ROM offset 3E000h-40000h on every game start** (call at
   8000652Ch): the hook at 3F000h, the game's header (40h bytes) at 3F400h, and the per-interrupt code at
   3F460h (A0h, 140h or 820h bytes, depending on the mode flags 8001486Ch/80014870h/80014874h). In the
   trainer mode the first words become `lui k0,8075 / addiu k0,k0,1080 / jr k0` (jump to the trainer).
   That is why our dumps read zeros at 3F000h: no game was started since the last write. The orange
   dump still holds a GoldenEye session there.
3. If the trainer is on (80014874h), the in-game block (ROM 28000h, 8000h bytes) is copied to 80751000h
   (it needs the Expansion Pak), and two jumps in it are patched.
4. 80005A90h copies a small boot program (8000A060h, 1000h bytes) to SP memory (A4001000h) and runs it.
   It reads B02F0000h, copies the game's IPL3, points the exception vector 80000180h at BF43F380h, sets
   WatchLo to 181h (stop on writes to 180h) and starts the game's boot code.

**Hook chain (in game).**
- When the game's OS writes its own exception handler at 80000180h, the watchpoint fires. The handler at
  BF43F380h/BF43F110h finds the OS handler's start (after `jr t1` 01200008h), saves its first 4
  instructions and replaces them with `lui k0,BF43 / ori k0,F220 / jr k0`.
- BF43F220h restores those instructions, writes a jump at 80000180h to the per-interrupt code, and copies
  that code (3F460h, 170h bytes in the orange dump) to **A0000190h**.
- **The per-interrupt code** (A0000190h) runs on every exception: if Cause = watch (17h), it goes to
  BF43F000h (the watch handler re-arms the hook); otherwise it runs the compiled cheats (plain `sb`/`sh`
  with k0/k1) and then jumps back to the game's handler. RAM space there is small (80000190h-80000300h
  without trainer).
- The trainer (80751080h) also runs per interrupt: on an SI interrupt with the button combo 3020h on
  pad 1 it saves all registers, switches to its own stack (807FFFF0h) and calls 8075607Ch with the game
  frozen. **It never touches the cartridge** (only MI, SI and VI registers): there is no PC link in game.

**Free ROM space** (zeros in `rom1.bin`; nothing loads or flashes it, as far as seen):
- 0973h-3C80h (about 12 KB), in the header area before the code at 4000h.
- 25BACh-28000h (about 9 KB), before the in-game block.
- Not usable: 2F4C8h-30000h (copied with the trainer block, then cleared as its bss) and 3E000h-40000h
  (rewritten on every game start).

**PC link in game:**
- **The comms register in game mode is at BF300000h** (tested 2026-12-12 with `probe-game-mode`, stub
  `PROBE` in `stubs/build_stubs.py`). The stub switched to game mode (read B02F0000h), read the
  addresses below, switched back (read BF200000h), and then sent one byte through BF300000h in game
  mode with the normal handshake. The PC received it, and the menu answered the ping afterwards.

  | Read | Mode | Value |
  |---|---|---|
  | B0300000h (port) | menu | 00240024 |
  | BF300000h | game | 00240024 (the port) |
  | B0300000h | game | DB2A5B1A (game ROM) |
  | BF400000h | game | 28432920 = "(C) " (Xplorer ROM) |
  | B0400000h | game | 208700B9 (game ROM) |
  | B0000000h | game | 80371240 (game header) |
  | B0400000h | menu again | 28432920 |

### In-game link (experimental, works: 2026-12-12)

Tested with Super Mario 64 and one cheat on. Nothing in the menu part of the ROM changes: only the
game-start block (3E000h-40000h) gets the extra code, and the menu writes that block on every game
start anyway. All pieces are in `stubs/build_stubs.py` (`INSTALL`, `POLL`, `HANDLER`).

```
xplorer64 ingame-install        # in the menu: patch menu RAM, then start a game (waits for its report)
xplorer64 ingame-ping           # in game: answer 'g', game frozen until 'Q'
xplorer64 ingame-read 80000400 64 [file]
xplorer64 ingame-write <addr> <hex bytes>
xplorer64 search-new             # dump RAM for a search; then change a value in the game
xplorer64 search inc             # or changed / dec / eq 5 / inc-by 1 ...
```

How it works:
1. `ingame-install` uploads 80220000h with `X` (menu RAM that the menu leaves zero; **not 80180000h**,
   which is the menu's second frame buffer). It replaces the menu's call of the flash routine at
   8000652Ch (`jal 800135D8h`, the game-start block) with a call of TRAMP.
2. TRAMP runs at the game start. It inserts POLL (13 words) after the watch check of the
   per-interrupt code, at block 1460h + 20h, and moves the cheats down. It puts the 7-word PI-write
   helper in the last 20h bytes of that code and HANDLER at block 0 (ROM 3E000h). Then it reports
   'T' + status + layout + the whole block to the PC (each byte with a time limit) and calls the real
   flash routine. If the layout differs or there is no room, the block goes out unchanged.
3. In game, POLL runs on every exception: PI idle and the port (BF300000h) reads 457h under mask 4FFh
   → jump to HANDLER at BF43E000h. HANDLER saves its registers below the game's sp, then answers
   'W' with 'g' and serves `G` (read, same as the reader), `P` addr len data (write bytes, answers the
   16-bit sum) and `Q` (game runs on).

Memory search (in game, on top of the link): `search-new [start len]` dumps RAM (default
80000000h, 4 MB, about 3.5 min) into a folder (`--dir`, default `x64search`; `--size 1|2|4` for the
value size). Each `search <filter> [value]` reads only the memory around the candidates left and
filters: `changed`, `same`, `inc`, `dec`, `inc-by n`, `dec-by n`, `eq n`, `ne n`, `gt n`, `lt n`,
`range n m` (values big-endian, unsigned; n decimal or hex with `h`). `search-list [n]` shows them. Reading goes
in parts of 256 KB at most, one in-game session each, so the game runs a moment between parts.
Tested 2026-12-12 on 64 KB with a byte changed by `ingame-write` (found back through changed, eq,
inc-by and dec), then on Super Mario 64 for the coin count: 4 MB dump (3.6 min), `--size 2`,
`inc-by 5` → 385 left, `eq 5` → 131 (3 s), `eq 6` → 3 (1 s): 8023007Ch, 8031DA68h, 8031DA8Ah.
`ingame-write 8031DA68 0032` made the HUD show 50 coins (as a code: `8131DA68 0032`). The logic is in
`CheatSearch.cs`.

In the app the search is on the main window, laid out as Xplorer Link: the possibilities list at the
top (it also shows the last search offline, to copy codes), then "Search Operation", then "Control"
with Install link / Test link, and a small log at the bottom. "Search Operation" has the same
buttons as Xplorer Link: Begin (read the RAM range), Size (8 / 16 / 32 bit), Clear (drop the
search, nothing is read), Possibilities (addresses left), Greater / Less / Equal / Different (against
the last step) and Value / Ranged (ask for a value or range; also without Begin, then one full read).
Refresh values reads the values again without dropping any. Right-click an address (as in Xplorer Link)
for Set Value (write it in the running game; also on double-click), Copy Code and Copy Address. The search is kept in
`%APPDATA%\Xplorer64Link\search`. Tested 2026-12-12 on Super Mario 64: the lives were found
with the app's search screen.

What went wrong on the way (and why the code looks as it does):
- **No cheat on, no hook:** with no active code for the game, the menu clears the block and boots the
  game without any hook. At least one cheat must be on (an engine-only hook is still to do).
- **80180000h** was drawn over by the menu after the upload, and the game start jumped into garbage.
- **Code fetched from the cartridge right after a PI write returns the written value:** writing
  800h (ACK) to the port, the next instruction ran as `j 00002000h` and hung the game. All port writes
  now go through the helper in RAM, which waits for the PI before returning to the cartridge.
- Copying that helper below the stack at run time and calling it at once also hung, most likely
  because the CPU fetched it before its write buffer had reached RDRAM. It now arrives with the hook's
  copy at the game start.
- The menu keeps its buffers through a RESET, so TRAMP checks whether POLL is already there.
- One cheat on the cartridge hangs Super Mario 64 even without any of this (checked with a plain start).
- Keystone sometimes assembles every `jal` as a gp-relative PIC call; `assemble()` retries until none is left.

Speed: about **20 KB/s** (64 KB at 80330000h in 3.3 s, byte for byte the same as a slow read of
the same place). HANDLER's entry runs from the cartridge; after saving the registers it copies its
core (about 950 bytes, position independent: every call is a `bal`) to cached RAM below the save
area, writes the D-cache lines back, invalidates the I-cache lines, drains the write buffer with an
uncached load and jumps there. Run from the cartridge it did about 1 KB/s (one PI read per
instruction). The cached view of the cartridge (9F43Exxxh) cannot be used: jumping there hung the
game. The copy uses about 1.1 KB below the game thread's sp, so a thread with a tiny stack could
be hit.

### Not known yet

- How X-Killer's `WG` reads worked on the Xplorer64 at all: no dump has a `G` handler (maybe a beta firmware,
  or never tested).
- Whether the `U` image must be the decoded or the scrambled form (see above; the decoded form is
  what the CPU reads).
- Reading N64 RAM in game: the in-game block (80751000h) has no comms code, only the trainer screens.
  Our own in-game link does it (see "In-game link" above), so far only with at least one cheat on.

### Firmware dumps

The six decoded dumps and five scrambled ones used here come from
[LibreShark/sharkdumps](https://github.com/LibreShark/sharkdumps) under `n64/firmware`. They are
not in this repository (`firmware/` is in `.gitignore`): put them in `apps/xplorer64-link/firmware/`
to follow along
(`xplorer64-*.bin` = decoded, 256 KB; `*.scrambled.bin` = as on the chip), with a layout in
`hexpats/patterns/imhex-xplorer64-rom-pattern.hexpat` (game list at 30000h, 6-byte codes).
