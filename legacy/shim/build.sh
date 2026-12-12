#!/bin/sh
# Builds LPTUSB.dll (GSPro), XLUSB.dll (X-Link 95) and GSCCUSB.dll (GSCC) on Linux/WSL.
# Requires: gcc-mingw-w64-i686
set -e
cd "$(dirname "$0")"
CC="i686-w64-mingw32-gcc -O2 -s -Wall -shared -static-libgcc"
$CC -o ../gspro-usb/LPTUSB.dll lptusb.c lptusb.def && echo "Done: legacy/gspro-usb/LPTUSB.dll"
mkdir -p ../xlink95-usb
$CC -o ../xlink95-usb/XLUSB.dll lptusb.c xlusb.def && echo "Done: legacy/xlink95-usb/XLUSB.dll"
mkdir -p ../gscc-usb
$CC -o ../gscc-usb/GSCCUSB.dll lptusb.c gsccusb.def && echo "Done: legacy/gscc-usb/GSCCUSB.dll"
