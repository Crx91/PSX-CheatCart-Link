"""Assembles the N64 code that Xplorer64 Link uploads with the cartridge's 'X' command and writes
it as C# byte arrays to src/Xplorer64Link.Core/N64Stubs.g.cs.

Needs keystone-engine (pip install keystone-engine); capstone, if installed, prints a listing.
Run: python stubs/build_stubs.py

The code runs from uncached RAM (A0xxxxxx), called by the firmware with jalr and with interrupts
off; it returns with jr ra and the menu carries on. It talks to the port register itself (the
handshake of the firmware's send routine, 80012698h in v1.067e, see send_byte), so it does not
depend on the firmware version.
"""
import os
import re
import sys

from keystone import KS_ARCH_MIPS, KS_MODE_BIG_ENDIAN, KS_MODE_MIPS32, Ks

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "src", "Xplorer64Link.Core", "N64Stubs.g.cs")

LOAD_ADDRESS = 0xA0180000

# Port helpers. t8 = port register address (B0300000h), t9 = PI status (A4600010h).
# pi_read: wait until the PI is idle, then load the port into v0.
COMMON = """
pi_read:
    lw    t0, 0(t9)
    andi  t0, t0, 3
    bnez  t0, pi_read
    nop
    jr    ra
    lw    v0, 0(t8)

# pi_read_at: v0 = word at address a0 (any PI address, e.g. cartridge ROM)
pi_read_at:
    lw    t0, 0(t9)
    andi  t0, t0, 3
    bnez  t0, pi_read_at
    nop
    jr    ra
    lw    v0, 0(a0)

# put: writes a1 (bits 8-11) to the port, in both halfwords, then waits a little so the lines
# settle. Uses t0, t3.
put:
    sll   t3, a1, 16
    or    a1, a1, t3
put_wait:
    lw    t0, 0(t9)
    andi  t0, t0, 3
    bnez  t0, put_wait
    nop
    sw    a1, 0(t8)
    li    t3, PUT_DELAY
put_delay:
    addiu t3, t3, -1
    bnez  t3, put_delay
    nop
    jr    ra
    nop

# send_byte: a0 = byte. Three 3-bit pieces in bits 8-10, handshake on bit 11 (800h), start
# marker 400h with the first piece; the PC's strobe is bit 10 (400h) of what we read. Same
# sequence as the firmware's routine, but each piece's data bits are put on the lines first,
# with the old handshake level, and the handshake bit follows in a second write: the adapter
# samples the data right after the handshake edge, and with both in one write it sometimes read
# a bit that had not settled yet (seen on bit 3 of firmware-sent bytes).
send_byte:
    move  t7, ra
    move  t6, a0
    jal   put
    move  a1, zero
sb_wait0:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    bnez  v0, sb_wait0
    nop
    # piece 1: bits 7-6 + start marker; handshake 0 -> 1
    srl   t1, t6, 6
    andi  t1, t1, 3
    ori   t1, t1, 4
    sll   t1, t1, 8
    jal   put          #DF
    move  a1, t1       #DF
    jal   put
    ori   a1, t1, 0x800
sb_wait1:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    beqz  v0, sb_wait1
    nop
    # piece 2: bits 5-3; handshake 1 -> 0
    srl   t1, t6, 3
    andi  t1, t1, 7
    sll   t1, t1, 8
    jal   put          #DF
    ori   a1, t1, 0x800  #DF
    jal   put
    move  a1, t1
sb_wait2:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    bnez  v0, sb_wait2
    nop
    # piece 3: bits 2-0; handshake 0 -> 1
    andi  t1, t6, 7
    sll   t1, t1, 8
    jal   put          #DF
    move  a1, t1       #DF
    jal   put
    ori   a1, t1, 0x800
sb_wait3:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    beqz  v0, sb_wait3
    nop
    # end: 100h (handshake 0), wait for the strobe to drop
    jal   put
    li    a1, 0x100
sb_wait4:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    bnez  v0, sb_wait4
    nop
    jr    t7
    nop

# recv_byte: v0 = byte from the PC, the firmware's receive (800125F4h in v1.067e): wait for the
# strobe (400h), read D0-D7, acknowledge with 800h, wait for the strobe to drop, clear.
recv_byte:
    move  t7, ra
rb_wait1:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    beqz  v0, rb_wait1
    nop
    jal   pi_read
    nop
    andi  t6, v0, 0xFF
    jal   put
    li    a1, 0x800
rb_wait2:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    bnez  v0, rb_wait2
    nop
    jal   put
    move  a1, zero
    jr    t7
    move  v0, t6

# recv_word: v0 = four bytes from the PC, high byte first
recv_word:
    move  t5, ra
    jal   recv_byte
    nop
    sll   t4, v0, 24
    jal   recv_byte
    nop
    sll   v0, v0, 16
    or    t4, t4, v0
    jal   recv_byte
    nop
    sll   v0, v0, 8
    or    t4, t4, v0
    jal   recv_byte
    nop
    jr    t5
    or    v0, t4, v0

# send_word: a0 = word, sent high byte first
send_word:
    move  t5, ra
    move  t4, a0
    jal   send_byte
    srl   a0, t4, 24
    srl   a0, t4, 16
    jal   send_byte
    andi  a0, a0, 0xFF
    srl   a0, t4, 8
    jal   send_byte
    andi  a0, a0, 0xFF
    jal   send_byte
    andi  a0, t4, 0xFF
    jr    t5
    nop
"""

