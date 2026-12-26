#include "MonitorStatus.h"

#include <stdio.h>
#include <string.h>

namespace obd {

namespace {

const char* const kSparkMonitors[8] = {
    "Catalizador",
    "Catalizador calentado",
    "Sistema evaporativo (EVAP)",
    "Aire secundario",
    "Refrigerante del A/C",
    "Sensor de oxígeno",
    "Calentador del sensor de oxígeno",
    "EGR / VVT",
};

const char* const kCompressionMonitors[8] = {
    "Catalizador NMHC",
    "NOx / SCR",
    nullptr,
    "Presión de sobrealimentación (turbo)",
    nullptr,
    "Sensor de gases de escape",
    "Filtro de partículas (DPF)",
    "EGR / VVT",
};

}  // namespace

bool monitorStatusParse(const uint8_t* data, size_t length, const char* ecu, MonitorStatus& out) {
  memset(&out, 0, sizeof(out));
  strncpy(out.ecu, ecu ? ecu : "", OBD_ECU_LEN - 1);
  if (length < 4) return false;
  uint8_t a = data[0], b = data[1], c = data[2], d = data[3];
  out.milOn = (a & 0x80) != 0;
  out.dtcCount = a & 0x7F;
  out.compressionIgnition = (b & 0x08) != 0;

  // Byte B: bits 0-2 = disponible, bits 4-6 = incompleto.
  out.monitors[out.monitorCount++] = {"Fallas de combustión (misfire)", (b & 0x01) != 0, (b & 0x10) == 0};
  out.monitors[out.monitorCount++] = {"Sistema de combustible", (b & 0x02) != 0, (b & 0x20) == 0};
  out.monitors[out.monitorCount++] = {"Componentes integrales", (b & 0x04) != 0, (b & 0x40) == 0};

  // Byte C = disponible, byte D = incompleto.
  const char* const* names = out.compressionIgnition ? kCompressionMonitors : kSparkMonitors;
  for (int i = 0; i < 8; ++i) {
    if (names[i] == nullptr) continue;
    out.monitors[out.monitorCount++] = {names[i], (c & (1 << i)) != 0, (d & (1 << i)) == 0};
  }
  return true;
}

void monitorStatusSummary(const MonitorStatus& status, char* out, size_t capacity) {
  snprintf(out, capacity, "MIL %s, %u código(s) confirmado(s)", status.milOn ? "ENCENDIDA" : "apagada",
           static_cast<unsigned>(status.dtcCount));
}

const char* monitorIgnitionType(const MonitorStatus& status) {
  return status.compressionIgnition ? "Compresión (diésel)" : "Chispa (gasolina)";
}

}  // namespace obd
