# Xplorer Link

A modern Windows replacement for FCD's X-Link 95, for the Xplorer / Xploder
PlayStation cheat cartridge. It talks to the cartridge through the LPTUSB
adapter: the Pro Micro ([`../../firmware`](../../firmware), `LPTUSB7`) or the
RP2350-Plus ([`../../firmware-rp2350`](../../firmware-rp2350/README.md),
`LPTUSB9`); both work. It needs no patched exe, no DLL shim and no registry
settings.

Status: tested on hardware with Xplorer firmware 2.008, 2.19 PRO, 4.50 PRO
(England) and 4.52 PRO. Works with both adapters.

## Which cartridges

Checked against 45 ROM dumps (Xplorer / Xploder / X-Terminator):

| Release | Cheat list | Download | Upload |
|---|---|---|---|
| 1.09x, 1.97 (V1) | 1F023000h (1.091: 1F01F000h) | yes | yes |
| 2.00x (V2) | 1F025000h | yes | yes (256 KB burn, tested on 2.008) |
| 2.1x, 2.2x (PRO) | 1F02B000h | yes | yes |
| 3.x, 4.x (FX, LIT, petitPRO, DX) | compressed (LZW) | yes | yes (384 KB burn, tested on 4.50 PRO) |

The app finds the information block ("(C) 1997… FCD … release …") and follows
its pointer to the list, so no addresses per release are needed. Names may use
the firmware's word codes 01h..07h ("Infinite", "Unlimited", " Lives",
"Player", " Energy", " Time", "Money"); they are shown as words, and an upload
uses them again when the cartridge's own list did. An unchanged list uploads
byte for byte the same.

## Features