# Test: "HI", the word at 80000400h (start of the menu code), the word at B0400000h (cartridge
# ROM), then back to the menu.
TEST = """
start:
    addiu sp, sp, -24
    sw    ra, 16(sp)
    lui   t8, 0xB030
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    jal   send_byte
    li    a0, 0x48
    jal   send_byte
    li    a0, 0x49
    lui   a0, 0x8000
    jal   send_word
    lw    a0, 0x400(a0)
    jal   pi_read_at
    lui   a0, 0xB040
    jal   send_word
    move  a0, v0
    lw    ra, 16(sp)
    jr    ra
    addiu sp, sp, 24
""" + COMMON


# Reader: runs from the cache (see start), answers "RD", then takes commands from the PC until 'Q':
#   'G' addr32 len32  sends len bytes from addr (both multiples of 4; any address the CPU can
#                     read with lw: RDRAM, or cartridge space such as the Xplorer ROM at
#                     B0400000h), then the 16-bit sum of those bytes, high byte first
#   'Q'               answers 'Q' and returns to the menu
#   anything else     answers '?'
READER = """
start:
    # The code arrives uncached at A0180000h, where every instruction fetch goes to RDRAM; run it
    # from the cached view 80180000h instead (several times faster). The firmware flushes no
    # caches, so first invalidate the lines over the code: I-cache (stale code from an earlier
    # upload) and D-cache (a dirty line written back later would overwrite the code). Both line
    # sizes are 16 or 32 bytes; step 16 over 2 KB.
    lui   t0, 0x8018
    li    t1, 128
inval:
    cache 0x10, 0(t0)
    cache 0x11, 0(t0)
    addiu t1, t1, -1
    bnez  t1, inval
    addiu t0, t0, 16
    # jump to "cached" through 8018xxxx: bal gives our own address (keystone leaves la empty);
    # ra is the firmware's return address, kept in t2 meanwhile
    move  t2, ra
    bal   here
    nop
here:
    lui   t1, 0x2000
    subu  t0, ra, t1
    addiu t0, t0, 20
    jr    t0
    nop
cached:
    move  ra, t2
    addiu sp, sp, -32
    sw    ra, 16(sp)
    sw    s0, 20(sp)
    sw    s1, 24(sp)
    sw    s2, 28(sp)
    lui   t8, 0xB030
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    jal   send_byte
    li    a0, 0x52
    jal   send_byte
    li    a0, 0x44
loop:
    jal   recv_byte
    nop
    li    t0, 0x47
    beq   v0, t0, cmd_g
    nop
    li    t0, 0x51
    beq   v0, t0, cmd_q
    nop
    jal   send_byte
    li    a0, 0x3F
    b     loop
    nop
cmd_g:
    jal   recv_word
    nop
    move  s0, v0
    jal   recv_word
    nop
    move  s1, v0
    move  s2, zero
g_loop:
    beqz  s1, g_done
    nop
    jal   pi_read_at
    move  a0, s0
    srl   t1, v0, 24
    addu  s2, s2, t1
    srl   t1, v0, 16
    andi  t1, t1, 0xFF
    addu  s2, s2, t1
    srl   t1, v0, 8
    andi  t1, t1, 0xFF
    addu  s2, s2, t1
    andi  t1, v0, 0xFF
    addu  s2, s2, t1
    jal   send_word
    move  a0, v0
    addiu s0, s0, 4
    b     g_loop
    addiu s1, s1, -4
g_done:
    srl   a0, s2, 8
    jal   send_byte
    andi  a0, a0, 0xFF
    jal   send_byte
    andi  a0, s2, 0xFF
    b     loop
    nop
cmd_q:
    jal   send_byte
    li    a0, 0x51
    lw    ra, 16(sp)
    lw    s0, 20(sp)
    lw    s1, 24(sp)
    lw    s2, 28(sp)
    jr    ra
    addiu sp, sp, 32
""" + COMMON

