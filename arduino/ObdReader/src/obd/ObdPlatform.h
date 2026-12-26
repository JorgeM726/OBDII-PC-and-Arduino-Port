#pragma once
// Servicios mínimos de la plataforma. En Arduino los implementa ObdPlatformArduino.cpp;
// en las pruebas de PC los implementa tests/host/test_main.cpp.

#include <stdint.h>

namespace obd {

uint32_t platformMillis();
void platformYield();

}  // namespace obd