| Feature | Commands | State |
|---|---|---|
| Connect, cartridge info, PS1 BIOS version | 5702h, 5747h | done, tested |
| Menu or game state; Freeze / unfreeze; Freeze Frame | 5757h, 574Ch / 5752h | done |
| Download the cheat list (X-Link `@Parse FCD` text file) | 5747h | done, tested |
| Cheat list editor (`%APPDATA%\XplorerLink\cheats.txt`) | – | done |
| [Upload a cheat list](#upload-and-restore-rom) | 5755h | done, tested (2.008, 4.50 PRO); test with care |
| [Restore ROM](#upload-and-restore-rom) | 5755h | done; not yet tested on hardware |
| Back up the cheat ROM (1F000000h, 512 KB) | 5747h | done |
| Mem Edit: read memory (addresses checked against the PS1 memory map, optional auto refresh with changed bytes marked); write by double-clicking a byte or Set Value in the search list | 5747h, 5753h | done |
| Trainer search (state in `%APPDATA%\XplorerLink\search.bin`, can be resumed) | 5754h | done |
| Watch list (`%APPDATA%\XplorerLink\watch.txt`) with Lock Value (rewritten 5 times a second) | 5754h, 5753h | done |
| Test now in Edit Cheats (keys 4-7 decrypted, 8/16/32-bit writes, 7x/9x conditions) | 5753h, 5754h | done |
| [Grab](#grab) the screen (PNG / BMP) | 5750h; 5713h, 5714h | done; tested on 2.008 and 2.19 PRO, not on 4.x |
| [Memory Card Manager](#memory-cards-and-freepsxboot), FreePSXBoot | 5707h, 570Bh, 570Dh, 570Eh | list, export, copy, format tested; import, image write, FreePSXBoot not yet |
| [Dump BIOS](#bios) (512 KB) | 5747h | done; not yet tested on hardware |

## Upload and Restore ROM

The cartridge burns the list itself. Every upload first backs up the ROM
(`rom_before_upload_*.bin`), and reads it back afterwards to compare.

- **256 KB chip (1.x / 2.00x):** 256 KB to 80040000h, as the DOS X-Link does.
  With a larger image the cartridge answers "FF" and shows a purple screen;
  with 256 KB it answers "OF" and shows a green screen (tested on 2.008).
- **FX cartridges (3.x / 4.x PRO, AT29C040A):** the chip is 512 KB, of which
  the PS1 sees 384 KB. Xplorer Link burns 384 KB to 80080000h, so the hidden top
  128 KB stays as it is. That part holds "VMSF" + 4 zero bytes at 7FFF8h;
  without them a 4.50 PRO loads its list slowly and shows "0% used" (found with
  a programmer). A 512 KB burn, as X-Link 95 does, overwrites that marker.
  Tested on a 4.50 PRO: "OF", ROM checked, list loads fast with the right
  percentage.

**Restore ROM** burns a saved 512 KB ROM backup or a chip dump (256 KB, filled
up as a mirror; 384 KB, filled up with FFh) byte for byte, with the same steps
as an upload. It refuses a file without an Xplorer information block or for
another flash size, and warns when the release differs.

### Compressed lists (3.x / 4.x)

Header with the compressed and the decoded size (32 bit LE each), then 14-bit
LZW codes, MSB first; the dictionary holds codes 256..3FFEh and is not reset,
3FFFh ends the stream, then the last byte is filled with 0 bits and one 00 byte
follows. The decoded data is the list plus 4 FF bytes, and in many of FCD's
lists one byte more (00h, once FFh) that the header's decoded size does not
count. The 4.50 PRO firmware writes that byte itself when a cheat is added on
the console, so Xplorer Link always writes it too (the cartridge's own value,
else 00h). Lists that already have it are rebuilt byte for byte the same as
FCD's; for the others only the header and the stream end change.

Lists written by PS1 Cheat Rom Editor have no end code and keep FCD's old
header sizes (seen on a 4.50 PRO: header 37821 bytes, stream 37841). The
stream is read up to the end code or up to erased flash, a stale decoded size
is accepted when erased flash follows, and an upload writes correct sizes and
the end code again.

### 4.50 PRO firmware bug (England, 25-10-1999)

When a cheat is saved on the console, the firmware rewrites the compressed list
from the second 256-byte flash page on, but never the first page (header and
first bytes of the stream, 40400h-404FFh). A change that reaches those first
bytes breaks the list: a new game (the firmware puts it at the top) or a cheat
in one of the first games leaves the old first page in front of the new stream,
and the menu then shows only the first few games. Found with chip dumps; it
happens with FCD's original list too, without Xplorer Link. Cheats added
further down the list are saved correctly, and lists uploaded with Xplorer Link
are written whole. 4.52 PRO (05-11-1999) rewrites the first page with a new
header; there, cheats added on the console and with Xplorer Link keep working
(tested). The stale header sizes seen in some lists are probably left by this
firmware: it never rewrites the header.

## Grab

The Grab button picks the method by release. The last grab is kept in
`%APPDATA%\XplorerLink\grabs`.

- **Firmware 1.x - 3.x (5750h)**, the DOS X-Link 1.091 screen grab: in the
  Xplorer menu the cartridge encodes the screen as a PCX file and sends it as
  packets `FFh EEh 'W' Len32 Data[Len]`, ended by `FFh EEh 'C' x`. Freeze the
  game on the wanted frame, press RESET, then grab from the menu (the picture
  stays in the video memory). Works on 2.19 PRO: the whole video memory
  (1024 x 512, 24-bit PCX, about 1.5 minutes). Also answers on 2.008 (about 3
  minutes), but its menu draws over the frozen picture at the top left. The
  window shows the screen area (320 x 240 by default, or the lower buffer)
  unless "Whole video memory" is chosen.
- **Firmware 4.x (5713h, 5714h)**: the whole video memory in 32 x 32 tiles, as
  X-Link 95 does it (5714h set to 0 around it, game frozen); view as 15 or 24
  bit (FMV). These are "new" commands (psx-spx: in v4.52, not in v2.005): 2.008
  does not answer 5714h, 2.19 PRO answers it but sends no data for 5713h. Not
  yet tried on a 4.x cartridge.

## Memory cards and FreePSXBoot

**Mem Card** (the Memory Card Manager of the DOS X-Link 1.09; Xplorer menu
only) shows both cards side by side, read as soon as the window opens, with
each save's icon. Saves and backups are kept in `%APPDATA%\XplorerLink\saves`.

- **Export** a save as a DOS X-Link `.PSX` file (36h-byte header: file name at
  0, title at 15h, then the save; byte for byte what the DOS X-Link makes).
- **Import** a `.PSX` save (free blocks only; data first, directory frames
  last, everything read back and compared) and **copy** a save to the other
  card.
- **Format** a card as the PS1 BIOS does ("MC" header, 15 free directory
  frames, empty broken-frame list, copy of the header in frame 63); the DOS
  X-Link only marks the 15 entries as deleted.
- **Save / write a whole card** as a 128 KB `.mcd` image. Before a write the
  card is read and kept as `backup_slotN_*.mcd`; only the frames that differ
  are written, the "MC" header last, then everything is read back and compared.
- **FreePSXBoot...** (per card) reads the PS1 BIOS once and takes its CRC-32,
  then a dialog picks the image from the FreePSXBoot folder (names
  `...-YYYYMMDD-bios-VER-DATE-REGION-CRC32-slotN.mcd`): the BIOS (this PS1's,
  or another one) and the slot the card will boot from. The newest build is
  written. A FreePSXBoot card is recognised by its directory entry and shown
  with the BIOS and slot it boots from.

Commands: 5707h (before the first card command), 570Bh Slot8 (0 = card
present), 570Dh Port8 Sector16 (read 80h bytes, no checksum; port 00h = slot 1,
10h = slot 2), 570Eh Port8 Sector16 Data[80h] (write, no reply). A new save
takes the first free blocks (directory byte A0h-A3h): 51h / 52h / 53h for
first / middle / last block, size and name in the first, next block at 8, XOR
of bytes 0-7Eh at 7Fh, as the DOS X-Link writes them.

## BIOS

**Info** shows the PS1 BIOS (BCD date at BFC00100h, "System ROM Version x.y
mm/dd/yy R" text near BFC7FF32h; tested on 3.0 E). **Dump BIOS** reads
BFC00000h-BFC7FFFFh (each block checked with the cartridge's 16-bit checksum),
shows the CRC-32 and whether the FreePSXBoot folder knows it, and saves it as
`ps1_bios_<version><region>_<crc32>.bin` (own use only).

## Projects

- `src/XplorerLink.Core`: the protocol.
  - `LptUsbLink` is the serial link to the adapter (`x`/`y`/`t`/`W` commands,
    and the `o` options that Xplorer64 Link uses).
  - `XplorerClient` holds the Xplorer commands.
- `src/XplorerLink.App`: the WinForms app (`XplorerLink.exe`).
- `src/XplorerLink.Cli`: the command-line tool (`xplorer.exe`), used for testing:

```
xplorer [--port COM6] info
xplorer [--port COM6] state
xplorer [--port COM6] read  <addr> <len> [file]
xplorer [--port COM6] turbo <addr> <len> [file]
xplorer [--port COM6] write <addr> <hex bytes>
xplorer [--port COM6] backup <file>
xplorer [--port COM6] cheats <file.txt>
xplorer parse <rom.bin> <file.txt>
xplorer check <in.txt> <out.txt>
xplorer image <rom.bin> <list.txt> <out.bin>   # the image an upload would burn
```

Addresses and lengths are decimal, or hex with a `0x` prefix or `h` suffix.

## Build

Requires the .NET 10 SDK.

```
dotnet build -c Release
```

## Notes

- Close X-Link 95 first. Only one program can open the adapter's COM port.
- Cancel stops between two commands (reads go in parts of 16 KB), so the
  cartridge and the game always continue and the app stays connected.
- After an error the app disconnects. Connect again to put the cartridge
  handshake back in step.
- Running it needs the .NET 10 Desktop Runtime; building it needs the .NET 10
  SDK.
- The protocol is described in [`../../PROTOCOL.md`](../../PROTOCOL.md)
  ("Xplorer protocol") and on the psx-spx "Cheat Devices" page.
