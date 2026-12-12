"""
datel_lzari.py - LZARI in- en uitpakken (Haruhiko Okumura, 1989) zoals Datel het
gebruikt voor de bestanden in de AR/GS Pro V3-ROM (ar3.enc, titlepic.bin, ...).

Parameters: N = 4096, F = 60, THRESHOLD = 2, M = 15, ringbuffer voorgevuld met
spaties. Formaat: 4 bytes uitgepakte lengte (little-endian), dan de bitstroom
(MSB eerst). De packer is een directe port van Okumura's Encode(), zodat hij
dezelfde bytes oplevert als Datels eigen packer.

Gebruik als module:  pack(data) -> bytes,  unpack(blob) -> bytes
Gebruik als script:  python datel_lzari.py pack|unpack in uit
"""
import struct
import sys

N, F, THRESHOLD = 4096, 60, 2
NIL = N
M = 15
Q1 = 1 << M
Q2 = 2 * Q1
Q3 = 3 * Q1
Q4 = 4 * Q1
MAX_CUM = Q1 - 1
N_CHAR = 256 - THRESHOLD + F


class _Model:
    def __init__(self):
        self.char_to_sym = [0] * N_CHAR
        self.sym_to_char = [0] * (N_CHAR + 1)
        self.sym_freq = [0] * (N_CHAR + 1)
        self.sym_cum = [0] * (N_CHAR + 1)
        self.position_cum = [0] * (N + 1)
        self.sym_cum[N_CHAR] = 0
        for sym in range(N_CHAR, 0, -1):
            ch = sym - 1
            self.char_to_sym[ch] = sym
            self.sym_to_char[sym] = ch
            self.sym_freq[sym] = 1
            self.sym_cum[sym - 1] = self.sym_cum[sym] + self.sym_freq[sym]
        self.sym_freq[0] = 0
        self.position_cum[N] = 0
        for i in range(N, 0, -1):
            self.position_cum[i - 1] = self.position_cum[i] + 10000 // (i + 200)

    def update(self, sym):
        f, cum = self.sym_freq, self.sym_cum
        if cum[0] >= MAX_CUM:
            c = 0
            for i in range(N_CHAR, 0, -1):
                cum[i] = c
                f[i] = (f[i] + 1) >> 1
                c += f[i]
            cum[0] = c
        i = sym
        while f[i] == f[i - 1]:
            i -= 1
        if i < sym:
            ch_i, ch_sym = self.sym_to_char[i], self.sym_to_char[sym]
            self.sym_to_char[i], self.sym_to_char[sym] = ch_sym, ch_i
            self.char_to_sym[ch_i], self.char_to_sym[ch_sym] = sym, i
        f[i] += 1
        for k in range(i):
            cum[k] += 1


# ---------------------------------------------------------------- inpakken

