"""
gs3_poc_memread.py - proof of concept: breidt de originele GameShark Pro 3.2
(384 KB) firmware uit met menucommando 68h "geheugen lezen".

Waarom: in het hoofdmenu heeft de cart geen geheugen-leescommando (01h werkt
alleen in een game, en daar worden ROM en kernel-RAM omgeleid). Met 68h kan de
PC vanuit het hoofdmenu BIOS (BFC00000h), cart-flash (1F000000h), RAM, enz.
dumpen.

Wat het script verandert:
  1. ar3.enc (menu, LZARI): sprongtabel van de menu-commando's (800AD004h,
     index 68h-64h = 4) wijst niet meer naar "onbekend commando" maar naar de
     handler in flash. Eén woord; verder blijft het menu gelijk.
  2. Handler in de lege ruimte van chip 1 op offset 1E000h (1F01E000h), vlak
     voor de codelijst (1F01F000h).
     Het menu voert daar code uit, zoals het al doet met 1F00A300h.
     Vanuit flash kan geen `jal` naar 800xxxxxh (ander 256 MB-gebied), dus
     alle aanroepen gaan met `jalr`.
  3. ar3.enc wordt opnieuw ingepakt met datel_lzari.pack(lazy=True): zelfde
     formaat en decoder, maar ~1 KB kleiner dan Datels eigen packer. De
     tabel mag namelijk NIET groeien: direct na het laatste bestand (op een
     4-byte grens, bij 3.2 op 17C48h) staat het .data-segment van de
     bootcode. De boot kopieert flash 230h-1F230h naar RAM 80010000h en leest
     die data op vaste RAM-adressen (80027A18h = pointer naar de tabel).
     De eerste PoC liet de tabel 5 bytes groeien, schoof die data mee en
     startte daardoor niet. Nu blijft alles vanaf 17C48h op zijn plek en
     wordt het vrijgekomen stuk met 00 gevuld.

Protocol 68h (na de normale 'G'/'T'-handshake en het commandobyte 68h):
  PC -> adres32   (cart antwoordt tegelijk met magic 534C4B31h "SLK1")
  PC -> lengte32  (cart antwoordt 0)
  lengte x byte   (PC stuurt 0, cart antwoordt de data)
  som32           (PC stuurt 0, cart antwoordt de som van alle bytes)
32-bit waarden gaan MSB eerst, zoals bij 7Dh. Een cart zonder patch keert na
68h direct terug naar het menu; de PC ziet dan geen magic.

Uitvoer: <uit>.bin (ruw image voor Unirom) en <uit>.enc (voor upgrade 67h).

Gebruik:  python gs3_poc_memread.py <GS Pro 3.2 384KB.bin> <uitvoer-basisnaam>
"""
import struct
import sys
import os

import keystone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import datel_lzari  # noqa: E402
import datel_enc    # noqa: E402

TABLE = 0x4E88                 # bestandstabel in de 3.2 384 KB-image
AR3_BASE = 0x80090000
CMD_TABLE = 0x800AD004         # sprongtabel menu-commando's 64h..7Dh
CMD_DEFAULT = 0x80093124       # handler "onbekend commando"
CMD_EXIT = 0x8009312C          # einde dispatcher (herstelt registers)
XCHG8 = 0x800A45BC             # byte uitwisselen: v0 = ontvangen, a0 = verzenden
XCHG32 = 0x800A46E4            # 32-bit uitwisselen, MSB eerst
HANDLER_OFF = 0x1E000          # vrije ruimte chip 1 (GS 3.2: 17C9Dh..1EFFFh is FF)
HANDLER_ADDR = 0x1F000000 + HANDLER_OFF
CMD = 0x68
MAGIC = 0x534C4B31             # "SLK1"
CMD2 = 0x69                    # flashchip 2 lezen
MAGIC2 = 0x534C4B32            # "SLK2"
HANDLER2_OFF = 0x1E100
HANDLER2_ADDR = 0x1F000000 + HANDLER2_OFF
LATCH_COPY = 0x800B1158        # RAM-kopie van de latch (menu 800AAAE4h/800AAAF4h)
LATCH = 0x1F060030             # bit 1: 1 = chip 1, 0 = chip 2 in 1F000000h-1F03FFFFh

