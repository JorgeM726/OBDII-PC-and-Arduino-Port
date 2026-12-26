#pragma once
// Tablas compartidas con la versión de PC. Las genera spec/generate.ps1 (SpecTables.cpp).

#include <stddef.h>
#include <stdint.h>

namespace obd {

struct DtcDescriptionEntry {
  const char* code;
  const char* text;
};

struct PidInfo {
  uint8_t pid;
  const char* name;
  const char* unit;
  int8_t decimals;  // -1 = PID de texto
};

extern const DtcDescriptionEntry kDtcDescriptions[];
extern const size_t kDtcDescriptionCount;

extern const PidInfo kPidTable[];
extern const size_t kPidTableCount;

// Variantes para la búsqueda profunda (spec/protocol-variants.csv, spec §3b).
struct ProtocolVariant {
  const char* id;
  uint8_t base;          // protocolo ELM (ATSPx)
  const char* commands;  // comandos AT separados por espacios
  const char* name;
};

extern const ProtocolVariant kProtocolVariants[];
extern const size_t kProtocolVariantCount;

}  // namespace obd