# Game-mode probe: where is the port register while the cartridge is in game mode (after a read of
# B02F0000h, as the firmware does before it boots a game; a read of BF200000h switches back)?
#   1. menu mode: reads the port (B0300000h) as a reference;
#   2. game mode: reads BF300000h, B0300000h, BF400000h, B0400000h, B0000000h; back to menu mode and
#      reads B0400000h again;
#   3. menu mode: sends "GM" and those 7 words;
#   4. game mode: sends 'g' through BF300000h, every wait with a time limit (~1-3 s); back to menu
#      mode and sends 'Y' if that went through, else 'N'; returns to the menu.
# Writes only to the port; no flash commands (those need AAh/55h at fixed addresses).
PROBE = """
start:
    addiu sp, sp, -48
    sw    ra, 16(sp)
    sw    s0, 20(sp)
    sw    s1, 24(sp)
    sw    s2, 28(sp)
    sw    s3, 32(sp)
    sw    s4, 36(sp)
    sw    s5, 40(sp)
    sw    s6, 44(sp)
    lui   t8, 0xB030
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    jal   pi_read
    nop
    move  s0, v0
    jal   pi_read_at
    lui   a0, 0xB02F
    jal   pi_read_at
    lui   a0, 0xBF30
    move  s1, v0
    jal   pi_read_at
    lui   a0, 0xB030
    move  s2, v0
    jal   pi_read_at
    lui   a0, 0xBF40
    move  s3, v0
    jal   pi_read_at
    lui   a0, 0xB040
    move  s4, v0
    jal   pi_read_at
    lui   a0, 0xB000
    move  s5, v0
    jal   pi_read_at
    lui   a0, 0xBF20
    jal   pi_read_at
    lui   a0, 0xB040
    move  s6, v0
    jal   send_byte
    li    a0, 0x47
    jal   send_byte
    li    a0, 0x4D
    jal   send_word
    move  a0, s0
    jal   send_word
    move  a0, s1
    jal   send_word
    move  a0, s2
    jal   send_word
    move  a0, s3
    jal   send_word
    move  a0, s4
    jal   send_word
    move  a0, s5
    jal   send_word
    move  a0, s6
    jal   pi_read_at
    lui   a0, 0xB02F
    lui   t8, 0xBF30
    jal   gsend_byte
    li    a0, 0x67
    move  s0, v1
    lui   t8, 0xB030
    jal   pi_read_at
    lui   a0, 0xBF20
    li    a0, 0x4E
    beqz  s0, report
    nop
    li    a0, 0x59
report:
    jal   send_byte
    nop
    lw    ra, 16(sp)
    lw    s0, 20(sp)
    lw    s1, 24(sp)
    lw    s2, 28(sp)
    lw    s3, 32(sp)
    lw    s4, 36(sp)
    lw    s5, 40(sp)
    lw    s6, 44(sp)
    jr    ra
    addiu sp, sp, 48

# wait_strobe: waits until (port & 400h) == a2, at most 80000h tries. v1 = 1 if seen, 0 on time-out.
wait_strobe:
    move  t4, ra
    lui   t2, 0x0008
ws_loop:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    beq   v0, a2, ws_ok
    nop
    addiu t2, t2, -1
    bnez  t2, ws_loop
    nop
    jr    t4
    move  v1, zero
ws_ok:
    jr    t4
    li    v1, 1

# gsend_byte: send_byte with time limits; v1 = 1 when the whole byte went through
gsend_byte:
    move  s6, ra
    move  t6, a0
    jal   put
    move  a1, zero
    jal   wait_strobe
    move  a2, zero
    beqz  v1, gs_done
    srl   t1, t6, 6
    andi  t1, t1, 3
    ori   t1, t1, 4
    sll   t1, t1, 8
    jal   put
    ori   a1, t1, 0x800
    jal   wait_strobe
    li    a2, 0x400
    beqz  v1, gs_done
    srl   t1, t6, 3
    andi  t1, t1, 7
    sll   t1, t1, 8
    jal   put
    move  a1, t1
    jal   wait_strobe
    move  a2, zero
    beqz  v1, gs_done
    andi  t1, t6, 7
    sll   t1, t1, 8
    jal   put
    ori   a1, t1, 0x800
    jal   wait_strobe
    li    a2, 0x400
    beqz  v1, gs_done
    nop
    jal   put
    li    a1, 0x100
    jal   wait_strobe
    move  a2, zero
gs_done:
    jr    s6
    nop
""" + COMMON

# ---------------------------------------------------------------------------------------------
# In-game link (experimental). Three pieces, built into one 'X' upload (INGAME, see build_ingame):
#
# INSTALL (runs once in the menu, from A0180000h): replaces the menu's call of the flash routine
#   at 8000652Ch (jal 800135D8h, the one that writes the 2000h-byte game-start block to ROM
#   3E000h) with a call of TRAMP at 80220008h, answers "IN" (or "IX" + the word found there if
#   the menu is another version) and returns to the menu. Only menu RAM changes; a RESET undoes it.
#
# TRAMP (runs at the game start, cached at 80220008h, a0 = block buffer, a1 = 3E000h,
#   a2 = 2000h): in the buffer, inserts POLL into the per-interrupt code (buffer + 1460h, copied to
#   RAM in game by the hook, see README), puts HANDLER at buffer + 0 (ROM 3E000h, free there), fills
#   in its return address, and then jumps to the real flash routine. If the block
#   does not look as expected or there is no room, it flashes the block unchanged.
#
# POLL (13 words, in the per-interrupt code after the watch check): if the PI is idle and the
#   port (BF300000h in game mode) reads 457h under mask 4FFh (strobe + 'W', as the menu checks),
#   it jumps to HANDLER at BF43E000h; else it falls through to the cheats. Uses only k0/k1.
#
# HANDLER (runs from the cartridge at BF43E000h, game frozen): saves the registers it uses in the
#   registers it uses below the interrupted code's stack pointer (sp must be in 80000000h-807FFFFFh,
#   else it returns at once), takes the opening byte and the command; on
#   'W' it answers 'g' and serves, like the reader: 'G' addr len (read), 'P' addr len data (write
#   bytes with sb, answers the 16-bit sum of the data), 'Q' (answers 'Q', the game runs on).
TRAMP_OFFSET = 8
POLL_OFFSET = 0x600
HANDLER_OFFSET = 0x700
HANDLER_BASE = 0xBF43E000
# The in-game upload lives in menu RAM until the game start: 80220000h, in a range the menu left
# zero (801DA000h-80280000h, read 2026-12-12). Not 80180000h: that is the menu's second frame
# buffer (80100000h and 80180000h, 5A000h bytes each), drawn over as soon as the menu runs again.
INGAME_RAM = 0x80220000
# Registers the handler saves, below the interrupted code's stack pointer.
SAVE_SIZE = 0x60

