#include "Pids.h"

#include <stdio.h>
#include <string.h>

#include "Dtc.h"
#include "MonitorStatus.h"
#include "ResponseParser.h"

namespace obd {

void PidBitmap::clear() { memset(bits, 0, sizeof(bits)); }

void PidBitmap::set(uint8_t pid) { bits[pid >> 3] |= static_cast<uint8_t>(0x80 >> (pid & 7)); }

bool PidBitmap::has(uint8_t pid) const { return (bits[pid >> 3] & (0x80 >> (pid & 7))) != 0; }

size_t PidBitmap::count() const {
  size_t n = 0;
  for (int pid = 1; pid < 256; ++pid) {
    if (has(static_cast<uint8_t>(pid)) && pid % 0x20 != 0) ++n;
  }
  return n;
}

const PidInfo* pidInfo(uint8_t pid) {
  for (size_t i = 0; i < kPidTableCount; ++i) {
    if (kPidTable[i].pid == pid) return &kPidTable[i];
  }
  return nullptr;
}

namespace {

double word(const uint8_t* d) { return static_cast<double>((d[0] << 8) | d[1]); }
double pct(const uint8_t* d) { return d[0] * 100.0 / 255; }
double trim(const uint8_t* d) { return (d[0] - 128) * 100.0 / 128; }
double temp(const uint8_t* d) { return d[0] - 40.0; }

// Bytes que necesita cada PID (1 por defecto).
size_t requiredBytes(uint8_t pid) {
  switch (pid) {
    case 0x01:
    case 0xA6:
      return 4;
    case 0x02: case 0x0C: case 0x10: case 0x1F: case 0x21: case 0x22: case 0x23: case 0x31: case 0x32:
    case 0x3C: case 0x3D: case 0x3E: case 0x3F: case 0x42: case 0x43: case 0x44: case 0x4D:
    case 0x4E: case 0x59: case 0x5D: case 0x5E: case 0x63:
      return 2;
    default:
      return 1;
  }
}

// Devuelve true y escribe `value` si el PID es numérico.
bool formula(uint8_t pid, const uint8_t* d, double& value) {
  switch (pid) {
    case 0x04: case 0x11: case 0x2C: case 0x2E: case 0x2F: case 0x45: case 0x47: case 0x48:
    case 0x49: case 0x4A: case 0x4B: case 0x4C: case 0x52: case 0x5A: case 0x5B:
      value = pct(d); return true;
    case 0x05: case 0x0F: case 0x46: case 0x5C:
      value = temp(d); return true;
    case 0x06: case 0x07: case 0x08: case 0x09: case 0x2D:
      value = trim(d); return true;
    case 0x0A: value = d[0] * 3.0; return true;
    case 0x0B: case 0x0D: case 0x30: case 0x33: value = d[0]; return true;
    case 0x0C: value = word(d) / 4; return true;
    case 0x0E: value = d[0] / 2.0 - 64; return true;
    case 0x10: value = word(d) / 100; return true;
    case 0x14: case 0x15: case 0x16: case 0x17: case 0x18: case 0x19: case 0x1A: case 0x1B:
      value = d[0] / 200.0; return true;
    case 0x1F: case 0x21: case 0x31: case 0x4D: case 0x4E: case 0x63:
      value = word(d); return true;
    case 0x22: value = word(d) * 0.079; return true;
    case 0x23: case 0x59: value = word(d) * 10; return true;
    case 0x32: value = static_cast<int16_t>((d[0] << 8) | d[1]) / 4.0; return true;
    case 0x3C: case 0x3D: case 0x3E: case 0x3F: value = word(d) / 10 - 40; return true;
    case 0x42: value = word(d) / 1000; return true;
    case 0x43: value = word(d) * 100 / 255; return true;
    case 0x44: value = 2.0 * word(d) / 65536; return true;
    case 0x5D: value = word(d) / 128 - 210; return true;
    case 0x5E: value = word(d) / 20; return true;
    case 0x61: case 0x62: value = d[0] - 125.0; return true;
    case 0xA6:
      value = ((static_cast<uint32_t>(d[0]) << 24) | (static_cast<uint32_t>(d[1]) << 16) |
               (static_cast<uint32_t>(d[2]) << 8) | d[3]) / 10.0;
      return true;
    default:
      return false;
  }
}

const char* fuelSystemStatus(uint8_t a) {
  switch (a) {
    case 0: return "—";
    case 1: return "Lazo abierto (motor aún frío)";
    case 2: return "Lazo cerrado (usando sensor de oxígeno)";
    case 4: return "Lazo abierto (carga alta o desaceleración)";
    case 8: return "Lazo abierto (falla del sistema)";
    case 16: return "Lazo cerrado con falla en un sensor de oxígeno";
    default: return nullptr;
  }
}

const char* secondaryAir(uint8_t a) {
  switch (a) {
    case 1: return "Antes del catalizador";
    case 2: return "Después del catalizador";
    case 4: return "Desde la atmósfera / apagado";
    case 8: return "Bomba encendida para diagnóstico";
    default: return nullptr;
  }
}

const char* obdStandard(uint8_t a) {
  switch (a) {
    case 1: return "OBD-II (CARB, California)";
    case 2: return "OBD (EPA, federal EE. UU.)";
    case 3: return "OBD y OBD-II";
    case 4: return "OBD-I";
    case 5: return "No cumple con OBD";
    case 6: return "EOBD (Europa)";
    case 7: return "EOBD y OBD-II";
    case 8: return "EOBD y OBD";
    case 9: return "EOBD, OBD y OBD-II";
    case 10: return "JOBD (Japón)";
    case 11: return "JOBD y OBD-II";
    case 12: return "JOBD y EOBD";
    case 13: return "JOBD, EOBD y OBD-II";
    case 21: return "WWH-OBD";
    default: return nullptr;
  }
}

const char* fuelType(uint8_t a) {
  switch (a) {
    case 0: return "No disponible";
    case 1: return "Gasolina";
    case 2: return "Metanol";
    case 3: return "Etanol";
    case 4: return "Diésel";
    case 5: return "Gas LP";
    case 6: return "Gas natural comprimido";
    case 7: return "Propano";
    case 8: return "Eléctrico";
    case 9: return "Bi-combustible: gasolina";
    case 12: return "Bi-combustible: gas LP";
    case 13: return "Bi-combustible: gas natural";
    case 17: return "Híbrido gasolina";
    case 18: return "Híbrido etanol";
    case 19: return "Híbrido diésel";
    case 20: return "Híbrido eléctrico";
    case 21: return "Híbrido eléctrico y combustión";
    case 22: return "Híbrido regenerativo";
    case 23: return "Bi-combustible: diésel";
    default: return nullptr;
  }
}

void textOrCode(const char* text, uint8_t a, char* out, size_t capacity) {
  if (text != nullptr) {
    snprintf(out, capacity, "%s", text);
  } else {
    snprintf(out, capacity, "Código %u", static_cast<unsigned>(a));
  }
}

void o2Present(uint8_t a, char* out, size_t capacity) {
  size_t n = 0;
  out[0] = '\0';
  for (int i = 0; i < 8; ++i) {
    if (a & (1 << i)) {
      n += static_cast<size_t>(snprintf(out + n, capacity - n, "%sB%dS%d", n ? ", " : "", i < 4 ? 1 : 2, (i % 4) + 1));
      if (n >= capacity) break;
    }
  }
  if (n == 0) snprintf(out, capacity, "%s", "Ninguno");
}

// Devuelve true si el PID es de texto (y escribe el texto).
bool textPid(uint8_t pid, const uint8_t* d, char* out, size_t capacity) {
  switch (pid) {
    case 0x01: {
      MonitorStatus status;
      monitorStatusParse(d, 4, "", status);
      monitorStatusSummary(status, out, capacity);
      return true;
    }
    case 0x02: {
      char code[6] = "";
      if (d[0] != 0 || d[1] != 0) dtcDecode(d[0], d[1], code);
      snprintf(out, capacity, "%s", code[0] ? code : "Ninguno");
      return true;
    }
    case 0x03: textOrCode(fuelSystemStatus(d[0]), d[0], out, capacity); return true;
    case 0x12: textOrCode(secondaryAir(d[0]), d[0], out, capacity); return true;
    case 0x13: o2Present(d[0], out, capacity); return true;
    case 0x1C: textOrCode(obdStandard(d[0]), d[0], out, capacity); return true;
    case 0x51: textOrCode(fuelType(d[0]), d[0], out, capacity); return true;
    default: return false;
  }
}

}  // namespace

void pidDecode(uint8_t pid, const uint8_t* data, size_t length, const char* ecu, PidReading& out) {
  out.pid = pid;
  strncpy(out.ecu, ecu ? ecu : "", OBD_ECU_LEN - 1);
  out.ecu[OBD_ECU_LEN - 1] = '\0';
  out.hasValue = false;
  out.value = 0;
  out.text[0] = '\0';

  const PidInfo* info = pidInfo(pid);
  if (info == nullptr) {
    out.name = "(sin definición)";
    out.unit = "";
    out.decimals = -1;
    toHex(data, length, out.text, sizeof(out.text));
    return;
  }
  out.name = info->name;
  out.unit = info->unit;
  out.decimals = info->decimals;

  if (length < requiredBytes(pid)) {
    char hex[40];
    toHex(data, length, hex, sizeof(hex));
    snprintf(out.text, sizeof(out.text), "(respuesta incompleta: %s)", hex);
    return;
  }
  double value = 0;
  if (formula(pid, data, value)) {
    out.hasValue = true;
    out.value = value;
    return;
  }
  if (!textPid(pid, data, out.text, sizeof(out.text))) {
    toHex(data, length, out.text, sizeof(out.text));
  }
}

}  // namespace obd
