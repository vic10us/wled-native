// Desktop stand-in for wled.h: just what the effect engine (FX*.cpp, colors.cpp) needs.
#pragma once
#ifndef WLED_H
#define WLED_H
#define ESP32
#define CONFIG_IDF_TARGET_ESP32 1
#define WLED_DISABLE_ESPNOW
#define WLED_DISABLE_MQTT
#define WLED_DISABLE_INFRARED
#include <Arduino.h>
#include <limits.h>
#define SET_F(x)  (const char*)F(x)
#define RGBW32(r,g,b,w) (uint32_t((byte(w) << 24) | (byte(r) << 16) | (byte(g) << 8) | (byte(b))))
#define R(c) (byte((c) >> 16))
#define G(c) (byte((c) >> 8))
#define B(c) (byte(c))
#define W(c) (byte((c) >> 24))
#define WLED_NUM_PINS 50
#define strcat_P strcat
#include <time.h>
#include <vector>
#include "FastLED.h"
#include "const.h"
#include "fcn_declare.h"
#include "bus_manager.h"
#include "FX.h"

#define DEBUG_PRINT(x)
#define DEBUG_PRINTLN(x)
#define DEBUG_PRINTF(...)
#define DEBUG_PRINTF_P(...)
#define DEBUGFX_PRINT(x)
#define DEBUGFX_PRINTLN(x)
#define DEBUGFX_PRINTF(...)
#define DEBUGFX_PRINTF_P(...)

struct FakeFile { bool exists(const char*) { return false; } };
extern FakeFile WLED_FS;

extern byte briMultiplier;
extern std::vector<BusConfig> busConfigs;
extern uint8_t currentLedmap;
extern byte errorFlag;
extern bool fadeTransition;
extern bool gammaCorrectBri;
extern bool gammaCorrectCol;
extern byte interfaceUpdateCallMode;
extern byte lastRandomIndex;
extern time_t localTime;
extern bool modeBlending;
extern uint8_t randomPaletteChangeTime;
extern byte realtimeMode;
extern bool realtimeRespectLedMaps;
extern bool stateChanged;
extern byte analogClock12pixel;
extern time_t sunrise, sunset;
extern bool useAMPM;
extern bool useGlobalLedBuffer;
extern bool useHarmonicRandomPalette;
extern bool useParallelI2S;
extern WS2812FX strip;
// TimeLib subset for the clock/scrolling-text effects.
inline struct tm fx_tm(time_t t) {
  struct tm r;
#if defined(_WIN32)
  gmtime_s(&r, &t);
#else
  gmtime_r(&t, &r);
#endif
  return r;
}
inline int hour(time_t t)   { return fx_tm(t).tm_hour; }
inline int minute(time_t t) { return fx_tm(t).tm_min; }
inline int second(time_t t) { return fx_tm(t).tm_sec; }
inline int day(time_t t)    { return fx_tm(t).tm_mday; }
inline int month(time_t t)  { return fx_tm(t).tm_mon + 1; }
inline int year(time_t t)   { return fx_tm(t).tm_year + 1900; }
inline int weekday(time_t t){ return fx_tm(t).tm_wday + 1; }
inline const char* monthShortStr(int m) { static const char* n[] = {"","Jan","Feb","Mar","Apr","May","Jun","Jul","Aug","Sep","Oct","Nov","Dec"}; return n[m < 1 || m > 12 ? 0 : m]; }
void enumerateLedmaps();
#endif