# 69h: zolang chip 2 in het venster staat is chip 1 (met deze handler) weg.
# Daarom kopieert het deel in flash de leeslus naar de stack en roept die aan
# via het ongecachte adres (A0xxxxxxh, dus geen I-cache-probleem). De lus
# zet interrupts uit, schakelt naar chip 2, stuurt de data, zet latch en
# RAM-kopie terug en herstelt SR. De uitwisselfuncties draaien in RAM.
# Adres = offset binnen chip 2, per byte begrensd op 3FFFFh (nooit SRAM of
# registers op 1F040000h).
ASM2 = """
    addiu $sp, $sp, -0x110
    lui   $s4, {x32_hi}
    ori   $s4, $s4, {x32_lo}
    lui   $s3, {x8_hi}
    ori   $s3, $s3, {x8_lo}
    lui   $a0, {magic_hi}
    ori   $a0, $a0, {magic_lo}
    jalr  $s4
    move  $s0, $v0
    move  $a0, $zero
    jalr  $s4
    move  $s1, $v0
    lui   $t0, {r_hi}
    ori   $t0, $t0, {r_lo}
    addiu $t1, $sp, 0x10
    addiu $t2, $zero, {r_words}
copy:
    lw    $t3, 0($t0)
    addiu $t0, $t0, 4
    sw    $t3, 0($t1)
    addiu $t1, $t1, 4
    addiu $t2, $t2, -1
    bne   $t2, $zero, copy
    addiu $t0, $sp, 0x10
    lui   $t1, 0x1fff
    ori   $t1, $t1, 0xffff
    and   $t0, $t0, $t1
    lui   $t1, 0xa000
    or    $t0, $t0, $t1
    jalr  $t0
    move  $a0, $v0
    jalr  $s4
    addiu $sp, $sp, 0x110
    lui   $at, {exit_hi}
    ori   $at, $at, {exit_lo}
    jr    $at
ram:
    addiu $sp, $sp, -0x20
    sw    $ra, 0x1c($sp)
    mfc0  $t0, $12
    nop
    sw    $t0, 0x18($sp)
    addiu $t1, $zero, -2
    and   $t1, $t0, $t1
    mtc0  $t1, $12
    nop
    nop
    lui   $t3, {lc_hi}
    lw    $t4, {lc_lo}($t3)
    nop
    sw    $t4, 0x14($sp)
    addiu $t5, $zero, -3
    and   $t5, $t4, $t5
    sw    $t5, {lc_lo}($t3)
    lui   $t6, {la_hi}
    sb    $t5, {la_lo}($t6)
    nop
    nop
    nop
    nop
    move  $s2, $zero
rloop:
    beq   $s1, $zero, rdone
    lui   $t0, 3
    ori   $t0, $t0, 0xffff
    and   $t0, $s0, $t0
    lui   $t1, 0x1f00
    or    $t0, $t0, $t1
    lbu   $a0, 0($t0)
    nop
    addu  $s2, $s2, $a0
    jalr  $s3
    addiu $s0, $s0, 1
    addiu $s1, $s1, -1
    b     rloop
rdone:
    lw    $t4, 0x14($sp)
    lui   $t3, {lc_hi}
    sw    $t4, {lc_lo}($t3)
    lui   $t6, {la_hi}
    sb    $t4, {la_lo}($t6)
    nop
    nop
    lw    $t0, 0x18($sp)
    nop
    mtc0  $t0, $12
    nop
    move  $v0, $s2
    lw    $ra, 0x1c($sp)
    nop
    addiu $sp, $sp, 0x20
    jr    $ra
rend:
"""

