"""Copies WLED's effect engine from a WLED checkout and stubs the parts that read files (custom palettes, ledmaps)."""
import re, shutil, sys, pathlib
src = pathlib.Path(sys.argv[1]) / "wled00"
dst = pathlib.Path(__file__).parent / "wled"
dst.mkdir(exist_ok=True)
for f in ["FX.cpp", "FX.h", "FX_fcn.cpp", "FX_2Dfcn.cpp", "colors.cpp", "wled_math.cpp", "const.h", "palettes.h"]:
    shutil.copy(src / f, dst / f)
shutil.copytree(src / "src/font", dst / "src/font", dirs_exist_ok=True)

def stub(text, signature, body):
    i = text.index(signature)
    j = text.index("{", i)
    depth = 0
    for k in range(j, len(text)):
        if text[k] == "{": depth += 1
        elif text[k] == "}":
            depth -= 1
            if depth == 0: break
    return text[:j] + "{ " + body + " }" + text[k + 1:]

fcn = (dst / "FX_fcn.cpp").read_text()
fcn = stub(fcn, "void WS2812FX::loadCustomPalettes()", "customPalettes.clear();")
# No ledmap files on the desktop: keep the firmware's built-in behaviour (matrix map, or a plain strip as wide as the LEDs)
# so switching between lights of different sizes doesn't leave the previous width behind.
fcn = stub(fcn, "bool WS2812FX::deserializeMap(uint8_t n)",
           "if (customMappingTable) { delete[] customMappingTable; customMappingTable = nullptr; } customMappingSize = 0; currentLedmap = 0; "
           "if (n == 0 && isMatrix) setUpMatrix(); else { Segment::maxWidth = _length; Segment::maxHeight = 1; } return false;")
(dst / "FX_fcn.cpp").write_text(fcn)

fx2d = (dst / "FX_2Dfcn.cpp").read_text()
fx2d, n = re.subn(r"if \(isFile && requestJSONBufferLock\(20\)\) \{.*?releaseJSONBufferLock\(\);\s*\}", "(void)isFile; // gap files are not supported on the desktop", fx2d, count=1, flags=re.S)
assert n == 1, "2d-gaps block not found"
(dst / "FX_2Dfcn.cpp").write_text(fx2d)

# Pure helpers from util.cpp: slider metadata parsing, crc16, beatsin*_t, simulated sound, wheel index, mapf.
util = (src / "util.cpp").read_text().split("\n")
def lines(a, b): return "\n".join(util[a - 1:b])
def find(sig):
    return next(i for i, l in enumerate(util, 1) if l.startswith(sig))
start = find("uint8_t extractModeName(")
end_ = find("void checkSettingsPIN(") - 1
s2 = find("uint16_t crc16(")
e2 = find("void enumerateLedmaps()") - 1
s3 = find("uint8_t get_random_wheel_index(")
e3 = s3
while not util[e3 - 1].startswith("float mapf("): e3 += 1
e3b = e3
while util[e3b - 1] != "}": e3b += 1
(dst / "util_part.cpp").write_text('#include "wled.h"\n' + lines(start, end_) + "\n" + lines(s2, e2) + "\n" + lines(s3, e3b) + "\n")
