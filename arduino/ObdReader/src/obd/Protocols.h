#pragma once
// Protocolos nativos del ELM327 (ATSPx). Ver spec/PROTOCOL.md §3.

#include <stddef.h>
#include <stdint.h>

namespace obd {

enum class ProtocolFamily : uint8_t {
  Unknown,
  J1850,   // SAE J1850 PWM/VPW: cabecera de 3 bytes + datos + checksum
  IsoKwp,  // ISO 9141-2 / ISO 14230-4: cabecera de 3 bytes + datos + checksum
  Can11,   // ISO 15765-4, identificadores de 11 bits (7E8)
  Can29,   // ISO 15765-4, identificadores de 29 bits (18DAF110)
};

const char* protocolName(uint8_t number);
ProtocolFamily protocolFamily(uint8_t number);
bool isCanFamily(ProtocolFamily family);

// Orden de búsqueda cuando ATSP0 no encuentra nada: 6, 8, 7, 9, 5, 4, 3, 2, 1.
extern const uint8_t kProtocolSearchOrder[];
extern const size_t kProtocolSearchOrderCount;

// Interpreta la respuesta de ATDPN ("A6" -> 6, "6" -> 6, "A"/"A0" -> 0).
uint8_t parseDpn(const char* response);

// Variantes de la búsqueda profunda (spec §3b). Tabla generada: kProtocolVariants en SpecTables.h.
struct ProtocolVariant;
const ProtocolVariant* findProtocolVariant(const char* id);

// Secuencia completa "ATSP5 ATSH8110F1 ATWM8110F13E". Devuelve la longitud escrita.
size_t protocolVariantSequence(const ProtocolVariant& variant, char* out, size_t capacity);

// Copia en `out` el comando número `index` (0 = ATSPx). Devuelve false si no existe.
bool protocolVariantCommand(const ProtocolVariant& variant, size_t index, char* out, size_t capacity);

}  // namespace obd