def pack(data, lazy=False):
    """lazy=False: byte-identiek aan Datel/Okumura. lazy=True: kleinere uitvoer
    (lazy matching), zelfde formaat, zelfde decoder."""
    data = bytes(data)
    out = bytearray(struct.pack("<I", len(data)))
    if not data:
        return bytes(out)

    model = _Model()
    text_buf = bytearray(N + F - 1)
    lson = [NIL] * (N + 1)
    rson = [NIL] * (N + 257)
    dad = [NIL] * (N + 1)
    st = {"ml": 0, "mp": 0}

    def insert_node(r):
        cmp = 1
        p = N + 1 + text_buf[r]
        rson[r] = lson[r] = NIL
        ml = 0
        mp = st["mp"]
        while True:
            if cmp >= 0:
                if rson[p] != NIL:
                    p = rson[p]
                else:
                    rson[p] = r
                    dad[r] = p
                    st["ml"], st["mp"] = ml, mp
                    return
            else:
                if lson[p] != NIL:
                    p = lson[p]
                else:
                    lson[p] = r
                    dad[r] = p
                    st["ml"], st["mp"] = ml, mp
                    return
            i = 1
            cmp = 0
            while i < F:
                cmp = text_buf[r + i] - text_buf[p + i]
                if cmp != 0:
                    break
                i += 1
            if i > THRESHOLD:
                if i > ml:
                    mp = (r - p) & (N - 1)
                    ml = i
                    if ml >= F:
                        break
                elif i == ml:
                    t = (r - p) & (N - 1)
                    if t < mp:
                        mp = t
        st["ml"], st["mp"] = ml, mp
        dad[r] = dad[p]
        lson[r] = lson[p]
        rson[r] = rson[p]
        dad[lson[p]] = r
        dad[rson[p]] = r
        if rson[dad[p]] == p:
            rson[dad[p]] = r
        else:
            lson[dad[p]] = r
        dad[p] = NIL

    def delete_node(p):
        if dad[p] == NIL:
            return
        if rson[p] == NIL:
            q = lson[p]
        elif lson[p] == NIL:
            q = rson[p]
        else:
            q = lson[p]
            if rson[q] != NIL:
                while rson[q] != NIL:
                    q = rson[q]
                rson[dad[q]] = lson[q]
                dad[lson[q]] = dad[q]
                lson[q] = lson[p]
                dad[lson[p]] = q
            rson[q] = rson[p]
            dad[rson[p]] = q
        dad[q] = dad[p]
        if rson[dad[p]] == p:
            rson[dad[p]] = q
        else:
            lson[dad[p]] = q
        dad[p] = NIL

    # bit-uitvoer en aritmetische codering
    bits = {"buf": 0, "mask": 128, "low": 0, "high": Q4, "shifts": 0}

    def put_bit(b):
        if b:
            bits["buf"] |= bits["mask"]
        bits["mask"] >>= 1
        if bits["mask"] == 0:
            out.append(bits["buf"])
            bits["buf"] = 0
            bits["mask"] = 128

    def output(b):
        put_bit(b)
        while bits["shifts"] > 0:
            put_bit(not b)
            bits["shifts"] -= 1

    def encode_range(lo_cum, hi_cum, total):
        low, high = bits["low"], bits["high"]
        rng = high - low
        high = low + (rng * lo_cum) // total
        low += (rng * hi_cum) // total
        while True:
            if high <= Q2:
                bits["low"], bits["high"] = low, high
                output(0)
            elif low >= Q2:
                bits["low"], bits["high"] = low, high
                output(1)
                low -= Q2
                high -= Q2
            elif low >= Q1 and high <= Q3:
                bits["shifts"] += 1
                low -= Q1
                high -= Q1
            else:
                break
            low += low
            high += high
        bits["low"], bits["high"] = low, high

    def encode_char(ch):
        sym = model.char_to_sym[ch]
        cum = model.sym_cum
        encode_range(cum[sym - 1], cum[sym], cum[0])
        model.update(sym)

    def encode_position(pos):
        pc = model.position_cum
        encode_range(pc[pos], pc[pos + 1], pc[0])

    # Encode()
    src = 0
    s = 0
    r = N - F
    for i in range(s, r):
        text_buf[i] = 0x20
    ln = 0
    while ln < F and src < len(data):
        text_buf[r + ln] = data[src]
        src += 1
        ln += 1
    for i in range(1, F + 1):
        insert_node(r - i)
    insert_node(r)
    pos = {"s": s, "r": r, "src": src, "ln": ln}

    def advance(k):
        s, r, src, ln = pos["s"], pos["r"], pos["src"], pos["ln"]
        i = 0
        while i < k and src < len(data):
            c = data[src]
            src += 1
            delete_node(s)
            text_buf[s] = c
            if s < F - 1:
                text_buf[s + N] = c
            s = (s + 1) & (N - 1)
            r = (r + 1) & (N - 1)
            insert_node(r)
            i += 1
        while i < k:
            i += 1
            delete_node(s)
            s = (s + 1) & (N - 1)
            r = (r + 1) & (N - 1)
            ln -= 1
            if ln:
                insert_node(r)
        pos.update(s=s, r=r, src=src, ln=ln)

    while True:
        ln = pos["ln"]
        if st["ml"] > ln:
            st["ml"] = ln
        if st["ml"] <= THRESHOLD:
            encode_char(text_buf[pos["r"]])
            advance(1)
        elif lazy and st["ml"] < F and ln > 1:
            ml, mp, ch = st["ml"], st["mp"], text_buf[pos["r"]]
            advance(1)
            ml2 = min(st["ml"], pos["ln"])
            if ml2 > ml:
                encode_char(ch)          # letterlijk, volgende match is langer
            else:
                encode_char(255 - THRESHOLD + ml)
                encode_position(mp - 1)
                advance(ml - 1)
        else:
            encode_char(255 - THRESHOLD + st["ml"])
            encode_position(st["mp"] - 1)
            advance(st["ml"])
        if pos["ln"] <= 0:
            break

    # EncodeEnd()
    bits["shifts"] += 1
    output(0 if bits["low"] < Q1 else 1)
    for _ in range(7):
        put_bit(0)
    return bytes(out)


