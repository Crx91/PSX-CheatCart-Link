"""
datel_enc.py - decrypt / encrypt Datel V3 upgrade images (psxgs_p.enc etc.).

GSPro sends the .enc file unchanged (command 67h); the GameShark Pro 3.x menu
(ar3, 80092554h) decrypts it in RAM and flashes it. Decryption, on 32-bit
little-endian words w[0..n-1]:

  1. The first min(n, 1F40h) words go one by one to the security chip on the
     cart (bit-banged via 1F060030h / 1F060038h, 800935B8h). The chip swaps the
     two nibbles of every byte and XORs the word with 9BA26DF3h (derived from
     8000 known pairs, psxgs_p.enc against the GameShark Pro 3.2 384 KB dump).
  2. Software (800923E8h): for i = n-1 .. 1: w[i] ^= w[i-1];
     then w[i] = (w[i] ^ K[i % 16]) - (K[i % 16] & FFh).

The menu then checks for "So" (from "Licensed by Sony") at offset 10h.

Usage:
    python datel_enc.py decrypt in.enc out.bin
    python datel_enc.py encrypt in.bin out.enc
"""
import struct
import sys

KEY = (
    0xACD27B21, 0xAB543673, 0xAC35D821, 0x458092D4,
    0x43672D12, 0xAC427D21, 0x12654634, 0xE2DCE2B1,
    0x5654D335, 0xD1235322, 0xA2D87894, 0x45D0CCDE,
    0x42D77312, 0xAC236D45, 0x1472332E, 0x8742DC4E,
)
CHIP_XOR = 0x9BA26DF3
CHIP_WORDS = 0x1F40
M = 0xFFFFFFFF


def _swap_nibbles(w):
    return ((w & 0x0F0F0F0F) << 4) | ((w >> 4) & 0x0F0F0F0F)


def chip(w):
    """What the security chip on the cartridge returns for a word."""
    return _swap_nibbles(w) ^ CHIP_XOR


def chip_inverse(w):
    return _swap_nibbles(w ^ CHIP_XOR)


def _chip_count(nbytes):
    # menu: s2 = len >> 2; if len >= 1F41h then s2 = 1F40h
    return CHIP_WORDS if nbytes > CHIP_WORDS else nbytes >> 2


def decrypt(data):
    n = len(data) // 4
    w = list(struct.unpack_from("<%dI" % n, data))
    for i in range(_chip_count(len(data))):
        w[i] = chip(w[i])
    for i in range(n - 1, 0, -1):
        w[i] ^= w[i - 1]
    for i in range(n):
        k = KEY[i % 16]
        w[i] = ((w[i] ^ k) - (k & 0xFF)) & M
    return struct.pack("<%dI" % n, *w) + data[n * 4:]


def encrypt(data):
    if len(data) % 4:
        raise ValueError("length must be a multiple of 4")
    n = len(data) // 4
    p = struct.unpack("<%dI" % n, data)
    w = [0] * n
    prev = 0
    for i in range(n):
        k = KEY[i % 16]
        x = ((p[i] + (k & 0xFF)) & M) ^ k
        prev = x if i == 0 else x ^ prev
        w[i] = prev
    for i in range(_chip_count(len(data))):
        w[i] = chip_inverse(w[i])
    return struct.pack("<%dI" % n, *w)


def main():
    if len(sys.argv) != 4 or sys.argv[1] not in ("decrypt", "encrypt"):
        print(__doc__)
        sys.exit(1)
    data = open(sys.argv[2], "rb").read()
    if sys.argv[1] == "decrypt":
        out = decrypt(data)
        if out[0x10:0x12] != b"So":
            print("warning: no 'So' at offset 10h, the cartridge would refuse this image")
    else:
        if data[0x10:0x12] != b"So":
            print("warning: no 'So' at offset 10h, the cartridge will refuse this image")
        out = encrypt(data)
    open(sys.argv[3], "wb").write(out)
    print("%s: %d bytes -> %s" % (sys.argv[1], len(out), sys.argv[3]))


if __name__ == "__main__":
    main()