# Keystone vult elk delay slot zelf met een nop, dus geen instructies in
# delay slots schrijven. s0..s4 zijn vrij: de dispatcher bewaart ze en
# herstelt ze bij CMD_EXIT.
ASM = """
    lui   $s4, {x32_hi}
    ori   $s4, $s4, {x32_lo}
    lui   $s3, {x8_hi}
    ori   $s3, $s3, {x8_lo}
    lui   $a0, {magic_hi}
    ori   $a0, $a0, {magic_lo}
    jalr  $s4
    move  $s0, $v0
    move  $a0, $zero
    jalr  $s4
    move  $s1, $v0
    move  $s2, $zero
loop:
    beq   $s1, $zero, done
    lbu   $a0, 0($s0)
    nop
    addu  $s2, $s2, $a0
    jalr  $s3
    addiu $s0, $s0, 1
    addiu $s1, $s1, -1
    b     loop
done:
    move  $a0, $s2
    jalr  $s4
    lui   $at, {exit_hi}
    ori   $at, $at, {exit_lo}
    jr    $at
"""


def assemble():
    def hl(v):
        return {"hi": hex(v >> 16), "lo": hex(v & 0xFFFF)}
    src = ASM.format(
        x32_hi=hl(XCHG32)["hi"], x32_lo=hl(XCHG32)["lo"],
        x8_hi=hl(XCHG8)["hi"], x8_lo=hl(XCHG8)["lo"],
        magic_hi=hl(MAGIC)["hi"], magic_lo=hl(MAGIC)["lo"],
        exit_hi=hl(CMD_EXIT)["hi"], exit_lo=hl(CMD_EXIT)["lo"])
    ks = keystone.Ks(keystone.KS_ARCH_MIPS, keystone.KS_MODE_MIPS32 + keystone.KS_MODE_LITTLE_ENDIAN)
    code, _ = ks.asm(src, HANDLER_ADDR)
    return bytes(code)


def assemble2():
    """69h-handler; de RAM-lus staat erachter en wordt naar de stack gekopieerd"""
    ks = keystone.Ks(keystone.KS_ARCH_MIPS, keystone.KS_MODE_MIPS32 + keystone.KS_MODE_LITTLE_ENDIAN)

    def hi(v):  # lui-deel voor een adres met een signed laag deel
        return hex(((v + 0x8000) >> 16) & 0xFFFF)

    def lo(v):
        x = v & 0xFFFF
        return str(x - 0x10000 if x & 0x8000 else x)

    def src(r_addr, r_words):
        return ASM2.format(
            x32_hi=hex(XCHG32 >> 16), x32_lo=hex(XCHG32 & 0xFFFF),
            x8_hi=hex(XCHG8 >> 16), x8_lo=hex(XCHG8 & 0xFFFF),
            magic_hi=hex(MAGIC2 >> 16), magic_lo=hex(MAGIC2 & 0xFFFF),
            exit_hi=hex(CMD_EXIT >> 16), exit_lo=hex(CMD_EXIT & 0xFFFF),
            r_hi=hex(r_addr >> 16), r_lo=hex(r_addr & 0xFFFF), r_words=r_words,
            lc_hi=hi(LATCH_COPY), lc_lo=lo(LATCH_COPY),
            la_hi=hi(LATCH), la_lo=lo(LATCH))
    # twee keer: eerst om de plek van "ram:" te weten
    probe = src(HANDLER2_ADDR, 1)
    head, _ = ks.asm(probe.split("ram:")[0], HANDLER2_ADDR)
    ram_addr = HANDLER2_ADDR + len(head)
    body, _ = ks.asm(probe.split("ram:")[1].split("rend:")[0], ram_addr)
    words = len(body) // 4
    code, _ = ks.asm(src(ram_addr, words), HANDLER2_ADDR)
    code = bytes(code)
    if len(code) != len(head) + len(body):
        raise SystemExit("interne fout: handler 69h verandert van lengte")
    if code[len(head):] != bytes(body):
        raise SystemExit("interne fout: RAM-lus niet positie-onafhankelijk")
    return code


def read_table(rom):
    """[(naam, volledige entry incl. 16-byte kop)], einde van de tabel"""
    files = []
    o = TABLE
    while True:
        ln = struct.unpack_from(">I", rom, o)[0]
        if ln in (0, 0xFFFFFFFF) or o + ln > len(rom):
            return files, o
        files.append((rom[o + 4:o + 16].split(b"\0")[0], bytes(rom[o:o + ln])))
        o += ln


