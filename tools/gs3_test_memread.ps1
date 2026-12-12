<#
  gs3_test_memread.ps1 - test de proof-of-concept-patch "commando 68h" (geheugen
  lezen vanuit het hoofdmenu) op een GameShark Pro 3.2 via de LPTUSB-adapter.

  Eerst flashen met Unirom: de .bin van tools/gs3_poc_memread.py (maak eerst een
  backup van de cart). Daarna de PS1 aan, cart in het HOOFDMENU, en:

    powershell -ExecutionPolicy Bypass -File gs3_test_memread.ps1 [-Port COM6] [-What bios|rom|sram|ram|chip2] [-Out bestand]
    powershell -ExecutionPolicy Bypass -File gs3_test_memread.ps1 -Address 0xBFC00000 -Length 0x100
    powershell -ExecutionPolicy Bypass -File gs3_test_memread.ps1 -Simulate      # zonder hardware

  -What bios  BFC00000h, 512 KB (standaard)
        rom   1F000000h, 256 KB (flashchip 1: boot, menu, codelijst; chip 2 is
              niet bereikbaar zonder van bank te wisselen)
        sram  1F040000h, 32 KB
        ram   80000000h, 2 MB
        chip2 flashchip 2 via commando 69h (offset 0, 128 KB = het chip-2-deel
              van de 384 KB-image). -Address is dan een offset binnen chip 2.

  Wat het controleert: modus (65h = hoofdmenu), info (66h), dan 68h: magic
  "SLK1", de data en de som van de cart. Een cart zonder patch geeft op 68h
  geen antwoord; het script meldt dat en stopt.

  Protocol (zie docs/gs-pro3-custom-rom.md):
    'G'/'T'-handshake, 68h, adres32 (antwoord magic 534C4B31h), lengte32
    (antwoord 0), lengte x byte (PC 0, cart data), som32 van de cart.
#>
param(
    [string]$Port = "COM6",
    [ValidateSet("bios", "rom", "sram", "ram", "chip2")][string]$What = "bios",
    [string]$Address = "",
    [string]$Length = "",
    [string]$Out = "",
    [switch]$Simulate,
    [switch]$SimUnpatched
)

$ErrorActionPreference = "Stop"
$Cmd = 0x68
$Magic = 0x534C4B31
if ($What -eq "chip2") { $Cmd = 0x69; $Magic = 0x534C4B32 }
$MagicText = [Text.Encoding]::ASCII.GetString([byte[]]@((($Magic -shr 24) -band 0xFF), (($Magic -shr 16) -band 0xFF), (($Magic -shr 8) -band 0xFF), ($Magic -band 0xFF)))
$StepTimeoutMs = 250

# ------------------------------------------------------------------ simulatie
# Bootst de LPTUSB-firmware ('?', 'W', 'R', 'X', 'B') en een GameShark Pro 3.2
# in het hoofdmenu na, met of zonder de 68h-patch. Geheugen = vast patroon.
class SimCart {
    [System.Collections.Generic.Queue[byte]]$Out = (New-Object 'System.Collections.Generic.Queue[byte]')
    [bool]$Patched = $true
    [string]$State = "wantG"
    [int]$Step = 0
    [long]$Addr = 0
    [long]$Len = 0
    [long]$Sum = 0
    [int]$LastData = 0
    [long]$MagicV = 0x534C4B31L
    [byte[]]$Info = [byte[]](0x50, 1, 0x31, 11) + [System.Text.Encoding]::ASCII.GetBytes("Version 3.2")

    static [int] Mem([long]$a) { return [int](($a * 7 + ($a -shr 9) + 3) -band 0xFF) }

    # één byte-uitwisseling: PC stuurt $b, geeft het antwoord van de cart, of -1 (geen reactie)
    [int] Xchg([int]$b) {
        switch ($this.State) {
            "wantG" { if ($b -eq 0x47) { $this.State = "wantT" }; return 0x67 }
            "wantT" { if ($b -eq 0x54) { $this.State = "cmd" } else { $this.State = "wantG" }; return 0x74 }
            "cmd" {
                $this.Step = 0
                switch ($b) {
                    0x65 { $this.State = "c65" }
                    0x66 { $this.State = "c66" }
                    0x68 { if ($this.Patched) { $this.State = "c68"; $this.MagicV = 0x534C4B31L } else { $this.State = "dead" } }
                    0x69 { if ($this.Patched) { $this.State = "c68"; $this.MagicV = 0x534C4B32L } else { $this.State = "dead" } }
                    default { $this.State = "wantG" }
                }
                return 0
            }
            "c65" { $this.State = "wantG"; return 1 }
            "c66" {
                $r = $this.Info[$this.Step]; $this.Step++
                if ($this.Step -ge $this.Info.Length) { $this.State = "wantG" }
                return $r
            }
            "c68" {
                $s = $this.Step; $this.Step++
                if ($s -lt 4) {
                    $this.Addr = (($this.Addr -shl 8) -bor $b) -band 0xFFFFFFFFL
                    return [int](($this.MagicV -shr (24 - 8 * $s)) -band 0xFF)
                }
                if ($s -lt 8) {
                    $this.Len = (($this.Len -shl 8) -bor $b) -band 0xFFFFFFFFL
                    if ($s -eq 7) { $this.Sum = 0 }
                    return 0
                }
                $i = $s - 8
                if ($i -lt $this.Len) {
                    $v = [SimCart]::Mem($this.Addr + $i); $this.Sum += $v; return $v
                }
                $k = $i - $this.Len
                if ($k -eq 3) { $this.State = "wantG" }
                return [int](($this.Sum -shr (24 - 8 * $k)) -band 0xFF)
            }
            "dead" { return -1 }
        }
        return -1
    }