POLL = """
    lui   k0, 0xA460
    lw    k1, 0x10(k0)
    andi  k1, k1, 3
    bnez  k1, done
    lui   k0, 0xBF30
    lw    k1, 0(k0)
    andi  k1, k1, 0x4FF
    addiu k1, k1, -0x457
    bnez  k1, done
    lui   k0, 0xBF43
    ori   k0, k0, 0xE000
    jr    k0
    nop
done:
"""

HANDLER = """
.set noat
start:
    b     entry
    nop
    .word 0
    .word 0
# pi_write, called in RAM (s3 = header word +8): the handler itself runs from the cartridge, and an
# instruction fetched from the PI while a write to the port is still under way comes back as the
# written value (put of 800h ran as "j 00002000h" and hung the game). TRAMP puts these 7 words at
# the end of the per-interrupt code, which the hook copies to RAM at the game start (an earlier try
# copied them below the stack at run time and hung before the first write: most likely the CPU
# fetched them before its write buffer had reached RDRAM).
helper:
    sw    a1, 0(t8)
helper_wait:
    lw    t0, 0(t9)
    andi  t0, t0, 3
    bnez  t0, helper_wait
    nop
    jr    ra
    nop
entry:
    srl   k1, sp, 23
    addiu k1, k1, -0x100
    bnez  k1, bail
    addiu k0, sp, -SAVE_SIZE
    sw    at, 0(k0)
    sw    v0, 4(k0)
    sw    v1, 8(k0)
    sw    a0, 12(k0)
    sw    a1, 16(k0)
    sw    a2, 20(k0)
    sw    a3, 24(k0)
    sw    t0, 28(k0)
    sw    t1, 32(k0)
    sw    t2, 36(k0)
    sw    t3, 40(k0)
    sw    t4, 44(k0)
    sw    t5, 48(k0)
    sw    t6, 52(k0)
    sw    t7, 56(k0)
    sw    t8, 60(k0)
    sw    t9, 64(k0)
    sw    s0, 68(k0)
    sw    s1, 72(k0)
    sw    s2, 76(k0)
    sw    ra, 80(k0)
    sw    s3, 84(k0)
    lui   t8, 0xBF30
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    lui   t0, 0xBF44
    lw    s3, -0x1FF8(t0)
    # the rest (core .. core_end) runs from a copy in cached RAM below the save area: run from the
    # cartridge it does about 1 KB/s (one PI read per instruction), and the cached view of the
    # cartridge (9F43Exxxh) cannot be used: jumping there hung the game (tested 2026-12-12)
    b     copy_core
    nop
    .word 0x13371337
core:
    jal   pi_read
    nop
    andi  v0, v0, 0x4FF
    li    t0, 0x457
    bne   v0, t0, leave
    nop
    jal   put
    move  a1, zero
    jal   recv_byte
    nop
    jal   recv_byte
    nop
    li    t0, 0x57
    bne   v0, t0, leave
    nop
    jal   send_byte
    li    a0, 0x67
loop:
    jal   recv_byte
    nop
    li    t0, 0x47
    beq   v0, t0, cmd_g
    nop
    li    t0, 0x50
    beq   v0, t0, cmd_p
    nop
    li    t0, 0x51
    beq   v0, t0, cmd_q
    nop
    jal   send_byte
    li    a0, 0x3F
    b     loop
    nop
cmd_g:
    jal   recv_word
    nop
    move  s0, v0
    jal   recv_word
    nop
    move  s1, v0
    move  s2, zero
g_loop:
    beqz  s1, send_sum
    nop
    jal   pi_read_at
    move  a0, s0
    srl   t1, v0, 24
    addu  s2, s2, t1
    srl   t1, v0, 16
    andi  t1, t1, 0xFF
    addu  s2, s2, t1
    srl   t1, v0, 8
    andi  t1, t1, 0xFF
    addu  s2, s2, t1
    andi  t1, v0, 0xFF
    addu  s2, s2, t1
    jal   send_word
    move  a0, v0
    addiu s0, s0, 4
    b     g_loop
    addiu s1, s1, -4
cmd_p:
    jal   recv_word
    nop
    move  s0, v0
    jal   recv_word
    nop
    move  s1, v0
    move  s2, zero
p_loop:
    beqz  s1, send_sum
    nop
    jal   recv_byte
    nop
    sb    v0, 0(s0)
    addu  s2, s2, v0
    addiu s0, s0, 1
    b     p_loop
    addiu s1, s1, -1
send_sum:
    srl   a0, s2, 8
    jal   send_byte
    andi  a0, a0, 0xFF
    jal   send_byte
    andi  a0, s2, 0xFF
    b     loop
    nop
cmd_q:
    jal   send_byte
    li    a0, 0x51
leave:
    addiu k0, sp, -SAVE_SIZE
    lw    v0, 4(k0)
    lw    v1, 8(k0)
    lw    a0, 12(k0)
    lw    a1, 16(k0)
    lw    a2, 20(k0)
    lw    a3, 24(k0)
    lw    t0, 28(k0)
    lw    t1, 32(k0)
    lw    t2, 36(k0)
    lw    t3, 40(k0)
    lw    t4, 44(k0)
    lw    t5, 48(k0)
    lw    t6, 52(k0)
    lw    t7, 56(k0)
    lw    t8, 60(k0)
    lw    t9, 64(k0)
    lw    s0, 68(k0)
    lw    s1, 72(k0)
    lw    s2, 76(k0)
    lw    ra, 80(k0)
    lw    s3, 84(k0)
    lw    at, 0(k0)
bail:
    lui   k1, 0xBF44
    lw    k1, -0x1FF4(k1)
    jr    k1
    nop
""" + COMMON

