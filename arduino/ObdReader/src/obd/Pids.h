#pragma once
// PIDs del modo 01 (SAE J1979). Nombres y unidades: spec/pids.csv. Ver spec/PROTOCOL.md §6.

#include "ObdConfig.h"
#include "SpecTables.h"

namespace obd {

struct PidReading {
  uint8_t pid;
  char ecu[OBD_ECU_LEN];
  const char* name;   // de la tabla compartida ("(sin definición)" si el PID no está)
  const char* unit;
  int8_t decimals;    // decimales sugeridos para mostrar el valor; -1 = PID de texto
  bool hasValue;      // true si `value` es numérico
  double value;
  char text[64];      // texto de los PIDs descriptivos, o hex si no hay definición / faltan bytes
};

// Bitmap de 256 PIDs (resultado de 0100, 0120, …).
struct PidBitmap {
  uint8_t bits[32];
  void clear();
  void set(uint8_t pid);
  bool has(uint8_t pid) const;
  size_t count() const;
};

const PidInfo* pidInfo(uint8_t pid);

// Decodifica los bytes que siguen a "41 PP". Nunca falla: si faltan bytes, hasValue = false.
void pidDecode(uint8_t pid, const uint8_t* data, size_t length, const char* ecu, PidReading& out);

}  // namespace obd