def build(rom):
    rom = bytearray(rom)
    orig = bytes(rom)
    files, _ = read_table(rom)
    # alleen echte bestanden; wat na het laatste bestand komt is boot-.data
    files = [f for f in files if f[0] and all(0x20 < c < 0x7F for c in f[0])]
    data_off = (TABLE + sum(len(e) for _, e in files) + 3) & ~3
    names = [n for n, _ in files]
    if len(rom) != 0x60000 or b"ar3.enc" not in names:
        raise SystemExit("verwacht een GameShark Pro 3.2 384 KB-image")
    i = names.index(b"ar3.enc")
    ar3 = bytearray(datel_lzari.unpack(files[i][1][16:]))
    if b"GameShark Pro Version 3.2" not in ar3:
        raise SystemExit("ar3.enc is niet het GameShark Pro 3.2-menu")

    # 1. menu patchen en de bestandstabel opnieuw opbouwen
    slot = CMD_TABLE + 4 * (CMD - 0x64) - AR3_BASE
    cur = struct.unpack_from("<I", ar3, slot)[0]
    if cur != CMD_DEFAULT:
        raise SystemExit("commandoslot %02Xh is al in gebruik (%08X)" % (CMD, cur))
    struct.pack_into("<I", ar3, slot, HANDLER_ADDR)
    slot2 = CMD_TABLE + 4 * (CMD2 - 0x64) - AR3_BASE
    cur = struct.unpack_from("<I", ar3, slot2)[0]
    if cur != CMD_DEFAULT:
        raise SystemExit("commandoslot %02Xh is al in gebruik (%08X)" % (CMD2, cur))
    struct.pack_into("<I", ar3, slot2, HANDLER2_ADDR)
    packed = datel_lzari.pack(ar3, lazy=True)
    head = bytearray(files[i][1][:16])
    struct.pack_into(">I", head, 0, 16 + len(packed))
    files[i] = (b"ar3.enc", bytes(head) + packed)
    table = b"".join(entry for _, entry in files)
    new_end = TABLE + len(table)
    if new_end > data_off:
        raise SystemExit("bestandstabel zou de boot-data op %05Xh overschrijven"
                         % data_off)
    rom[TABLE:new_end] = table
    rom[new_end:data_off] = b"\x00" * (data_off - new_end)
    if rom[data_off:] != orig[data_off:] or rom[:TABLE] != orig[:TABLE]:
        raise SystemExit("interne fout: boot of boot-data veranderd")
    print("tabel eindigt op %05Xh, boot-data blijft op %05Xh (%d bytes vrij)"
          % (new_end, data_off, data_off - new_end))

    # 2. handler in vrije flash
    code = assemble()
    if set(rom[HANDLER_OFF:HANDLER_OFF + len(code)]) != {0xFF}:
        raise SystemExit("ruimte op %05Xh is niet leeg" % HANDLER_OFF)
    rom[HANDLER_OFF:HANDLER_OFF + len(code)] = code
    code2 = assemble2()
    if HANDLER_OFF + len(code) > HANDLER2_OFF:
        raise SystemExit("handler 68h loopt in handler 69h")
    if set(rom[HANDLER2_OFF:HANDLER2_OFF + len(code2)]) != {0xFF}:
        raise SystemExit("ruimte op %05Xh is niet leeg" % HANDLER2_OFF)
    rom[HANDLER2_OFF:HANDLER2_OFF + len(code2)] = code2
    print("handler 69h: %d bytes op %08X" % (len(code2), HANDLER2_ADDR))
    return bytes(rom), code


def main():
    if len(sys.argv) != 3:
        print(__doc__)
        sys.exit(1)
    rom, code = build(open(sys.argv[1], "rb").read())
    base = sys.argv[2]
    open(base + ".bin", "wb").write(rom)
    open(base + ".enc", "wb").write(datel_enc.encrypt(rom))
    print("handler: %d bytes op %08X" % (len(code), HANDLER_ADDR))
    print("geschreven: %s.bin en %s.enc" % (base, base))


if __name__ == "__main__":
    main()
