// One in-memory "bus" standing in for WLED's LED outputs; the host reads pixels from it.
#pragma once
#include <vector>
#include <stdint.h>
#include "const.h"

struct BusConfig {
  uint8_t type = 22; uint16_t count = 0; uint16_t start = 0; uint8_t colorOrder = 0; bool reversed = false; uint8_t skipAmount = 0;
  bool refreshReq = false; uint8_t autoWhite = 0; uint8_t pins[5] = {255,255,255,255,255}; uint16_t frequency = 0; bool doubleBuffer = false;
  uint8_t milliAmpsPerLed = 55; uint16_t milliAmpsMax = 0;
  BusConfig(uint8_t busType, uint8_t* ppins, uint16_t pstart, uint16_t len = 1, uint8_t pcolorOrder = 0, bool rev = false, uint8_t skip = 0,
            uint8_t aw = 0, uint16_t clock_kHz = 0, bool dblBfr = false, uint8_t maPerLed = 55, uint16_t maMax = 0)
    : type(busType), count(len), start(pstart), colorOrder(pcolorOrder), reversed(rev), skipAmount(skip), autoWhite(aw), frequency(clock_kHz), doubleBuffer(dblBfr) {}
  size_t memUsage(unsigned = 0) const { return count * 4; }
};

class Bus {
public:
  Bus(uint16_t start, uint16_t len) : _start(start), _px(len, 0) {}
  uint16_t getStart() const { return _start; }
  uint16_t getLength() const { return (uint16_t)_px.size(); }
  bool isOk() const { return true; }
  bool hasRGB() const { return true; }
  bool hasWhite() const { return false; }
  bool hasCCT() const { return false; }
  bool isVirtual() const { return false; }
  bool isPWM() const { return false; }
  bool isOffRefreshRequired() const { return false; }
  uint8_t getAutoWhiteMode() const { return 0; }
  uint8_t getNumberOfPins() const { return 1; }
  void begin() {}
  static bool isDigital(uint8_t) { return true; }
  static bool is2Pin(uint8_t) { return false; }
  static bool isOnOff(uint8_t) { return false; }
  static bool isPWM(uint8_t) { return false; }
  static constexpr uint8_t getNumberOfPins(uint8_t) { return 1; }
  static uint8_t getGlobalAWMode() { return AW_GLOBAL_DISABLED; }
  uint16_t _start;
  std::vector<uint32_t> _px;
};

class BusManager {
public:
  static int add(const BusConfig& c) { buses().push_back(new Bus(c.start, c.count)); return (int)buses().size() - 1; }
  static uint8_t getNumBusses() { return (uint8_t)buses().size(); }
  static Bus* getBus(uint8_t i) { return i < buses().size() ? buses()[i] : nullptr; }
  static void setPixelColor(unsigned pix, uint32_t c) { for (auto* b : buses()) if (pix >= b->_start && pix < b->_start + b->_px.size()) b->_px[pix - b->_start] = c; }
  static uint32_t getPixelColor(unsigned pix) { for (auto* b : buses()) if (pix >= b->_start && pix < b->_start + b->_px.size()) return b->_px[pix - b->_start]; return 0; }
  static void setBrightness(uint8_t b) { bri() = b; }
  static uint8_t& bri() { static uint8_t v = 255; return v; }
  static void show() {}
  static bool canAllShow() { return true; }
  static void useParallelOutput() {}
  static size_t memUsage() { return 0; }
  static void setSegmentCCT(int16_t, bool = false) {}
  static int16_t getSegmentCCT() { return -1; }
  static void removeAll() { for (auto* b : buses()) delete b; buses().clear(); }
  static std::vector<Bus*>& buses() { static std::vector<Bus*> v; return v; }
};

struct PinManager {
  static bool isPinAllocated(uint8_t, uint8_t = 0) { return false; }
  static bool isPinOk(uint8_t, bool = true) { return true; }
};
