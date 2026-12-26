#pragma once
// PID 01: luz MIL, número de códigos y monitores de readiness. Ver spec/PROTOCOL.md §9.

#include "ObdConfig.h"

namespace obd {

struct MonitorInfo {
  const char* name;
  bool available;
  bool complete;
};

struct MonitorStatus {
  char ecu[OBD_ECU_LEN];
  bool milOn;
  uint8_t dtcCount;
  bool compressionIgnition;  // true = diésel
  uint8_t monitorCount;
  MonitorInfo monitors[11];
};

// `data` son los 4 bytes A B C D que siguen a "41 01". Devuelve false si hay menos de 4.
bool monitorStatusParse(const uint8_t* data, size_t length, const char* ecu, MonitorStatus& out);

// "MIL ENCENDIDA, 2 código(s) confirmado(s)"
void monitorStatusSummary(const MonitorStatus& status, char* out, size_t capacity);

// "Chispa (gasolina)" o "Compresión (diésel)"
const char* monitorIgnitionType(const MonitorStatus& status);

}  // namespace obd
