// Minimal Arduino core for running WLED's effect engine on a desktop.
#pragma once
#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <math.h>
#include <algorithm>
#include <string>

typedef uint8_t byte;
typedef bool boolean;

#define PROGMEM
#define PSTR(s) (s)
#define F(s) (s)
#define FPSTR(s) (s)
#define pgm_read_byte(a)  (*(const uint8_t*)(a))
#define pgm_read_byte_near(a) (*(const uint8_t*)(a))
#define pgm_read_word(a)  (*(a))
#define pgm_read_dword(a) (*(a))  // keeps pointer width on 64-bit hosts (WLED stores palette pointers this way)
#define pgm_read_ptr(a)   (*(void* const*)(a))
#define strlen_P strlen
#define strncpy_P strncpy
#define strcpy_P strcpy
#define strcmp_P strcmp
#define strncmp_P strncmp
#define strstr_P strstr
#define strchr_P strchr
#define memcpy_P memcpy
#define sprintf_P sprintf
#define snprintf_P snprintf
#define IRAM_ATTR

#if defined(_WIN32)
// BSD string copy (glibc 2.38+ and macOS have it; MinGW doesn't).
inline size_t strlcpy(char* dst, const char* src, size_t size) {
  size_t len = strlen(src);
  if (size) { size_t n = len < size - 1 ? len : size - 1; memcpy(dst, src, n); dst[n] = 0; }
  return len;
}
#endif
#define ICACHE_RAM_ATTR

#ifndef PI
#define PI 3.1415926535897932384626433832795
#endif
#define HALF_PI 1.5707963267948966192313216916398
#define TWO_PI 6.283185307179586476925286766559
#ifndef M_TWOPI
#define M_TWOPI 6.283185307179586476925286766559
#endif
#define radians(deg) ((deg)*DEG_TO_RAD)
#define degrees(rad) ((rad)*RAD_TO_DEG)
#define DEG_TO_RAD 0.017453292519943295769236907684886
#define RAD_TO_DEG 57.295779513082320876798154814105

using std::min;
using std::max;
template<class T, class L, class H> inline T constrain(T x, L lo, H hi) { return x < (T)lo ? (T)lo : (x > (T)hi ? (T)hi : x); }
inline long map(long x, long in_min, long in_max, long out_min, long out_max) {
  if (in_max == in_min) return out_min;
  return (x - in_min) * (out_max - out_min) / (in_max - in_min) + out_min;
}
#define sq(x) ((x)*(x))
#define lowByte(w) ((uint8_t) ((w) & 0xff))
#define highByte(w) ((uint8_t) ((w) >> 8))
#define bitRead(value, bit) (((value) >> (bit)) & 0x01)
#define bitSet(value, bit) ((value) |= (1UL << (bit)))
#define bitClear(value, bit) ((value) &= ~(1UL << (bit)))
#define bitWrite(value, bit, bitvalue) ((bitvalue) ? bitSet(value, bit) : bitClear(value, bit))

// Time is set by the host so frames are deterministic.
extern uint32_t fx_now_ms;
inline uint32_t millis() { return fx_now_ms; }
inline uint32_t micros() { return fx_now_ms * 1000u; }
inline void delay(uint32_t) {}
inline void yield() {}

long random(long howbig);
long random(long howsmall, long howbig);
void randomSeed(unsigned long seed);
inline uint32_t esp_random() { return (uint32_t)random(0x7fffffffL) ^ ((uint32_t)random(0x7fffffffL) << 1); }
inline uint32_t hw_random() { return esp_random(); }

struct FakeSerial {
  template<class... A> int printf(const char*, A...) { return 0; }
  template<class T> size_t print(T) { return 0; }
  template<class T> size_t println(T) { return 0; }
  size_t println() { return 0; }
};
extern FakeSerial Serial;

struct FakeESP { uint32_t getFreeHeap() { return 1u << 20; } uint32_t getMaxAllocHeap() { return 1u << 20; } };
extern FakeESP ESP;

class String : public std::string {
public:
  using std::string::string;
  String() {}
  String(const std::string& s) : std::string(s) {}
  String(int v) : std::string(std::to_string(v)) {}
  const char* c_str() const { return std::string::c_str(); }
  int indexOf(char c, unsigned from = 0) const { auto p = find(c, from); return p == npos ? -1 : (int)p; }
  int indexOf(const char* t, unsigned from = 0) const { auto p = find(t, from); return p == npos ? -1 : (int)p; }
  String substring(unsigned a) const { return a >= size() ? String() : String(substr(a)); }
  String substring(unsigned a, unsigned b) const { if (b > size()) b = size(); return a >= b ? String() : String(substr(a, b - a)); }
  char charAt(unsigned i) const { return i < size() ? (*this)[i] : 0; }
  long toInt() const { return atol(c_str()); }
};