    [void] Write([byte[]]$buf) {
        $i = 0
        while ($i -lt $buf.Length) {
            $c = $buf[$i]
            switch ($c) {
                0x3F { foreach ($ch in [System.Text.Encoding]::ASCII.GetBytes("LPTUSB7`n")) { $this.Out.Enqueue($ch) }; $i += 1 }
                0x57 { if ($buf[$i + 1] -eq 0) { $this.LastData = $buf[$i + 2] }; $i += 3 }
                0x52 {
                    # status: BUSY-bit (08h) volgt de vlag van de PC; nibble 3 in de bovenste bits
                    if ($this.LastData -band 0x10) { $this.Out.Enqueue([byte](0x08 -bor (0x3 -shl 4) -bxor 0x80)) } else { $this.Out.Enqueue(0) }
                    $i += 2
                }
                0x58 {
                    $r = $this.Xchg($buf[$i + 1])
                    if ($r -lt 0) { $this.Out.Enqueue(0); $this.Out.Enqueue(0) } else { $this.Out.Enqueue([byte]$r); $this.Out.Enqueue(1) }
                    $i += 3
                }
                0x42 {
                    $n = $buf[$i + 1] + 256 * $buf[$i + 2]; $ok = 1
                    for ($j = 0; $j -lt $n; $j++) {
                        $r = $this.Xchg(0)
                        if ($r -lt 0) { $ok = 0; $r = 0 }
                        $this.Out.Enqueue([byte]$r)
                    }
                    $this.Out.Enqueue([byte]$ok); $i += 3
                }
                default { $i += 1 }
            }
        }
    }
}

# ------------------------------------------------------------------ verbinding

$script:sp = $null
$script:sim = $null

function Send-Raw([byte[]]$b) {
    if ($script:sim) { $script:sim.Write($b) } else { $script:sp.Write($b, 0, $b.Length) }
}

function Read-Raw([int]$n, [int]$timeoutMs = 10000) {
    $buf = New-Object byte[] $n
    if ($script:sim) {
        for ($i = 0; $i -lt $n; $i++) {
            if ($script:sim.Out.Count -eq 0) { throw "simulatie: te weinig antwoord" }
            $buf[$i] = $script:sim.Out.Dequeue()
        }
        return , $buf
    }
    $have = 0
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($have -lt $n) {
        $got = 0
        try { $got = $script:sp.Read($buf, $have, $n - $have) } catch { }
        if ($got -gt 0) { $have += $got; $sw.Restart() }
        elseif ($sw.ElapsedMilliseconds -gt $timeoutMs) {
            Send-Raw ([byte[]](0x1B))
            throw "De adapter antwoordt niet (USB-verbinding weg?)"
        }
    }
    return , $buf
}

function Open-Adapter([string]$name) {
    if ($Simulate) {
        $script:sim = [SimCart]::new()
        $script:sim.Patched = -not $SimUnpatched
    } else {
        $sp = New-Object System.IO.Ports.SerialPort $name, 115200   # NIET 1200: dat start de bootloader
        $sp.DtrEnable = $true
        $sp.RtsEnable = $true
        $sp.ReadTimeout = 100
        $sp.WriteTimeout = 5000
        $sp.ReadBufferSize = 65536
        $sp.Open()
        $script:sp = $sp
        Start-Sleep -Milliseconds 50
        $sp.DiscardInBuffer()
    }
    Send-Raw ([byte[]](0x3F))
    $id = ""
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 1500) {
        $c = (Read-Raw 1 1500)[0]
        if ($c -eq 10) { break }
        $id += [char]$c
    }
    $id = $id.Trim()
    if ($id -notlike "LPTUSB*") { throw "$name : geen LPTUSB-firmware gevonden (antwoord '$id')" }
    Send-Raw ([byte[]](0x57, 0, 0))     # datalijnen rust
    return $id
}