# Appended to HANDLER (after COMMON): copies core .. core_end to RAM below the save area, 32-byte
# aligned, writes the D-cache lines back, invalidates the I-cache lines, drains the write buffer
# with an uncached load (an earlier copy without these hung), and jumps there.
COPY_CORE = """
    .word 0x7331F00D
copy_core:
    li    t1, CORE_SIZE
    bal   cc_here
    nop
cc_here:
    subu  t0, ra, t1
    addiu t0, t0, -16
    addiu t2, sp, -SAVE_SIZE-32
    subu  t2, t2, t1
    li    t3, -32
    and   t2, t2, t3
    move  t4, t2
    move  t5, t1
cc_loop:
    lw    t6, 0(t0)
    sw    t6, 0(t4)
    addiu t0, t0, 4
    addiu t5, t5, -4
    bnez  t5, cc_loop
    addiu t4, t4, 4
    move  t4, t2
    addiu t5, t1, 32
cc_cache:
    cache 0x19, 0(t4)
    cache 0x10, 0(t4)
    addiu t5, t5, -16
    bgtz  t5, cc_cache
    addiu t4, t4, 16
    lui   t3, 0x2000
    or    t3, t2, t3
    lw    t3, 0(t3)
    jr    t2
    nop
"""

INSTALL = """
start:
    b     install
    nop
# frame: 16 ra, 20-28 a0-a2, 32 s0, 36 s6, 56-64 report: status, LEN (2), DEST (4), end (2)
tramp:
    addiu sp, sp, -72
    sw    ra, 16(sp)
    sw    a0, 20(sp)
    sw    a1, 24(sp)
    sw    a2, 28(sp)
    sw    s0, 32(sp)
    sw    s6, 36(sp)
    sw    zero, 56(sp)
    sw    zero, 60(sp)
    sw    zero, 64(sp)
    li    t0, 1
    sb    t0, 56(sp)
    move  t9, a0
    lw    t0, 0x1460(t9)
    lui   t1, 0x401A
    ori   t1, t1, 0x6800
    bne   t0, t1, t_out
    nop
    lw    t0, 0x12B4(t9)
    srl   t1, t0, 16
    li    t2, 0x250A
    bne   t1, t2, t_out
    andi  t3, t0, 0xFFFF
    lw    t0, 0x12B8(t9)
    srl   t1, t0, 16
    li    t2, 0x3C09
    bne   t1, t2, t_out
    andi  t4, t0, 0xFFFF
    lw    t0, 0x12BC(t9)
    srl   t1, t0, 16
    li    t2, 0x3529
    bne   t1, t2, t_out
    sll   t4, t4, 16
    andi  t0, t0, 0xFFFF
    or    t4, t4, t0
    srl   t0, t3, 8
    sb    t0, 57(sp)
    sb    t3, 58(sp)
    srl   t0, t4, 24
    sb    t0, 59(sp)
    srl   t0, t4, 16
    sb    t0, 60(sp)
    srl   t0, t4, 8
    sb    t0, 61(sp)
    sb    t4, 62(sp)
    addiu t5, t9, 0x1460
    # already there (the menu's buffers keep their contents through a RESET)? then only
    # refresh the handler
    lw    t0, 0x20(t5)
    lui   t1, 0x3C1A
    ori   t1, t1, 0xA460
    bne   t0, t1, f_start
    nop
    lw    t0, 0x30(t5)
    lui   t1, 0x3C1A
    ori   t1, t1, 0xBF30
    beq   t0, t1, m_done
    nop
f_start:
    addiu t6, t3, -0x20
    li    t7, 0x20
f_loop:
    beq   t6, t7, f_done
    addu  t0, t5, t6
    lw    t1, -4(t0)
    bnez  t1, f_done
    nop
    b     f_loop
    addiu t6, t6, -4
f_done:
    srl   t0, t6, 8
    sb    t0, 63(sp)
    sb    t6, 64(sp)
    li    t0, 2
    sb    t0, 56(sp)
    addiu t0, t6, 0x34
    addiu t1, t3, -0x20
    slt   t2, t1, t0
    bnez  t2, t_out
    nop
m_loop:
    beq   t6, t7, m_done
    addu  t0, t5, t6
    lw    t1, -4(t0)
    sw    t1, 0x30(t0)
    b     m_loop
    addiu t6, t6, -4
m_done:
    lui   t0, RAM_HI
    ori   t0, t0, POLL_OFFSET
    addiu t1, t5, 0x20
    li    t2, 13
c1:
    lw    t6, 0(t0)
    sw    t6, 0(t1)
    addiu t0, t0, 4
    addiu t2, t2, -1
    bnez  t2, c1
    addiu t1, t1, 4
    lui   t0, RAM_HI
    ori   t0, t0, HANDLER_OFFSET
    move  t1, t9
    li    t2, HANDLER_WORDS
c2:
    lw    t6, 0(t0)
    sw    t6, 0(t1)
    addiu t0, t0, 4
    addiu t2, t2, -1
    bnez  t2, c2
    addiu t1, t1, 4
    addiu t0, t4, 0x54
    sw    t0, 12(t9)
    # helper (handler + 10h, 7 words) to the last 20h bytes of the per-interrupt code
    lui   t0, RAM_HI
    ori   t0, t0, HANDLER_OFFSET+0x10
    addu  t1, t5, t3
    addiu t1, t1, -0x20
    li    t2, 7
c3:
    lw    t6, 0(t0)
    sw    t6, 0(t1)
    addiu t0, t0, 4
    addiu t2, t2, -1
    bnez  t2, c3
    addiu t1, t1, 4
    addu  t0, t4, t3
    addiu t0, t0, -0x20
    sw    t0, 8(t9)
    sb    zero, 56(sp)
t_out:
    # report 'T' + the 9 bytes to the PC, each wait with a time limit: nobody listening costs
    # about a second, never a hang
    lui   t8, 0xB030
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    jal   gsend_byte
    li    a0, 0x54
    beqz  v1, r_done
    addiu s0, sp, 56
r_loop:
    lbu   a0, 0(s0)
    jal   gsend_byte
    nop
    beqz  v1, r_done
    addiu s0, s0, 1
    addiu t0, sp, 65
    bne   s0, t0, r_loop
    nop
    # then the whole block as it goes to the flash routine (2000h bytes)
    lw    s0, 20(sp)
r_blk:
    lbu   a0, 0(s0)
    jal   gsend_byte
    nop
    beqz  v1, r_done
    addiu s0, s0, 1
    lw    t0, 20(sp)
    addiu t0, t0, 0x2000
    bne   s0, t0, r_blk
    nop
r_done:
    lw    ra, 16(sp)
    lw    a0, 20(sp)
    lw    a1, 24(sp)
    lw    a2, 28(sp)
    lw    s0, 32(sp)
    lw    s6, 36(sp)
    .word 0x08004D76
    addiu sp, sp, 72

# wait_strobe / gsend_byte: as in PROBE (time-limited send)
wait_strobe:
    move  t4, ra
    lui   t2, 0x0008
ws_loop:
    jal   pi_read
    nop
    andi  v0, v0, 0x400
    beq   v0, a2, ws_ok
    nop
    addiu t2, t2, -1
    bnez  t2, ws_loop
    nop
    jr    t4
    move  v1, zero
ws_ok:
    jr    t4
    li    v1, 1
gsend_byte:
    move  s6, ra
    move  t6, a0
    jal   put
    move  a1, zero
    jal   wait_strobe
    move  a2, zero
    beqz  v1, gs_done
    srl   t1, t6, 6
    andi  t1, t1, 3
    ori   t1, t1, 4
    sll   t1, t1, 8
    jal   put
    ori   a1, t1, 0x800
    jal   wait_strobe
    li    a2, 0x400
    beqz  v1, gs_done
    srl   t1, t6, 3
    andi  t1, t1, 7
    sll   t1, t1, 8
    jal   put
    move  a1, t1
    jal   wait_strobe
    move  a2, zero
    beqz  v1, gs_done
    andi  t1, t6, 7
    sll   t1, t1, 8
    jal   put
    ori   a1, t1, 0x800
    jal   wait_strobe
    li    a2, 0x400
    beqz  v1, gs_done
    nop
    jal   put
    li    a1, 0x100
    jal   wait_strobe
    move  a2, zero
gs_done:
    jr    s6
    nop
install:
    addiu sp, sp, -24
    sw    ra, 16(sp)
    sw    s0, 20(sp)
    lui   t0, RAM_HI
    li    t1, 256
inval:
    cache 0x10, 0(t0)
    cache 0x11, 0(t0)
    addiu t1, t1, -1
    bnez  t1, inval
    addiu t0, t0, 16
    lui   t8, 0xB030
    lui   t9, 0xA460
    ori   t9, t9, 0x10
    lui   t0, 0xA000
    lw    s0, 0x652C(t0)
    lui   t2, 0x0C00
    ori   t2, t2, 0x4D76
    bne   s0, t2, bad
    nop
    lui   t2, TRAMP_JAL_HI
    ori   t2, t2, TRAMP_JAL_LO
    sw    t2, 0x652C(t0)
    lui   t3, 0x8000
    cache 0x10, 0x652C(t3)
    jal   send_byte
    li    a0, 0x49
    jal   send_byte
    li    a0, 0x4E
    b     i_out
    nop
bad:
    jal   send_byte
    li    a0, 0x49
    jal   send_byte
    li    a0, 0x58
    jal   send_word
    move  a0, s0
i_out:
    lw    ra, 16(sp)
    lw    s0, 20(sp)
    jr    ra
    addiu sp, sp, 24
""" + COMMON


