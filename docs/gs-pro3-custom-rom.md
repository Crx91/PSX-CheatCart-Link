# Eigen ROM voor de GameShark Pro 3: hardware-inventaris

Doel: een eigen ROM voor de GS Pro 3 (Datel V3) met Xplorer-achtige functies
(BIOS, ROM en memcards dumpen vanuit het hoofdmenu) plus GameShark-codes.

Stand: 2026-12-08. Geanalyseerd:
`\\Scooby-Doo2\Backup\Created software Project files\Roms\X_ROMS_extracted\gameshark\`
`51_Gameshark_Pro_(USA) v3.2_0512KB 5F004.bin` (512 KB) en de 384 KB-3.2,
het menuprogramma `ar3.enc` daaruit (LZARI, 136320 bytes, laadadres
**80090000h**), `GSPro USB.exe` en `legacy/gspro-usb/psxgs_p.enc`.
Alles hieronder komt uit disassembly en is nog niet op hardware getest.

## Memory map van de cart (Datel V3)

| Adres | Wat | Bron |
|---|---|---|
| 1F000000h–1F03FFFFh | flash, 256 KB per chip; de 512 KB-cart heeft **twee chips**, gekozen met latch bit 1 | flash-routines menu, "Programming 1st/2nd Flash" |
| 1F040000h–1F047FFFh | **SRAM, 32 KB** (variabelen van de cheat-engine en het menu, b.v. 1F040028h = bootvlag) | boot code en menu |
| 1F060000h (lezen) | parallelle poort in: bits 0–3 = nibble van de PC (D0–D3), bit 4 = vlag van de PC (D4) | 800A4424h |
| 1F060008h (schrijven) | parallelle poort uit: bits 0–3 nibble + bit 4 vlag (→ SLCT/PE/ACK/BUSY/ERROR) | 800A4424h |
| 1F060010h | parallel, gebruikt in de exchange-routines (nog uitzoeken) | 800A448Ch |
| 1F060018h (lezen) | bit 0 = **switch** | 1F004D38h / 800AABCCh |
| 1F060028h | bij het booten op 0 gezet (nog uitzoeken) | 1F0001A0h |
| 1F060030h (schrijven) | **latch** (alleen schrijven, kopie in RAM): bit 0 = ?, bit 1 = flashchip/bank, bit 2 = data naar de beveiligingschip, bit 3 = klok naar de beveiligingschip. Boot schrijft 3 | 800AAAF4h, 1F000170h |
| 1F060038h (lezen) | beveiligingschip: bit 0 = data in, bit 1 = handshake | 80093364h–800934FCh |

## Flashchip: SST 28SF-familie (SuperFlash)

Uit `800A24FCh`–`800A2720h` (menu):

- Unprotect: leesreeks 1823h, 1820h, 1822h, 0418h, 041Bh, 0419h, **041Ah**.
  Protect: dezelfde reeks, maar eindigend op **0410h**.
- Sector-erase per 256 bytes: `20h` dan `D0h` op het sectoradres.
- Byte-program: `10h` dan de data.
- Klaar-detectie: toggle-bit DQ6 (bit 40h) tot twee leesacties gelijk zijn.
- Adres & 3FF00h: 256 KB per chip. Interrupts uit (`EnterCriticalSection`).

Unirom 8 kent deze chip ("SST 28SF040 – AR/GS Pro", "Datel AR/GS V3 (SRAM)",
check op carts met twee chips).

## Cheat-engine

Bij het booten (1F000140h) zet de ROM latch = 3 en installeert hij code op
**80000040h** (COP0-debug-breakvector). De engine draait dus via een
hardware-breakpoint, direct uit flash, met SRAM voor zijn status. In-game
commando's: zie PROTOCOL.md (01h/02h/64h, handler 1F0070A0h).

## Upgrade via de kabel (commando 67h)

### PC-kant (`GSPro USB.exe`, 0x4095c5 → 0x40933d)

1. `psxgs_p.enc` (V3, parallel) of `psxgs_c.enc` (ISA Comms Link).
2. Sync, `G`/`T`, byte **67h**. Dan 55h sturen tot de cart 67h antwoordt.
3. `G`/`T`, lengte (32 bit MSB eerst), het bestand **ruw**,
   som = (som + byte) & FFFh, som laag, som hoog.
4. Vlagbyte ("codes behouden"); antwoord 1 = som klopt. Twee keer 0;
   het laatste antwoord 1 = "Upgraded OK".

### Cart-kant (menu, 80092554h / 800925B8h)

1. Handshake (`67h`→`G`, `74h`→`T`), "Upgrade Request Detected".
2. Ontvangt de lengte en de data in RAM op **800E8000h**, controleert de som.
3. "Processing": **ontsleutelen** (800924A8h, zie hieronder).
4. Controleert dat op offset 10h/11h `"So"` staat (van "Licensed by Sony").
5. Controleert de switch/status (80091CA4h).
6. Met de vlag "codes behouden": de huidige codelijst (1F01F000h, 5000h
   bytes) en instellingen (1F03FF00h, 100h bytes) gaan in de buffer.
7. Chip 1 (latch bit 1 = 1): 40000h bytes schrijven en verifiëren; dan chip 2
   (bit 1 = 0) met de rest. "Upgrade Complete. Resetting".

### Versleuteling van het `.enc`

Ontsleutelen = twee stappen, op woorden van 32 bit (little endian):

1. **Beveiligingschip:** de eerste min(n, 1F40h) woorden (32.000 bytes)
   gaan elk als pakket `[01, 02, w>>24, w>>16, w>>8, w, crc16hi, crc16lo]`
   (CRC-16, poly 8005h, init FFFFh) bit-banged naar de chip (latch bits 2/3,
   in 1F060038h). De chip geeft 4 bytes terug: het nieuwe woord.
   Het algoritme zit niet in de ROM, maar is afgeleid uit 8000 bekende paren
   (`psxgs_p.enc` tegen de 3.2 384 KB-dump): **per byte de nibbles omwisselen,
   dan XOR met 9BA26DF3h** (alle 4 × 256 waarden gezien, geen uitzondering).
2. **Software** (800923E8h): voor i = n−1 tot 1: `w[i] ^= w[i−1]`; dan
   voor elke i: `w[i] = (w[i] ^ K[i%16]) − (K[i%16] & FFh)` met de sleutel uit
   het menu (800ACFA4h):

```
ACD27B21 AB543673 AC35D821 458092D4 43672D12 AC427D21 12654634 E2DCE2B1
5654D335 D1235322 A2D87894 45D0CCDE 42D77312 AC236D45 1472332E 8742DC4E
```

**Volledig opgelost:** `tools/datel_enc.py decrypt|encrypt`. Getest:
`psxgs_p.enc` ontsleutelt tot exact de eerste 40000h bytes van
`50_GameShark_Pro_(USA)_v3.2_0384KB` (40000h–4C5FFh op 3 bytes na gelijk,
daarna nullen als opvulling), en terugversleutelen geeft byte voor byte het
originele `.enc`.

Dat betekent: een **eigen ROM kan via de kabel geflasht worden** met GSPro of
Shark Link (commando 67h), zonder Unirom. Voorwaarden: "So" op offset 10h en
een image van maximaal 512 KB. De cart flasht chip 1 met de eerste 40000h
bytes en chip 2 met de rest.

**Let op:** de ontvanger zit in het menu dat in flash staat. Gaat de
flash halverwege mis, of start de nieuwe ROM niet, dan is 67h weg en is
herstel alleen nog mogelijk via Unirom (CD/FreePSXBoot) of een programmer.
Houd die route paraat voordat je eigen images via 67h flasht.

## Gevolgen voor een eigen ROM

- **Ontwikkelen en flashen:** via Unirom (CD of FreePSXBoot) en `nops` op
  COM3, ruw en onversleuteld. Eerst de eigen cart volledig backuppen
  (beide chips).
- **Wat een eigen ROM moet doen:**
  - zelf de flash beheren (SST 28SF-commando's hierboven, bank via de latch);
  - de PC-link (1F060000h/1F060008h) spreken, compatibel met Shark Link
    (dan krijg je ROM-dump, BIOS-dump en memcards uit het hoofdmenu);
  - een cheat-engine met de COP0-breakhook en SRAM op 1F040000h;
  - de switch (1F060018h bit 0) respecteren.
- Flashen kan ook via de kabel (67h, `tools/datel_enc.py encrypt`), zolang er
  een herstelroute is. Of de originele boot/menu-code de beveiligingschip ook
  bij het opstarten controleert, is nog niet bekeken. Een eigen ROM heeft hem
  niet nodig.

## De originele 3.2-firmware uitbreiden (route A)

Alles in de 384 KB-image van de GameShark Pro 3.2 (USA).

### Indeling van chip 1

| Offset | Inhoud |
|---|---|
| 0000h–4E87h | bootcode (ongewijzigd tussen GS 3.2 en AR UK 3.2 op RAM-adressen en branding na; geen checksumveld) |
| 4E88h | bestandstabel: per bestand len32 (big-endian, incl. 16-byte kop) + naam (12 bytes), dan de LZARI-data |
| | `ar3.enc` (menu, 136320 bytes uitgepakt, laadadres 80090000h), `titlepic.bin`, `titlepic.pal`, `tile1.tg~` (eindigt op 17C45h) |
| 17C48h–17C67h | **.data van de bootcode** (eerste woord 80014C58h = RAM-adres van de tabel). Moet op deze plek blijven, zie hieronder |
| 17C68h–1EFFFh | **leeg (FF), ca. 29 KB**: ruimte voor eigen code |
| 1F000h–33FFFh | codelijst (het menu kopieert 1F01F000h..1F034000h naar RAM) |

De boot kopieert flash 230h–1F22Fh naar RAM 80010000h en draait daar.
Bestanden worden op naam gezocht door de tabel af te lopen (80013324h). Het
begin van de tabel komt uit een variabele op vast RAM-adres 80027A18h, dus
uit flash 17C48h: het .data-segment van de bootcode, direct na het laatste
bestand (op een 4-byte grens). De AR UK 3.2 heeft zijn bestanden en .data op
andere plekken, maar ook andere RAM-adressen in de bootcode.

**De tabel mag dus niet groeien.** Dit was de oorzaak dat de eerste poc68
niet opstartte (2026-12-12): het menu werd 5 bytes groter, de .data schoof
mee, de tabelpointer werd B078h en de zoeklus van de boot liep vast. Dat is
bevestigd door de laadroutine van de boot te emuleren (Unicorn):
origineel = alle vier bestanden goed, oude poc68 = hangt in 8001333Ch.
Oplossing: `datel_lzari.pack(..., lazy=True)` maakt het menu ~1 KB kleiner
(zelfde formaat en decoder), het script vult het vrijgekomen stuk met 00 en
laat alles vanaf 17C48h ongemoeid.

### LZARI-packer

`tools/datel_lzari.py` pakt in en uit (Okumura, N = 4096, F = 60, THRESHOLD = 2).
Inpakken van `ar3.enc`, `titlepic.bin`, `titlepic.pal` en `tile1.tg~` geeft
**byte-voor-byte dezelfde data** als in de originele ROM: het is dezelfde
packer als die van Datel. Met `lazy=True` (lazy matching) wordt de uitvoer
kleiner: `ar3.enc` 69146 i.p.v. 70167 bytes. Uitpakken gaat met dezelfde
decoder, ook die in de boot.

### Het menu (ar3, 3.2)

- Teksten: één tabel met pointers op 800AF46Ch (index 0 = "Start Game").
- Hoofdmenu-lus 8009BD84h. Keuze in 800AF3CCh, 5 items, sprongtabel 800AD2E0h:
  0 Start Game (8009C6A0h), 1 Select Cheat Codes (8009E648h), 2 V-Mem,
  3 Explorer (80097CD0h), 4 Options (800A51F8h). Tekenen: 8009B5A8h
  (800A635Ch bouwt de lijst uit tekstpointers, 800A5B7Ch/800A63E4h tekenen
  5 regels op y = 32h, stap 14h). Een 6e item vraagt aanpassingen op meerdere
  plaatsen (aantal 5, grens `slti 4`/`sltiu 5`, een nieuwe sprongtabel en de
  layout: het statusvak begint op y = 99h).
- PC-commando's in het menu: dispatcher 80092C08h, sprongtabel 800AD004h voor
  64h..7Dh. **Vrij:** 68h–6Eh, 70h, 71h, 76h (wijzen naar 80093124h,
  "onbekend"). Einde van een handler: `j 8009312Ch` (herstelt s0..s4, ra).
- Uitwisselfuncties: 800A45BCh (byte), 800A46A8h (16 bit), 800A46E4h (32 bit,
  MSB eerst); a0 = te verzenden, v0 = ontvangen.
- Het menu voert al code uit flash uit (`jalr 1F00A300h`). Vanuit flash kan
  geen `jal` naar 800xxxxxh (ander 256 MB-gebied): gebruik `jalr`.

### Proof of concept: commando 68h "geheugen lezen" in het hoofdmenu

`tools/gs3_poc_memread.py <GS Pro 3.2 384KB.bin> <uitvoer>` maakt
`<uitvoer>.bin` (ruw, voor Unirom) en `<uitvoer>.enc` (voor 67h).

- Menu: alleen de sprongtabel-entry voor 68h (800AD014h) wijzigt, naar 1F01E000h.
- Handler (128 bytes) op 1F01E000h.
- Protocol na `G`/`T` en 68h: PC stuurt adres32 (cart antwoordt magic
  534C4B31h "SLK1"), lengte32 (antwoord 0), dan per byte PC 0 / cart data,
  tot slot som32 van de cart. Zonder patch keert de cart na 68h meteen terug
  en komt er geen magic.
- Gecontroleerd zonder hardware: boot, codelijst en chip-2-deel ongewijzigd;
  overige bestanden byte-gelijk; uitgepakt menu verschilt alleen op 800AD014h;
  `.enc` ontsleutelt terug naar de `.bin` ("So" op 10h aanwezig); de handler
  in Unicorn met nagebootste uitwisselfuncties geeft magic, de juiste data en
  de juiste som en keert terug naar 8009312Ch.
  Sinds 2026-12-12 ook: de laadroutine van de boot zelf (zoeken + uitpakken)
  in Unicorn vindt alle vier bestanden; het menu verschilt alleen op 800AD014h;
  alles vanaf 17C48h is gelijk aan het origineel, op de handler na.
- Hardware: de eerste poc68 (met groeiende tabel) startte niet, zie
  "Indeling van chip 1". De gecorrigeerde versie is nog niet op hardware
  getest. Flashen via Shark Link (67h) bleek betrouwbaarder dan Unirom;
  controleer na het flashen met een Unirom-dump.
- Testen: `tools/gs3_test_memread.ps1` (los van Shark Link, LPTUSB-adapter,
  standaard COM6, adapter staat nu vaak op COM9). Cart in het hoofdmenu, dan b.v. `-What bios` (BFC00000h,
  512 KB), `rom` (chip 1), `sram` of `ram`, of `-Address`/`-Length`. Het
  controleert 65h/66h, de magic, de som, en of het menu daarna weer antwoordt.
  `-Simulate` (en `-SimUnpatched`) draait tegen een nagebootste adapter en cart.

### Commando 69h: flashchip 2 lezen (2026-12-12)

Chip 2 heeft geen eigen adres: hij komt in hetzelfde venster 1F000000h–1F03FFFFh
als latch bit 1 = 0 (bit 1 = 1 is chip 1). Het menu doet dat zelf al
(800AAB6Ch, a0 = 0 → chip 2) voor de in-game-code op 1F00A300h, met de
RAM-kopie van de latch op 800B1158h (begint als 3).

- Handler op 1F01E100h (392 bytes), sprongtabel-entry 69h (800AD018h).
- Omdat chip 1 (met de handler) onzichtbaar is zolang chip 2 in het venster
  staat, kopieert de handler zijn leeslus (228 bytes) naar de stack en roept
  die aan via het ongecachte adres (A0xxxxxxh). De lus zet interrupts uit
  (SR IEc), zet bit 1 in kopie en latch op 0 (bits 0, 2, 3 blijven), stuurt de
  data via de uitwisselfuncties in RAM, en zet daarna latch, kopie en SR terug.
- Protocol, zelfde vorm als 68h: offset32 binnen chip 2 (cart antwoordt magic
  534C4B32h "SLK2"), lengte32 (antwoord 0), data, som32. Per byte wordt de
  offset begrensd op 3FFFFh, zodat nooit SRAM/registers op 1F040000h worden
  gelezen.
- Een cart met alleen 68h (tussenversie) behandelt 69h als onbekend en keert terug
  naar het menu: geen magic.
- Gecontroleerd in Unicorn met echte bankwisseling: data, som en wrap op
  3FFFFh goed; geen code uit flash uitgevoerd terwijl chip 2 actief was;
  interrupts uit tijdens de overdracht; latch, kopie, SR, stack en s5–s8
  hersteld; bootloader vindt alle bestanden.
- **Op hardware getest (2026-12-12)**, `roms/gs-pro3/gspro32-memread.enc` geflasht via Shark Link: 69h leest
  128 KB in 3,1 s, de som klopt en de dump is gelijk aan het chip-2-deel van het image
  (0 verschillen). 68h werkt op dezelfde firmware ook.
- Image: `gs3_poc_memread.py` bouwt nu 68h + 69h. De werkende versie staat als
  `roms/gs-pro3/gspro32-memread.bin` en `.enc`. Testen:
  `gs3_test_memread.ps1 -What chip2` (128 KB vanaf offset 0).

### Geen kabel na 67h tot uit/aan (2026-12-12, opgelost in Shark Link)

Symptoom (Shark Link): na een flash met 67h draait het hoofdmenu, maar de cart
antwoordt niet op 'G'/'T' tot de PS1 uit en aan is gezet. Na 7Ch gebeurt dat niet.
67h, 7Ch en de boot zijn origineel, dus dit is Datel-gedrag.

- 67h en 7Ch herstarten allebei met 1F040028h = 1 en een sprong naar BFC00000h.
  De boot (80013D38h) slaat bij die vlag de handshake met de beveiligingschip
  (80013B3Ch) over, en de SRAM blijft bewaard.
- Kabeldetectie in SRAM: de poll (800A461Ch) geeft 3 bij nibble 3 met strobe →
  dispatcher (zet 1F040130h = 1, 1F040128h = 0). De poll blokkeert de kabel
  (1F040128h = 1, daarna altijd 0) bij een andere nibble dan 3 of de
  momentopname in 1F04012Ch, zolang 1F040130h nog 0 is. Het hoofdmenu heft de
  blokkade op bij padcode 1040h (8009BD9Ch).
- Kandidaten: A = blokkade in SRAM blijft staan; B = beveiligingschip blijft na
  het ontsleutelen door 67h in een andere toestand, omdat de boot de handshake
  overslaat. Test: na 67h in het menu padcode 1040h indrukken en dan opnieuw
  verbinden. Werkt dat, dan is het A.
- Uitkomst: het trad niet altijd op, dus het is timing en niet de chip (B).
  Shark Link zet na "upgraded OK" de datalijnen in rust en stuurt 15 s niets,
  pas daarna Synchronize. Drie flashes achter elkaar kwamen daarna goed terug.
  Een firmwarefix in 67h is niet nodig. Niet uitgezocht: hoe 1F040130h na de
  herstart 0 kan zijn (vermoedelijk de SRAM-bank via latch bit 0).

## Nog open

1. Latch bit 0, 1F060010h en 1F060028h.
2. Hoe de 512 KB-dump is opgebouwd (2 × 256 KB) en wat er in chip 2 staat
   (codelijst op 5F000h = 1F000h in chip 2?).
3. Op hardware bevestigen: chip-ID en grootte (Unirom, statusmenu), een
   volledige backup met nops.
4. Keuze: Unirom+Caetla aanpassen, hybride (eigen menu in chip 2, originele
   GS-firmware in chip 1), of een eigen ROM (PSn00bSDK).
