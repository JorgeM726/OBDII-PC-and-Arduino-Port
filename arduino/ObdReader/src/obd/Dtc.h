#pragma once
// Códigos de falla: decodificación SAE J2012 y descripciones. Ver spec/PROTOCOL.md §7.

#include "ObdConfig.h"

namespace obd {

enum class DtcKind : uint8_t {
  Confirmed,  // modo 03 (encienden la MIL)
  Pending,    // modo 07
  Permanent,  // modo 0A (no se borran con 04)
};

struct Dtc {
  char code[6];  // "P0301"
  char ecu[OBD_ECU_LEN];
  DtcKind kind;
};

// 2 bytes -> "P0133". `out` debe tener al menos 6 bytes.
void dtcDecode(uint8_t a, uint8_t b, char* out);

// "P0133" -> 2 bytes. Devuelve false si el formato no es válido.
bool dtcEncode(const char* code, uint8_t& a, uint8_t& b);

// Descripción en español: de la tabla compartida o, si no está, la categoría estándar.
void dtcDescribe(const char* code, char* out, size_t capacity);

// Solo la categoría ("Tren motriz, genérico (SAE) – encendido / …").
void dtcCategory(const char* code, char* out, size_t capacity);

// nullptr si el código no está en la tabla.
const char* dtcTableDescription(const char* code);

const char* dtcKindName(DtcKind kind);

}  // namespace obd