def build_ingame():
    put_ram = "    move  t3, ra\n    jalr  s3\n    nop\n    move  ra, t3\n    li    t3, PUT_DELAY"
    src = HANDLER.replace("    sw    a1, 0(t8)\n    li    t3, PUT_DELAY", put_ram)
    assert put_ram in src
    # position independent: the core runs from a copy at a place that depends on sp
    src = src.replace("    jal   ", "    bal   ") + COPY_CORE
    src = src.replace("SAVE_SIZE", str(SAVE_SIZE))
    # two passes: the first finds the core's size from the two marker words (never executed)
    first = assemble("InGame handler (pass 1)", src.replace("CORE_SIZE", "0"), HANDLER_BASE)
    start = first.index(bytes.fromhex("13371337")) + 4
    end = first.index(bytes.fromhex("7331F00D"))
    core_size = end - start
    handler = assemble("InGame handler", src.replace("CORE_SIZE", str(core_size)), HANDLER_BASE)
    assert handler.index(bytes.fromhex("7331F00D")) - handler.index(bytes.fromhex("13371337")) - 4 == core_size
    if len(handler) > 0xE00:
        raise SystemExit(f"handler too big: {len(handler):X}h bytes (ROM 3E000h-3EE00h)")
    poll = assemble("InGame poll", POLL, 0)
    assert len(poll) == 0x34, len(poll)
    jal = 0x0C000000 | ((INGAME_RAM + TRAMP_OFFSET) & 0x0FFFFFFF) >> 2
    src = (INSTALL.replace("RAM_HI", str(INGAME_RAM >> 16))
           .replace("TRAMP_JAL_HI", str(jal >> 16))
           .replace("TRAMP_JAL_LO", str(jal & 0xFFFF))
           .replace("POLL_OFFSET", str(POLL_OFFSET))
           .replace("HANDLER_OFFSET", str(HANDLER_OFFSET))
           .replace("HANDLER_WORDS", str(len(handler) // 4)))
    # Assembled at A0180000h and moved: keystone turns every jal into a PIC call through gp when
    # this source is assembled at A0220000h (a small test assembles fine there). Branches are
    # relative and the only absolute addresses are written out above, so only jal needs fixing.
    install = bytearray(assemble("InGame installer", src))
    shift = ((INGAME_RAM | 0x20000000) - LOAD_ADDRESS) >> 2
    for i in range(0, len(install), 4):
        w = int.from_bytes(install[i:i + 4], "big")
        if w >> 26 == 3:
            w = (w & 0xFC000000) | ((w & 0x03FFFFFF) + shift) & 0x03FFFFFF
            install[i:i + 4] = w.to_bytes(4, "big")
    install = bytes(install)
    if len(install) > POLL_OFFSET:
        raise SystemExit(f"installer too big: {len(install):X}h")
    blob = bytearray(HANDLER_OFFSET + len(handler))
    blob[:len(install)] = install
    blob[POLL_OFFSET:POLL_OFFSET + len(poll)] = poll
    blob[HANDLER_OFFSET:] = handler
    if len(blob) > 0x1000:
        raise SystemExit("in-game upload larger than the 4 KB the installer invalidates")
    return bytes(blob)

# Loops in put after each write to the port, so the lines settle before the next step.
PUT_DELAY = 16

# send_byte can put each piece's data bits on the lines before the handshake bit (lines marked
# #DF): a workaround for lost bits from before the adapter's stable link options (LPTUSB9). With
# those it is not needed (64 KB read identically both ways), and without it reading is ~10% faster.
DATA_FIRST = False


REGS = ("zero at v0 v1 a0 a1 a2 a3 t0 t1 t2 t3 t4 t5 t6 t7 s0 s1 s2 s3 s4 s5 s6 s7 "
        "t8 t9 k0 k1 gp sp fp ra").split()


def prepare(src):
    """Strips comments and writes registers as $name, the way keystone wants them."""
    out = []
    for line in src.splitlines():
        if not DATA_FIRST and "#DF" in line:
            continue
        line = line.split("#", 1)[0].rstrip()
        if not line.strip():
            continue
        if line.startswith((" ", "\t")):
            mnem, _, ops = line.strip().partition(" ")
            ops = re.sub(r"\b(" + "|".join(REGS) + r")\b", r"$\1", ops)
            line = f"    {mnem} {ops}"
        out.append(line)
    return "\n".join(out)


def assemble(name, src, base=LOAD_ADDRESS):
    # noreorder: delay slots are written by hand; without it keystone adds a nop after every
    # branch and the instruction meant for the slot runs one step too late
    src = ".set noreorder\n" + prepare(src.replace("PUT_DELAY", str(PUT_DELAY)))
    # Keystone sometimes (not every run, seen 2026-12-12) assembles every jal as a PIC call
    # (lw t9, 0(gp) / jalr t9), which would jump through an unset gp on the N64. None of our code
    # uses gp, so retry with a fresh engine until none is left.
    for _ in range(10):
        ks = Ks(KS_ARCH_MIPS, KS_MODE_MIPS32 + KS_MODE_BIG_ENDIAN)
        enc, _ = ks.asm(src, base)
        code = bytes(enc)
        words = [int.from_bytes(code[i:i + 4], "big") for i in range(0, len(code), 4)]
        if not any(w >> 16 == 0x8F99 or w == 0x0320F809 for w in words):   # lw t9,x(gp) / jalr t9
            break
    else:
        raise SystemExit(f"{name}: keystone keeps emitting gp-relative calls")
    try:
        import capstone
        md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS32 + capstone.CS_MODE_BIG_ENDIAN)
        print(f"--- {name}: {len(code)} bytes at {base:08X}h")
        for i in md.disasm(code, base):
            print(f"  {i.address:08X}  {i.mnemonic:6} {i.op_str}")
    except ImportError:
        pass
    return code


def cs_array(code):
    lines = []
    for i in range(0, len(code), 16):
        lines.append("        " + " ".join(f"0x{b:02X}," for b in code[i:i + 16]))
    return "\n".join(lines)


def main():
    global PUT_DELAY, DATA_FIRST
    # experiments: --put-delay N, --no-data-first, --bin FILE (writes only the reader, not the .cs)
    argv = sys.argv[1:]
    if "--put-delay" in argv:
        PUT_DELAY = int(argv[argv.index("--put-delay") + 1])
    if "--no-data-first" in argv:
        DATA_FIRST = False
    if "--bin" in argv:
        path = argv[argv.index("--bin") + 1]
        reader = assemble("Reader", READER)
        with open(path, "wb") as f:
            f.write(reader)
        print("written:", path, f"(put delay {PUT_DELAY}, data first {DATA_FIRST})")
        return 0
    test = assemble("Test", TEST)
    reader = assemble("Reader", READER)
    probe = assemble("Probe", PROBE)
    ingame = build_ingame()
    with open(OUT, "w", newline="\n") as f:
        f.write(f"""// Generated by stubs/build_stubs.py; do not edit.
namespace Xplorer64Link;

internal static class N64Stubs
{{
    /// <summary>Where the stubs are uploaded and run (uncached RDRAM, X-Killer's 80180000h).</summary>
    public const uint LoadAddress = 0x{LOAD_ADDRESS:08X};

    /// <summary>Sends "HI", the word at 80000400h and the word at B0400000h, then returns.</summary>
    public static readonly byte[] Test =
    [
{cs_array(test)}
    ];

    /// <summary>Answers "RD", then: 'G' addr len -> len bytes + 16-bit sum; 'Q' -> 'Q' and returns.</summary>
    public static readonly byte[] Reader =
    [
{cs_array(reader)}
    ];

    /// <summary>Game-mode probe: "GM" + 7 words read in menu and game mode, then 'g' sent through
    /// BF300000h in game mode (may not arrive), then 'Y' or 'N'. See build_stubs.py.</summary>
    public static readonly byte[] Probe =
    [
{cs_array(probe)}
    ];

    /// <summary>Where <see cref="InGame"/> is uploaded and run (uncached; menu RAM it leaves alone).</summary>
    public const uint InGameLoadAddress = 0x{INGAME_RAM | 0x20000000:08X};

    /// <summary>In-game link installer + trampoline + poll + handler (experimental, see
    /// build_stubs.py): answers "IN" when the menu is patched, "IX" + word if not.</summary>
    public static readonly byte[] InGame =
    [
{cs_array(ingame)}
    ];
}}
""")
    print("written:", os.path.normpath(OUT))


if __name__ == "__main__":
    sys.exit(main())
