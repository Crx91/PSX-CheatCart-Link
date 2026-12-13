# PSX CheatCart Link: cheat cartridges over USB on Windows 11

PlayStation cheat cartridges such as the **GameShark / Action Replay** (Datel)
and the **Xplorer / Xploder** (FCD / Blaze), and the N64 **Xplorer 64**, connect
to a PC through the parallel port. Modern PCs have no parallel port, and
Windows 11 no longer lets programs access one directly.

This project replaces that link with a small USB board that acts as the
parallel port, plus three Windows programs of our own:

```
Shark Link / Xplorer Link / Xplorer64 Link ──USB──> adapter (LPTUSB firmware) ──DB25──> cartridge
```

| Program | Cartridge | Folder |
|---|---|---|
| **Shark Link** | GameShark / Action Replay Pro 3.x (Datel V3), GameShark 2.0 – 2.4 and the Datel Equalizer | [`apps/shark-link`](apps/shark-link/README.md) |
| **Xplorer Link** | Xplorer / Xploder / X-Terminator, every release 1.x to 4.x | [`apps/xplorer-link`](apps/xplorer-link/README.md) |
| **Xplorer64 Link** | Xplorer 64 / Xploder 64 (N64) | [`apps/xplorer64-link`](apps/xplorer64-link/README.md) |