# 'X' per byte, in batches zonder op elk antwoord te wachten (zoals Shark Link)
function Invoke-Exchange([byte[]]$data) {
    $reply = New-Object byte[] $data.Length
    for ($pos = 0; $pos -lt $data.Length; $pos += 512) {
        $k = [Math]::Min(512, $data.Length - $pos)
        $cmd = New-Object byte[] ($k * 3)
        for ($i = 0; $i -lt $k; $i++) {
            $cmd[$i * 3] = 0x58; $cmd[$i * 3 + 1] = $data[$pos + $i]; $cmd[$i * 3 + 2] = $StepTimeoutMs
        }
        Send-Raw $cmd
        $raw = Read-Raw ($k * 2)
        for ($i = 0; $i -lt $k; $i++) {
            if ($raw[$i * 2 + 1] -ne 1) { return $null }
            $reply[$pos + $i] = $raw[$i * 2]
        }
    }
    return , $reply
}

function Try-Exchange([int]$b, [int]$tmo) {
    Send-Raw ([byte[]](0x58, $b, $tmo))
    $raw = Read-Raw 2
    if ($raw[1] -eq 1) { return [int]$raw[0] } else { return -1 }
}

function Exchange-Nibble([int]$nib, [int]$tries = 20) {
    Send-Raw ([byte[]](0x57, 0, (($nib -band 0x0F) -bor 0x10)))
    for ($i = 0; $i -lt $tries; $i++) {
        Send-Raw ([byte[]](0x52, 1)); if (((Read-Raw 1)[0] -band 0x08) -ne 0) { break }
    }
    Send-Raw ([byte[]](0x57, 0, 0))
    for ($i = 0; $i -lt $tries; $i++) {
        Send-Raw ([byte[]](0x52, 1)); if (((Read-Raw 1)[0] -band 0x08) -eq 0) { break }
    }
}

function Sync-Cart {
    for ($i = 0; $i -lt 80; $i++) {
        Exchange-Nibble 3
        $r = Try-Exchange 3 5
        if ($r -eq 0x67 -or $r -eq 0x74) { return }
        if ($i -ge 40) { Start-Sleep -Milliseconds 10 }
    }
    throw "Geen antwoord van de GameShark. Staat de PS1 aan, zit de kabel erin en staat de cart in het hoofdmenu?"
}

function Send-Command([int]$cmd) {
    for ($round = 0; $round -lt 4; $round++) {
        Sync-Cart
        for ($i = 0; $i -lt 25; $i++) {
            if ((Try-Exchange 0x47 $StepTimeoutMs) -ne 0x67) { continue }
            if ((Try-Exchange 0x54 $StepTimeoutMs) -eq 0x74) {
                [void](Try-Exchange $cmd $StepTimeoutMs)
                return
            }
        }
    }
    throw "De GameShark neemt geen commando's aan (geen antwoord op de handshake)."
}

function To-Bytes32([long]$v) {
    return [byte[]]@((($v -shr 24) -band 0xFF), (($v -shr 16) -band 0xFF), (($v -shr 8) -band 0xFF), ($v -band 0xFF))
}
function From-Bytes32([byte[]]$b) {
    return ([long]$b[0] -shl 24) -bor ([long]$b[1] -shl 16) -bor ([long]$b[2] -shl 8) -bor [long]$b[3]
}

function Receive-Block([long]$n) {
    $data = New-Object byte[] $n
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    for ($pos = 0; $pos -lt $n; ) {
        $k = [int][Math]::Min(4096, $n - $pos)
        Send-Raw ([byte[]](0x42, ($k -band 0xFF), ($k -shr 8)))
        $blk = Read-Raw ($k + 1)
        if ($blk[$k] -ne 1) { throw "De GameShark stopte met antwoorden na $pos van $n bytes." }
        [Array]::Copy($blk, 0, $data, $pos, $k)
        $pos += $k
        $kbs = 0
        if ($sw.Elapsed.TotalSeconds -gt 0) { $kbs = $pos / 1024 / $sw.Elapsed.TotalSeconds }
        Write-Progress -Activity "Lezen" -Status ("{0} / {1} bytes, {2:N1} KB/s" -f $pos, $n, $kbs) -PercentComplete ([int](100 * $pos / $n))
    }
    Write-Progress -Activity "Lezen" -Completed
    return , $data
}

# ------------------------------------------------------------------ main

