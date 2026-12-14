# wledfx — WLED's effect engine for the desktop

This is the effect code from the WLED firmware, compiled as a small shared library so WLED Native can show exactly what a
light would do without sending anything to it ("Try in app", and the simulated preview when a light doesn't stream its LEDs).

| Folder | What it is | Licence |
|---|---|---|
| `wled/` | Unchanged copies of `FX.cpp`, `FX.h`, `FX_fcn.cpp`, `FX_2Dfcn.cpp`, `colors.cpp`, `wled_math.cpp`, `const.h`, `palettes.h` and the fonts from [WLED](https://github.com/wled/WLED) (see `wled/UPSTREAM.txt`). `util_part.cpp` holds pure helpers cut from `util.cpp`. The functions that read files (custom palettes, LED maps, matrix gaps) are stubbed by `prepare.py`. | EUPL 1.2 (`wled/LICENSE`) |
| `fastled/` | The portable part of FastLED 3.6.0: maths, colours, palettes, noise. `FastLED.h` and `led_sysdefs.h` are replaced so no LED driver or platform code is pulled in. | MIT (`fastled/LICENSE`) |
| `shim/` | Stand-ins for the firmware around the engine: a minimal `Arduino.h`, a trimmed `wled.h` and `fcn_declare.h`, and an in-memory LED "bus". | Same as the app |
| `host/host.cpp` | Firmware globals and the C API the app calls (`fx_init`, `fx_set_master`, `fx_set_segments`, `fx_render`, `fx_mode_count`, `fx_mode_data`). | Same as the app |

Desktop differences from a light: time and random numbers come from the app; LED gamma correction is off (screens apply
their own); sound-reactive effects use WLED's built-in simulated sound; custom palettes and LED maps aren't loaded.

## Build

```bash
native/wledfx/build.sh            # this machine: linux-x64 / linux-arm64 / osx (universal) / win-x64 (MSYS2 MinGW64)
```

Output goes to `native/wledfx/out/<rid>/`, which `WledNative.Core` copies to `runtimes/<rid>/native/`. Without it the app
still runs and falls back to an approximate preview. CI builds it on each OS (`.github/workflows/ci.yml`).

## Updating WLED

```bash
git clone --depth 1 --branch vX.Y.Z https://github.com/wled/WLED.git /tmp/wled
python3 native/wledfx/prepare.py /tmp/wled
native/wledfx/build.sh && dotnet test
```

`prepare.py` copies the files and applies the stubs; if a stub no longer matches it stops with an error. New firmware
functions used by the effects may need a line in `shim/`.
