#pragma once
// Extracción de resultados desde mensajes ya parseados (lógica pura, verificada con spec/test-vectors).

#include "Dtc.h"
#include "ResponseParser.h"

namespace obd {

// Códigos de una respuesta a 03 / 07 / 0A (spec §7). Devuelve cuántos se escribieron en `out`.
size_t extractDtcs(const ObdMessage* messages, size_t count, uint8_t service, DtcKind kind, bool isCan, Dtc* out,
                   size_t maxOut);

// VIN de una respuesta a 0902 (spec §8). Devuelve false si no hay VIN.
bool extractVin(const ObdMessage* messages, size_t count, bool isCan, char* out, size_t capacity);

}  // namespace obd