$presets = @{
    bios = @(0xBFC00000L, 0x80000L)
    rom  = @(0x1F000000L, 0x40000L)
    sram = @(0x1F040000L, 0x8000L)
    ram  = @(0x80000000L, 0x200000L)
    chip2 = @(0L, 0x20000L)
}
$addr = $presets[$What][0]; $len = $presets[$What][1]
if ($Address) { $addr = [Convert]::ToInt64(($Address -replace '^0x', ''), 16) }
if ($Length) { $len = [Convert]::ToInt64(($Length -replace '^0x', ''), 16) }
if (-not $Out) {
    $Out = Join-Path (Get-Location) ("gs3_{0:X8}_{1:X}.bin" -f $addr, $len)
    if ($What -eq "chip2") { $Out = Join-Path (Get-Location) ("gs3_chip2_{0:X5}_{1:X}.bin" -f $addr, $len) }
    if ($Simulate) { $Out = Join-Path ([IO.Path]::GetTempPath()) ("gs3_sim_{0:X8}_{1:X}.bin" -f $addr, $len) }
}

try {
    $id = Open-Adapter $Port
    if ($Simulate) { Write-Host "SIMULATIE (geen hardware), cart gepatcht: $(-not $SimUnpatched)" -ForegroundColor Yellow }
    Write-Host "Adapter: $id op $Port"

    Send-Command 0x65
    $mode = Try-Exchange 0 $StepTimeoutMs
    if ($mode -ne 1) { throw "De cart staat niet in het hoofdmenu (65h gaf $mode). Ga terug naar het hoofdmenu." }
    Write-Host "Modus: hoofdmenu"

    Send-Command 0x66
    $head = Invoke-Exchange (New-Object byte[] 4)
    if ($null -eq $head) { throw "Geen antwoord op 66h." }
    $text = ""
    if ($head[3] -gt 0) { $t = Invoke-Exchange (New-Object byte[] $head[3]); if ($null -ne $t) { $text = [Text.Encoding]::ASCII.GetString($t).Trim([char]0).Trim() } }
    $ver = 0x100 + $head[2]
    Write-Host ("Cart: type {0}, versie {1:X3}h, '{2}'" -f $head[1], $ver, $text)
    if ($ver -ne 0x131) { Write-Host "Let op: de patch is gemaakt voor versie 131h (Pro 3.2)." -ForegroundColor Yellow }

    Write-Host ("{0:X2}h: lees {1:X8}h, {2} bytes -> {3}" -f $Cmd, $addr, $len, $Out)
    Send-Command $Cmd
    $m = Invoke-Exchange (To-Bytes32 $addr)
    if ($null -eq $m) {
        throw ("Geen antwoord op {0:X2}h: deze cart heeft de patch niet (of de PS1 hangt). Druk een knop in het menu en probeer het opnieuw." -f $Cmd)
    }
    $mv = From-Bytes32 $m
    if ($mv -ne $Magic) { throw ("Onverwacht antwoord op {0:X2}h: {1:X8}h in plaats van {2:X8}h ('{3}')." -f $Cmd, $mv, $Magic, $MagicText) }
    Write-Host "Patch gevonden (magic $MagicText)" -ForegroundColor Green
    $z = Invoke-Exchange (To-Bytes32 $len)
    if ($null -eq $z) { throw "Geen antwoord tijdens het versturen van de lengte." }

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $data = Receive-Block $len
    $sumBytes = Invoke-Exchange (New-Object byte[] 4)
    if ($null -eq $sumBytes) { throw "Geen som ontvangen." }
    $cartSum = From-Bytes32 $sumBytes
    $mySum = 0L; foreach ($b in $data) { $mySum += $b }; $mySum = $mySum -band 0xFFFFFFFFL
    [IO.File]::WriteAllBytes($Out, $data)
    Write-Host ("{0} bytes in {1:N1} s; som cart {2:X8}h, berekend {3:X8}h" -f $len, $sw.Elapsed.TotalSeconds, $cartSum, $mySum)
    if ($cartSum -ne $mySum) { throw "Som klopt NIET: de dump is beschadigd." }
    if ($Simulate) {
        $bad = 0
        for ($i = 0; $i -lt $len; $i++) { if ($data[$i] -ne [SimCart]::Mem($addr + $i)) { $bad++ } }
        if ($bad) { throw "simulatie: $bad bytes verkeerd" }
        Write-Host "simulatie: data gelijk aan het patroon"
    }
    Write-Host "OK: som klopt, opgeslagen in $Out" -ForegroundColor Green

    # het menu moet daarna gewoon weer antwoorden
    Send-Command 0x65
    if ((Try-Exchange 0 $StepTimeoutMs) -eq 1) { Write-Host "Cart antwoordt weer normaal in het hoofdmenu." -ForegroundColor Green }
    else { Write-Host ("Let op: de cart antwoordt na {0:X2}h niet meer op 65h." -f $Cmd) -ForegroundColor Yellow }
}
catch {
    Write-Host ("FOUT: " + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
finally {
    if ($script:sp) {
        try { $script:sp.Write([byte[]](0x1B, 0x57, 0, 0), 0, 4) } catch { }
        $script:sp.Close()
    }
}
