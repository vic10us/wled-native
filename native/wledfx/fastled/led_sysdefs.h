// Desktop replacement for FastLED's platform detection.
#ifndef __INC_LED_SYSDEFS_H
#define __INC_LED_SYSDEFS_H
#include "fastled_config.h"
#define FASTLED_NAMESPACE_BEGIN
#define FASTLED_NAMESPACE_END
#define FASTLED_USING_NAMESPACE
#ifndef F_CPU
#define F_CPU 240000000
#endif
#define CLKS_PER_US (F_CPU/1000000)
#define FASTLED_ALLOW_INTERRUPTS 1
#include <Arduino.h>
#endif
