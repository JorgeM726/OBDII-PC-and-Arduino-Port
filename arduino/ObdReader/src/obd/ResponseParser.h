#pragma once
// Convierte las líneas del ELM327 (ATH1) en mensajes por ECU y reensambla ISO-TP.
// Ver spec/PROTOCOL.md §4.

#include "ObdConfig.h"
#include "Protocols.h"

namespace obd {

struct ObdMessage {
  char ecu[OBD_ECU_LEN];             // "7E8", "18DAF110", "10" (J1850/KWP) o "" (sin cabecera)
  uint8_t length;
  uint8_t payload[OBD_MAX_PAYLOAD];  // empieza en el byte de servicio (p. ej. 0x41)
};

// `lines` son `lineCount` cadenas terminadas en '\0' una tras otra (formato de Elm327::lines()).
// Devuelve cuántos mensajes se escribieron en `out`.
size_t parseResponse(const char* lines, size_t lineCount, ProtocolFamily family, ObdMessage* out, size_t maxOut);

bool isHexLine(const char* line);

// Hex en mayúsculas sin separadores ("410C1AF8"). Devuelve la longitud escrita.
size_t toHex(const uint8_t* data, size_t length, char* out, size_t capacity);

// Convierte "1AF8" en bytes. Devuelve la cantidad de bytes o -1 si no es hex válido.
int fromHex(const char* hex, uint8_t* out, size_t capacity);

}  // namespace obd
