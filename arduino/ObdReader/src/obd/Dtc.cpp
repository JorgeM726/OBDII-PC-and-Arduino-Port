#include "Dtc.h"

#include <ctype.h>
#include <stdio.h>
#include <string.h>

#include "SpecTables.h"

namespace obd {

namespace {

const char kSystems[] = {'P', 'C', 'B', 'U'};

bool equalsIgnoreCase(const char* a, const char* b) {
  while (*a && *b) {
    if (toupper(static_cast<unsigned char>(*a)) != toupper(static_cast<unsigned char>(*b))) return false;
    ++a;
    ++b;
  }
  return *a == *b;
}

}  // namespace

void dtcDecode(uint8_t a, uint8_t b, char* out) {
  static const char kHex[] = "0123456789ABCDEF";
  out[0] = kSystems[a >> 6];
  out[1] = static_cast<char>('0' + ((a >> 4) & 0x03));
  out[2] = kHex[a & 0x0F];
  out[3] = kHex[b >> 4];
  out[4] = kHex[b & 0x0F];
  out[5] = '\0';
}

bool dtcEncode(const char* code, uint8_t& a, uint8_t& b) {
  if (code == nullptr || strlen(code) != 5) return false;
  int system = -1;
  for (int i = 0; i < 4; ++i) {
    if (toupper(static_cast<unsigned char>(code[0])) == kSystems[i]) system = i;
  }
  if (system < 0 || code[1] < '0' || code[1] > '3') return false;
  unsigned int d2 = 0;
  unsigned int rest = 0;
  char tmp[2] = {code[2], '\0'};
  if (sscanf(tmp, "%x", &d2) != 1 || sscanf(code + 3, "%2x", &rest) != 1) return false;
  a = static_cast<uint8_t>((system << 6) | ((code[1] - '0') << 4) | d2);
  b = static_cast<uint8_t>(rest);
  return true;
}

const char* dtcTableDescription(const char* code) {
  for (size_t i = 0; i < kDtcDescriptionCount; ++i) {
    if (equalsIgnoreCase(kDtcDescriptions[i].code, code)) return kDtcDescriptions[i].text;
  }
  return nullptr;
}

void dtcCategory(const char* code, char* out, size_t capacity) {
  if (code == nullptr || strlen(code) != 5) {
    snprintf(out, capacity, "%s", "Código no estándar");
    return;
  }
  char letter = static_cast<char>(toupper(static_cast<unsigned char>(code[0])));
  const char* system = letter == 'P'   ? "Tren motriz"
                       : letter == 'C' ? "Chasis"
                       : letter == 'B' ? "Carrocería"
                       : letter == 'U' ? "Red / comunicación"
                                       : "Sistema desconocido";
  const char* scope;
  switch (code[1]) {
    case '0': scope = "genérico (SAE)"; break;
    case '1': scope = "específico del fabricante"; break;
    case '2': scope = letter == 'P' ? "genérico (SAE)" : "específico del fabricante"; break;
    case '3': scope = letter == 'P' ? "fabricante / reservado" : "reservado"; break;
    default: scope = "alcance desconocido"; break;
  }
  const char* subsystem = "";
  if (letter == 'P' && (code[1] == '0' || code[1] == '1' || code[1] == '2')) {
    switch (toupper(static_cast<unsigned char>(code[2]))) {
      case '0': subsystem = "aire/combustible y emisiones"; break;
      case '1':
      case '2': subsystem = "medición de aire y combustible"; break;
      case '3': subsystem = "encendido / fallas de combustión"; break;
      case '4': subsystem = "controles auxiliares de emisiones"; break;
      case '5': subsystem = "velocidad, ralentí y entradas auxiliares"; break;
      case '6': subsystem = "computadora y circuitos de salida"; break;
      case '7':
      case '8':
      case '9': subsystem = "transmisión"; break;
      case 'A':
      case 'B':
      case 'C': subsystem = "propulsión híbrida"; break;
      default: break;
    }
  }
  if (*subsystem) {
    snprintf(out, capacity, "%s, %s – %s (sin descripción específica)", system, scope, subsystem);
  } else {
    snprintf(out, capacity, "%s, %s (sin descripción específica)", system, scope);
  }
}

void dtcDescribe(const char* code, char* out, size_t capacity) {
  const char* text = dtcTableDescription(code);
  if (text != nullptr) {
    snprintf(out, capacity, "%s", text);
  } else {
    dtcCategory(code, out, capacity);
  }
}

const char* dtcKindName(DtcKind kind) {
  switch (kind) {
    case DtcKind::Confirmed: return "Confirmado";
    case DtcKind::Pending: return "Pendiente";
    case DtcKind::Permanent: return "Permanente";
  }
  return "?";
}

}  // namespace obd