The original Datel GSPro, GSCC and FCD X-Link 95 also run on the adapter
through a DLL shim; see [Legacy](#legacy-gspro-usb-gscc-and-x-link-95).

## Two adapters

There are two versions of the adapter. Both use the same serial protocol, and
every program finds the adapter by itself.

| | **Pro Micro** (ATmega32u4) | **Waveshare RP2350-Plus** |
|---|---|---|
| Firmware | [`firmware/`](firmware), ID `LPTUSB7` | [`firmware-rp2350/`](firmware-rp2350/README.md), ID `LPTUSB9` |
| GameShark / Action Replay Pro 3.x (V3) | yes | yes (code list download in 2 s) |
| GameShark 2.0 – 2.4, Datel Equalizer (Comms Link) | no | yes |
| Xplorer / Xploder (PSX) | yes | yes |
| Xplorer 64 (N64) | ping only | yes |
| Legacy GSPro / GSCC / X-Link 95 | yes | yes |

**For a new adapter, take the RP2350-Plus**: it does everything. The Pro Micro
remains supported for the V3 GameShark and the PSX Xplorer.

## Downloads

The [releases](https://github.com/TheRealNextria/PSX-CheatCart-Link/releases)
page has everything ready to use:

| File | What |
|---|---|
| `SharkLink.zip` | Shark Link for the GameShark / Action Replay / Equalizer |
| `XplorerLink.zip` | Xplorer Link for the Xplorer / Xploder |
| `Xplorer64Link.zip` | Xplorer64 Link for the Xplorer 64 |
| `LPTUSB_RP2350.uf2` | Firmware for the RP2350-Plus |
| `LPTUSB.hex` | Compiled firmware for the Pro Micro |
| `LPTUSB.ino` | Pro Micro firmware source, for the Arduino IDE |
| `GSPro-USB.zip` | Legacy: Datel GSPro with the USB shim (release v1.1.0) |

The three programs need the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
(Windows x64).

## Contents

| Folder / file | What |
|---|---|
| `firmware/` | Pro Micro firmware: `LPTUSB.hex` and the source `LPTUSB/LPTUSB.ino` (pin table at the top) |
| `firmware-rp2350/` | RP2350-Plus firmware: `LPTUSB_RP2350.uf2`, the source, wiring and details |
| `apps/shark-link/` | Shark Link (C#, .NET 10) |
| `apps/xplorer-link/` | Xplorer Link (C#, .NET 10) |
| `apps/xplorer64-link/` | Xplorer64 Link (C#, .NET 10), with research notes on the Xplorer 64 firmware |
| `legacy/gspro-usb/` | Datel GSPro, patched to use the adapter: `GSPro USB.exe`, `LPTUSB.dll`, `LPTUSB.ini` |
| `legacy/gscc-usb/` | GSCC, patched to use the adapter: `gscc USB.exe`, `GSCCUSB.dll`, `LPTUSB.ini` |
| `legacy/xlink95-usb/` | X-Link 95, patched to use the adapter: `Xlink95 USB.exe`, `XLUSB.dll`, `LPTUSB.ini` |
| `legacy/shim/` | Source of `LPTUSB.dll`, `XLUSB.dll` and `GSCCUSB.dll` |
| `tools/lpttest.ps1` | Test program for the wiring |
| `tools/patch_exe.py` | Patches `GSPro Modded.exe`, `gscc.exe` or `Xlink95.exe` to use the shim |
| `tools/xplorer_fcd_decrypt.py` | Decrypts a Blaze Xplorer `.FCD` ROM image |
| `tools/datel_enc.py`, `tools/datel_lzari.py` | Decrypt / encrypt Datel `.enc` ROM images, unpack their LZARI files |
| `tools/gs3_poc_memread.py`, `tools/gs3_test_memread.ps1` | Build the extended GameShark Pro 3.2 firmware from an original 3.2 ROM, and test it over the adapter |
| `roms/gs-pro3/` | Extended GameShark Pro 3.2 firmware, see [below](#extended-gameshark-pro-32-firmware) |
| `docs/gs-pro3-custom-rom.md` | GameShark Pro 3 research: hardware map, `.enc` and LZARI, the firmware extension |
| `tools/analyse/` | Scripts that extract the addresses in `legacy/shim/gs_sites.h` from GSPro |
| `tests/` | Simulation tests of both firmwares with an emulated cartridge |
| `PROTOCOL.md` | How the cartridges talk over the parallel port, and the firmware commands |

## The adapter

### RP2350-Plus

Wiring, the 3.3 V / 5 V notes and flashing are in
[`firmware-rp2350/README.md`](firmware-rp2350/README.md). In short: every
signal line through a 330 Ω resistor, no level shifter, and to flash hold
**BOOT**, plug in USB and copy `LPTUSB_RP2350.uf2` to the `RP2350` drive.

Plug the adapter into USB **before** switching the console on, and switch the
console off before unplugging the adapter: the RP2350 inputs are only 5 V
tolerant while the board is powered.

### Pro Micro

> **Note:** the Pro Micro was the first attempt at an adapter. We soon moved
> on to the RP2350-Plus, because it is faster and has more options (the Comms
> Link for the GameShark 2.x and the Equalizer, and the Xplorer options for the
> Xplorer 64). The Pro Micro still works for the V3 GameShark and the PSX
> Xplorer.

#### What you need

- Pro Micro **5 V / 16 MHz** (ATmega32u4)
- A **female** DB25 connector (the cartridges have a male connector)
- 14 resistors of **330 Ω** (protection between the 5 V lines)
- A USB cable and some wire

#### Wiring

Every signal line goes through a **330 Ω resistor**. GND is connected directly.

| DB25 pin | Signal | Direction | Pro Micro pin |
|---|---|---|---|
| 2 | D0 | PC → cartridge | 2 |
| 3 | D1 | PC → cartridge | 3 |
| 4 | D2 | PC → cartridge | 4 |
| 5 | D3 | PC → cartridge | 5 |
| 6 | D4 (flag) | PC → cartridge | 6 |
| 7 | D5 | PC → cartridge | 7 (Xplorer only) |
| 8 | D6 | PC → cartridge | 8 (Xplorer only) |
| 9 | D7 | PC → cartridge | 9 (Xplorer only) |
| 10 | ACK | cartridge → PC | 10 |
| 11 | BUSY | cartridge → PC | 16 |
| 12 | PE | cartridge → PC | 14 |
| 13 | SLCT | cartridge → PC | 15 |
| 15 | ERROR (flag) | cartridge → PC | A0 |
| 17 | SELECT IN | PC → cartridge | A1 (Xplorer only) |
| 18–25 | GND | | GND (no resistor) |

For the GameShark only, pins 7, 8, 9 and 17 can be left out. Pins 1, 14 and 16
are never needed.

On the Pro Micro, pins 2–6 are next to each other on one side, and 10, 16, 14,
15 and A0 are next to each other on the other side. Used different pins? Then
change the pin table at the top of `LPTUSB.ino` and recompile.

#### Flashing the firmware

**With the Arduino IDE:** open `firmware/LPTUSB/LPTUSB.ino`, choose
Tools → Board → **Arduino Leonardo**, choose the COM port and click Upload.
If that fails, short RST to GND twice quickly and click Upload right away.

**With avrdude:** the bootloader is only active for 8 seconds after a reset.
Short RST to GND twice quickly (a new COM port briefly appears) and run this
right away, with the correct COM port:

```
avrdude -p atmega32u4 -c avr109 -P COM7 -b 57600 -D -U flash:w:LPTUSB.hex:i
```

### Testing the wiring

Optional, without a cartridge: right-click `tools/lpttest.ps1` →
*Run with PowerShell*.

- Option 1: measure the data pins with a multimeter.
- Option 2: connect pins 10, 11, 12, 13 and 15 to GND one at a time with a
  wire and check that the right value changes.

## Shark Link (GameShark / Action Replay / Equalizer)

**Shark Link** is our own replacement for Datel's GSPro. It talks to the
adapter directly: no patched exe, no DLL shim.

1. Flash the firmware and install the .NET 10 Desktop Runtime.
2. Unzip `SharkLink.zip` and start `SharkLink.exe`.
3. Switch on the PlayStation with the cartridge, stay in the cartridge's main
   menu and click **Connect**. For a GameShark 2.x or an Equalizer, first
   choose it next to Connect. The COM port is found automatically.

What it does:

- **Code list** download and upload: Pro 3.1 / 3.2 (GameShark, Action Replay
  Pro, Pro Action Replay 3, Game Buster) in the main menu; GameShark 2.0 – 2.4
  at power-on or from a running game; Equalizer from a running game. Every
  upload first backs up the list on the cartridge, and reads it back afterwards
  to compare.
- **Code list editor** in the GSPro text format, with **Test now** in a running
  game.
- **ROM dumps** (1.99 to Pro 3.2): open them, edit the list and save a new ROM
  image for a flash programmer.
- **Memory window** and **trainer search** in a running game.
- **Memory cards**: both cards with titles and icons, copy, export / import
  (`.PSX`), delete, format and whole-card `.mcd` images.
- **Dump BIOS** and the BIOS version in Cart Info.
- **Flash ROM**: write a new ROM to a GameShark Pro 3.0 – 3.2 with its own
  upgrade command, optionally keeping the code list.

Tested on hardware with a GameShark Pro 3.2 (code list, memory, trainer search,
memory cards, BIOS dump, Flash ROM), a GameShark 2.2 and a Datel Equalizer.
Not yet tested: Test now, Equalizer upload and the extended firmware commands.
Details, the supported releases and the command-line tool are in
[`apps/shark-link/README.md`](apps/shark-link/README.md).

## Extended GameShark Pro 3.2 firmware

`roms/gs-pro3/gspro32-memread.enc` is the original GameShark Pro 3.2 firmware
with two new cable commands in the **main menu**, so no game has to run:

- **68h, memory read**: BIOS (BFC00000h), cartridge flash chip 1
  (1F000000h), RAM and so on.
- **69h, flash chip 2**: the second flash chip, which shares the address range
  of chip 1 and is switched in with the latch.

Together they dump the whole 384 KB cartridge ROM. Everything else in the
firmware is unchanged.

- Flash it with **Flash ROM** in Shark Link. `gspro32-memread.bin` is the
  same image unencrypted, for a flash programmer or Unirom.
- Tested on a GameShark Pro 3.2: it boots, and the BIOS and both flash chips
  dump with matching checksums. Dumps of the chips are byte-equal to the
  image.
- `tools/gs3_poc_memread.py` builds it from an original 3.2 ROM;
  `tools/gs3_test_memread.ps1 -What bios|rom|chip2` tests it without Shark
  Link.
- The protocol and how it works are in
  [`docs/gs-pro3-custom-rom.md`](docs/gs-pro3-custom-rom.md).

## Xplorer Link (Xplorer / Xploder)

**Xplorer Link** is our own replacement for FCD's X-Link 95. It needs the full
wiring (D0–D7 and pin 17).

1. Flash the firmware and install the .NET 10 Desktop Runtime.
2. Unzip `XplorerLink.zip` and start `XplorerLink.exe`.
3. Switch on the PlayStation with the Xplorer and click **Connect**. The COM
   port is found automatically.

What it does:

- **Cheats**: download the cheat list, edit it and upload it again (every
  release, including the compressed lists of the FX / LIT carts). Before an
  upload the ROM is backed up; afterwards it is read back and compared.
  **Restore ROM** burns a saved backup or chip dump back.
- **Test now**: write a cheat into the running game once. Encrypted codes
  (keys 4–7) are decrypted first.
- **Trainer search**, **watch list** with **Lock Value**, and **Mem Edit**
  (hex view of PS1 memory).
- **Memory Card Manager**: both cards with icons, copy, export / import
  (`.PSX`), format, `.mcd` images, and writing **FreePSXBoot** cards for the
  BIOS of this PS1.
- **Dump BIOS**, and the BIOS version in Info.
- **Grab**: save the screen as PNG or BMP. **Freeze Frame** and **Pause PSX**.

Tested on Windows 11 with an Xplorer 2.008, 2.19 PRO, 4.50 PRO and 4.52 PRO.
Not yet tested on hardware: Restore ROM, Dump BIOS, Grab on 4.x, and card
import, image write and FreePSXBoot. Details, including a bug in the 4.50 PRO
firmware, are in [`apps/xplorer-link/README.md`](apps/xplorer-link/README.md).

## Xplorer64 Link (Xplorer 64, N64)

**Xplorer64 Link** talks to the N64 Xplorer 64 / Xploder 64 in its own menu.
It needs the **RP2350-Plus** adapter (firmware `LPTUSB9`); with the Pro Micro
only the ping works.

1. Flash the RP2350 firmware and install the .NET 10 Desktop Runtime.
2. Unzip `Xplorer64Link.zip` and start `Xplorer64Link.exe`.
3. Switch on the N64 with the Xplorer 64, stay in its menu and click
   **Connect**.

What it does:

- **Code list**: show the cartridge's games and codes (encrypted codes
  decrypted), edit them, export as text and flash the edited ROM back.
- **Dump ROM**: the Xplorer 64's own 256 KB ROM.
- **Dump game**: the game cartridge behind the Xplorer, checked with the
  header checksum (8 MB in about 9.5 minutes).
- **In-game link and memory search** (experimental): an extra piece of code
  is installed at the game start, after which memory can be read and written
  in a running game and searched as in Xplorer Link. At least one cheat must
  be on.

Tested with an Xplorer 64 v1.067e and Super Mario 64. The code list editor
window is not yet tested. Details, the command-line tool and the research
notes are in [`apps/xplorer64-link/README.md`](apps/xplorer64-link/README.md).

## Legacy: GSPro USB, GSCC and X-Link 95

Before Shark Link and Xplorer Link, the original programs were made to work
through a DLL shim. They still work with both adapters.

### GSPro USB

```
GSPro USB.exe ──_inp/_outp──> LPTUSB.dll ──USB──> adapter ──DB25──> cartridge
```

1. Flash the firmware.
2. Copy `legacy/gspro-usb/` (or unzip `GSPro-USB.zip` from release v1.1.0).
3. Connect the cartridge, switch the PlayStation on and start
   `GSPro USB.exe`. Leave the parallel port in GSPro set to **LPT1**.

How it works:

- `tools/patch_exe.py` changes only the name of the import DLL in
  `GSPro Modded.exe`: `MSVCRT.dll` becomes `LPTUSB.dll` (same length).
- `LPTUSB.dll` forwards all C runtime functions to the real `msvcrt.dll`,
  except `_inp` and `_outp`: those go over USB to the adapter.
- Windows 11 refuses to read the BIOS address of LPT1; the DLL returns `0x378`
  there.
- For speed, the DLL recognises the loops in GSPro that exchange bytes, and
  lets the adapter perform the whole handshake (or a whole block) itself.
  See `PROTOCOL.md`.

Settings in `LPTUSB.ini`:

| Setting | Default | Meaning |
|---|---|---|
| `Port` | `auto` | COM port of the adapter, e.g. `COM5`, or `auto` |
| `Fast` | `1` | The adapter does the handshake with the cartridge itself |
| `Block` | `1` | Receive and send in blocks (requires `Fast=1`) |
| `Log` | `0` | `1` = write every port access to `lptusb.log` |

If something does not work, first try `Block=0`, then `Fast=0`.

Measured with a GameShark Pro V3.2 on the Pro Micro:

| Action | Byte by byte | Default (`Fast=1`, `Block=1`) |
|---|---|---|
| Download code list (86 KB) | ~90 s | **~21 s** |
| Upload code list (59 KB) | ~58 s | **~16 s** |
| Video/VRAM grab | | ~270 s |

**Hidden Game Saves tab (memory cards).** GSPro has a *Game Saves* tab for
copying saves between the PS1 memory card and the PC (`.psx` files), but Datel
hid it. To show it, **double-click the invisible button in the bottom-left
corner** of the *System Information* tab:

![Double-click the bottom-left corner of the System Information tab](docs/gamesaves-button.png)

The tab then appears next to the others (once per session). This has not been
tested with the adapter yet, so try it with a memory card that holds nothing
important. Shark Link's Mem Card window does the same and is tested.

### GSCC (Game Software Code Creator)

GSCC 1.10.101 (CMGSCCC, 2001) talks to the GameShark itself with `in`/`out`
instructions and needs the TotalIO driver for that, which no longer loads on
Windows 11. `gscc USB.exe` is the original `gscc.exe` with its `SHELL32.dll`
import renamed to `GSCCUSB.dll`:

```
python tools/patch_exe.py gscc.exe "gscc USB.exe"
```

1. Flash the firmware.
2. Put `gscc USB.exe`, `GSCCUSB.dll` and `LPTUSB.ini` (from `legacy/gscc-usb/`)
   next to the original `gscc.exe` (it needs its `gscc.hlp`).
3. Start `gscc USB.exe`. In File → Configuration set **PSX ROM Type** to
   **GS 3.XX** and **LPT Port** to **378**, and save.

`GSCCUSB.dll` replaces GSCC's own inp/outp helpers, reports TotalIO as running
(so no driver is installed), and lets the adapter do GSCC's byte handshake
(`'X'`), like GSPro USB. Tested on a GameShark Pro 3.2: downloading the code
list (106 KB text, about 90 s). Uploading, the memory functions and the memory
card manager are not yet tested.

### X-Link 95

FCD's X-Link 95 (freeware) for the Xplorer, patched to use the adapter.

1. Flash the firmware.
2. Copy `legacy/xlink95-usb/` to a location of your choice.
3. Switch on the PlayStation with the Xplorer and start `Xlink95 USB.exe`.
   Leave the port at **378**.

`Xlink95 USB.exe` is the original `Xlink95.exe` (release of July 1999) with one
change: its `WINMM.dll` import is renamed to `XLUSB.dll`. To make it yourself
from the original:

```
python tools/patch_exe.py Xlink95.exe "Xlink95 USB.exe"
```

`XLinkWin.doc` is FCD's manual. Xplorer Link does everything X-Link 95 does,
so this is mainly kept for reference.

## Building it yourself

On Linux or WSL:

```
sh firmware/build.sh            # Pro Micro: arduino-cli with core arduino:avr
sh firmware-rp2350/build.sh     # RP2350-Plus: arduino-cli with the Arduino-Pico core (see firmware-rp2350/README.md)
sh legacy/shim/build.sh         # gcc-mingw-w64-i686: LPTUSB.dll, XLUSB.dll and GSCCUSB.dll
g++ -std=c++17 -o /tmp/lptsim tests/sim_firmware.cpp && /tmp/lptsim
g++ -std=c++17 -O1 -o /tmp/sim2350 tests/sim_firmware_rp2350.cpp && /tmp/sim2350
```

The programs (Windows, .NET 10 SDK):

```
dotnet build apps/shark-link/SharkLink.sln -c Release
dotnet build apps/xplorer-link/XplorerLink.sln -c Release
dotnet build apps/xplorer64-link/Xplorer64Link.sln -c Release
```

Recreating `GSPro USB.exe` from an original `GSPro Modded.exe`:

```
python tools/patch_exe.py "GSPro Modded.exe" "legacy/gspro-usb/GSPro USB.exe"
```

## Known limitations

- GameShark 2.x, the Equalizer and the Xplorer 64 need the RP2350-Plus
  adapter; the Pro Micro cannot drive them.
- Shark Link: Test now, the Equalizer upload and the extended firmware
  commands (68h / 69h) are not yet tested on hardware. A flash that goes wrong
  leaves a cartridge that does not start: have a recovery route ready.
- Xplorer Link: Restore ROM, Dump BIOS, Grab on 4.x and some memory card
  functions are not yet tested on hardware.
- Xplorer64 Link: the in-game link is experimental and needs at least one
  cheat on; the code list editor window is not yet tested.
- GSPro USB: memory cards (the hidden Game Saves tab) and cartridge upgrade
  (flashing) are not yet tested. GSCC: only the code list download is tested.

## Rights

GSPro / PSX Utilities is software by Datel. GSCC is software by CMGSCCC.
`MFC42.DLL` and `MSVCRT40.DLL` are by Microsoft. X-Link 95 is software by FCD.
The Xplorer 64 research used X-Killer (Tim Schuerewegen) and the firmware dumps
of [LibreShark/sharkdumps](https://github.com/LibreShark/sharkdumps). The
firmware, Shark Link, Xplorer Link, Xplorer64 Link, the DLL shims, the scripts
and the documentation in this repository are new. The extended GameShark Pro 3.2
firmware in `roms/` is Datel's firmware with a small patch.
