# LPTUSB PCB for the RP2350

There are two variants of the PCB, both use either a Waveshare RP2350-Plus or an official Raspberry Pi Pico 2 as the main MCU.

![RAW PCB with the RP2350-Plus](RP2350%20RAW/Pcb_Photo.jpg)  

| PCB Variant | Xplorer / GS v3 | Comms Link (Equalizer / V2) | Xplorer N64 | Notes |
| --- | --- | --- | --- | --- |
| RAW | Working | Working | Working | Read the powering note! RP2350 A4 stepping compatible only. |
| HC | Working | Not Compatible | Working | Full protection and compatible with all RP2350 stepping rev. Please avoid selecting GameShark 2.x or Equalizer in Shark Link |

- The RAW variant is the original design, with the RP2350 directly connected via 330Ω resistors to the Cheat Device LPT port. It offers full compatibility with older GS models that use Comms Link, but you **MUST** plug the adapter into USB before switching the console on, and switch the console off before unplugging the adapter. (RP2350 GPIOs are 5V-tolerant only while the board is powered [IOVDD on], and the 5V rating is specified only for the A4 stepping. Check the marking on the chip). Connecting USB after the console power-up can burn your RP2350!
- The HC variant protects the RP2350 with two 8-bit TTL bus transceivers: an [MC74HCT245](https://www.tme.eu/it/en/details/mc74hct245adtg/buffers-transceivers-drivers/onsemi/) for the D0–D7 lines and a [74LVC245AD](https://www.tme.eu/it/en/details/74lvc245ad.118/buffers-transceivers-drivers/nexperia/74lvc245ad-118/) for the Cartridge -> RP2350 lines.
GPIO20 goes straight to DB25 pin 17 (SELECT IN) through its 330Ω resistor, but this is harmless because it's always an input line for the cheat devices. This provides a fully protected MCU and true logic-level conversion, but it will not work with the Comms Link (Equalizer / V2) protocol because the DIR pins are hardwired to GND (for 74LVC245) and VBUS (for MC74HCT245) (a future revision of the LPT2USB firmware might add a GPIO output to control the DIR pins).
So do not select GameShark 2.x or Equalizer in Shark Link with the HC board. In that mode the firmware turns GP7 into an output (STB), while the 74LVC245 also drives that line, with no resistor in between.
Both footprints are TSSOP-20.

Both adapters require the 330Ω resistors (smd size 0805) for current limiting, and boards **must** have 0.8mm of thickness to solder the female lpt port like I did in the photo above.

In the respective folders, you will find the Gerber file and the schematic.
