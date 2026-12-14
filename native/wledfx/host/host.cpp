// Host side of the desktop WLED effect engine: firmware globals, stand-ins and a small C API.
#include "wled.h"

// ---- firmware globals the engine reads ----
uint32_t fx_now_ms = 0;
FakeSerial Serial;
FakeESP ESP;
FakeFile WLED_FS;
byte briMultiplier = 100;
std::vector<BusConfig> busConfigs;
uint8_t currentLedmap = 0;
byte errorFlag = 0;
bool fadeTransition = true;
bool gammaCorrectBri = false;
bool gammaCorrectCol = false; // screens apply their own gamma; LED gamma (2.8) would make previews dark and oversaturated
byte interfaceUpdateCallMode = 0;
byte lastRandomIndex = 0;
time_t localTime = 0;
bool modeBlending = true;
uint8_t randomPaletteChangeTime = 5;
byte realtimeMode = REALTIME_MODE_INACTIVE;
bool realtimeRespectLedMaps = true;
bool stateChanged = false;
byte analogClock12pixel = 0;
time_t sunrise = 0, sunset = 0;
bool useAMPM = false;
bool useGlobalLedBuffer = false;
bool useHarmonicRandomPalette = true;
bool useParallelI2S = false;
WS2812FX strip;

uint32_t get_millisecond_timer() { return fx_now_ms; }
byte scaledBri(byte in) { return in; }
void enumerateLedmaps() {}

// Deterministic PRNG so the same seed gives the same frames.
static uint64_t rng = 0x9E3779B97F4A7C15ull;
static uint32_t next32() { rng ^= rng << 13; rng ^= rng >> 7; rng ^= rng << 17; return (uint32_t)(rng >> 16); }
long random(long howbig) { return howbig <= 0 ? 0 : (long)(next32() % (uint32_t)howbig); }
long random(long lo, long hi) { return lo >= hi ? lo : lo + random(hi - lo); }
void randomSeed(unsigned long s) { rng = s ? s * 0x9E3779B97F4A7C15ull : 1; }

// ---- C API ----
// One engine per process (WLED keeps its strip in a global), so callers serialise access.

#if defined(_WIN32)
#define FX_API extern "C" __declspec(dllexport)
#else
#define FX_API extern "C" __attribute__((visibility("default")))
#endif

/// A segment as the app sends it; mirrors the fields of WLED's JSON segment object. All 32-bit for a simple ABI.
struct FxSegment {
  int32_t start, stop, startY, stopY, grouping, spacing, offset;
  int32_t on, opacity, mode, speed, intensity, palette;
  uint32_t col0, col1, col2;                 // 0xWWRRGGBB
  int32_t custom1, custom2, custom3, check1, check2, check3;
  int32_t reverse, mirror, reverseY, mirrorY, transpose, map1D2D, soundSim, freeze;
};

/// Sets up one strip (height 1) or a width x height matrix. Returns the LED count.
FX_API int fx_init(int width, int height, unsigned seed)
{
  randomSeed(seed);
  random16_set_seed((uint16_t)seed);
  BusManager::removeAll();
  busConfigs.clear();
  int count = width * (height > 1 ? height : 1);
  uint8_t pins[5] = {2, 255, 255, 255, 255};
  busConfigs.push_back(BusConfig(TYPE_WS2812_RGB, pins, 0, count));
  strip.isMatrix = height > 1;
  strip.panel.clear();
  if (height > 1) {
    strip.panels = 1;
    WS2812FX::Panel p;
    p.width = width; p.height = height;
    strip.panel.push_back(p);
  }
  strip.finalizeInit(); // also sets the strip/matrix size (see deserializeMap in prepare.py)
  strip.resetSegments();
  strip.setBrightness(255, true);
  strip.setTransition(0);
  return strip.getLengthTotal();
}

FX_API int fx_mode_count() { return strip.getModeCount(); }
/// Effect metadata string ("Name@sliders;colors;palette;flags;defaults") for an effect id.
FX_API const char* fx_mode_data(int id) { return strip.getModeData(id); }

