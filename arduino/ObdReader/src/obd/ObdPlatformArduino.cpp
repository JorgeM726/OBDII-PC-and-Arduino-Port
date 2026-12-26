#if defined(ARDUINO)

#include <Arduino.h>

#include "ObdPlatform.h"

namespace obd {

uint32_t platformMillis() { return millis(); }

void platformYield() { yield(); }

}  // namespace obd

#endif