# ---------------------------------------------------------------- uitpakken

def unpack(blob):
    textsize = struct.unpack_from("<I", blob, 0)[0]
    if textsize == 0:
        return b""
    model = _Model()
    st = {"pos": 4, "buf": 0, "mask": 0, "low": 0, "high": Q4, "value": 0}

    def get_bit():
        st["mask"] >>= 1
        if st["mask"] == 0:
            st["buf"] = blob[st["pos"]] if st["pos"] < len(blob) else 0
            st["pos"] += 1
            st["mask"] = 128
        return 1 if st["buf"] & st["mask"] else 0

    def search(table, n, x):
        i, j = 1, n
        while i < j:
            k = (i + j) // 2
            if table[k] > x:
                i = k + 1
            else:
                j = k
        return i

    def renorm():
        while True:
            if st["low"] >= Q2:
                st["value"] -= Q2
                st["low"] -= Q2
                st["high"] -= Q2
            elif st["low"] >= Q1 and st["high"] <= Q3:
                st["value"] -= Q1
                st["low"] -= Q1
                st["high"] -= Q1
            elif st["high"] > Q2:
                break
            st["low"] += st["low"]
            st["high"] += st["high"]
            st["value"] = 2 * st["value"] + get_bit()

    for _ in range(M + 2):
        st["value"] = 2 * st["value"] + get_bit()
    text_buf = bytearray(b" " * N)
    r = N - F
    out = bytearray()
    while len(out) < textsize:
        rng = st["high"] - st["low"]
        cum = model.sym_cum
        sym = search(cum, N_CHAR, ((st["value"] - st["low"] + 1) * cum[0] - 1) // rng)
        st["high"] = st["low"] + (rng * cum[sym - 1]) // cum[0]
        st["low"] += (rng * cum[sym]) // cum[0]
        renorm()
        c = model.sym_to_char[sym]
        model.update(sym)
        if c < 256:
            out.append(c)
            text_buf[r] = c
            r = (r + 1) & (N - 1)
        else:
            rng = st["high"] - st["low"]
            pc = model.position_cum
            position = search(pc, N, ((st["value"] - st["low"] + 1) * pc[0] - 1) // rng) - 1
            st["high"] = st["low"] + (rng * pc[position]) // pc[0]
            st["low"] += (rng * pc[position + 1]) // pc[0]
            renorm()
            i = (r - position - 1) & (N - 1)
            for k in range(c - 255 + THRESHOLD):
                c2 = text_buf[(i + k) & (N - 1)]
                out.append(c2)
                text_buf[r] = c2
                r = (r + 1) & (N - 1)
    return bytes(out[:textsize])


def main():
    if len(sys.argv) != 4 or sys.argv[1] not in ("pack", "unpack"):
        print(__doc__)
        sys.exit(1)
    data = open(sys.argv[2], "rb").read()
    res = pack(data) if sys.argv[1] == "pack" else unpack(data)
    open(sys.argv[3], "wb").write(res)
    print("%s: %d -> %d bytes" % (sys.argv[1], len(data), len(res)))


if __name__ == "__main__":
    main()