/// Master brightness, power and crossfade time.
FX_API void fx_set_master(int on, int brightness, int transitionMs)
{
  strip.setTransition((uint16_t)std::max(0, transitionMs));
  strip.setBrightness(on ? (uint8_t)brightness : 0, true);
}

/// Replaces the segment list. Unchanged geometry keeps each effect's running state.
FX_API void fx_set_segments(const FxSegment* segs, int count)
{
  if (count < 1) return;
  for (int i = 0; i < count; i++) {
    const FxSegment& s = segs[i];
    bool exists = i < strip.getSegmentsNum();
    Segment* cur = exists ? &strip.getSegment(i) : nullptr;
    bool same = cur && cur->start == s.start && cur->stop == s.stop && cur->grouping == s.grouping && cur->spacing == s.spacing
             && cur->startY == s.startY && cur->stopY == s.stopY;
    if (!same) strip.setSegment(i, s.start, s.stop, std::max(1, s.grouping), s.spacing, s.offset, s.startY, s.stopY);
    if (i >= strip.getSegmentsNum()) break;
    Segment& seg = strip.getSegment(i);
    seg.setOption(SEG_OPTION_ON, s.on != 0);
    seg.setOpacity((uint8_t)s.opacity);
    seg.setOption(SEG_OPTION_REVERSED, s.reverse != 0);
    seg.setOption(SEG_OPTION_MIRROR, s.mirror != 0);
    seg.setOption(SEG_OPTION_REVERSED_Y, s.reverseY != 0);
    seg.setOption(SEG_OPTION_MIRROR_Y, s.mirrorY != 0);
    seg.setOption(SEG_OPTION_TRANSPOSED, s.transpose != 0);
    seg.setOption(SEG_OPTION_FREEZE, s.freeze != 0);
    seg.map1D2D = s.map1D2D & 7;
    seg.soundSim = s.soundSim & 3;
    seg.setColor(0, s.col0); seg.setColor(1, s.col1); seg.setColor(2, s.col2);
    if (seg.mode != s.mode) seg.setMode((uint8_t)s.mode);
    seg.speed = (uint8_t)s.speed;
    seg.intensity = (uint8_t)s.intensity;
    seg.custom1 = (uint8_t)s.custom1; seg.custom2 = (uint8_t)s.custom2; seg.custom3 = (uint8_t)s.custom3;
    seg.check1 = s.check1 != 0; seg.check2 = s.check2 != 0; seg.check3 = s.check3 != 0;
    seg.setPalette((uint8_t)s.palette);
  }
  // Drop segments the app no longer has.
  for (int i = strip.getSegmentsNum() - 1; i >= count && i > 0; i--) strip.setSegment(i, 0, 0);
  strip.purgeSegments();
}

/// Advances to now_ms, runs the effects and copies the LEDs (0x00RRGGBB, brightness applied) into out. Returns the LED count.
FX_API int fx_render(uint32_t now_ms, uint32_t* out, int max)
{
  fx_now_ms = now_ms;
  strip.service();
  uint32_t bri = BusManager::bri();
  int n = 0;
  for (auto* b : BusManager::buses())
    for (uint32_t c : b->_px) {
      if (n >= max) return n;
      uint32_t r = ((c >> 16) & 255) * bri / 255, g = ((c >> 8) & 255) * bri / 255, bl = (c & 255) * bri / 255;
      out[n++] = (r << 16) | (g << 8) | bl;
    }
  return n;
}

// FastLED's 2D helpers call a user-supplied XY(); WLED's own 2D code doesn't rely on it.
uint16_t XY(uint8_t x, uint8_t y) { return (uint16_t)(y * Segment::maxWidth + x); }

/// Bytes of effect memory in use (WLED caps it; a leak would eventually starve effects). For diagnostics and tests.
FX_API int fx_used_data() { return Segment::getUsedSegmentData(); }
FX_API int fx_segment_count() { return strip.getSegmentsNum(); }
