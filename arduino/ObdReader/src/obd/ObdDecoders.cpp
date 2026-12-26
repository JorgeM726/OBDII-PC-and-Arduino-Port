#include "ObdDecoders.h"

#include <string.h>

namespace obd {

namespace {

// ¿Es la primera vez que aparece la ECU del mensaje `index`? (para agrupar en orden de aparición)
bool firstOccurrence(const ObdMessage* messages, size_t index, bool (*match)(const ObdMessage&, const void*),
                     const void* ctx) {
  for (size_t i = 0; i < index; ++i) {
    if (match(messages[i], ctx) && strcmp(messages[i].ecu, messages[index].ecu) == 0) return false;
  }
  return true;
}

struct ServiceCtx {
  uint8_t response;
  uint8_t minLength;
};

bool matchService(const ObdMessage& m, const void* ctx) {
  const ServiceCtx* s = static_cast<const ServiceCtx*>(ctx);
  return m.length >= s->minLength && m.payload[0] == s->response;
}

bool matchVin(const ObdMessage& m, const void*) { return m.length >= 3 && m.payload[0] == 0x49 && m.payload[1] == 0x02; }

}  // namespace

size_t extractDtcs(const ObdMessage* messages, size_t count, uint8_t service, DtcKind kind, bool isCan, Dtc* out,
                   size_t maxOut) {
  ServiceCtx ctx{static_cast<uint8_t>(service + 0x40), 1};
  size_t written = 0;
  for (size_t g = 0; g < count; ++g) {
    if (!matchService(messages[g], &ctx) || !firstOccurrence(messages, g, matchService, &ctx)) continue;
    const char* ecu = messages[g].ecu;
    // CAN (o sin cabecera): 4X <cantidad> <pares…>; J1850/KWP: 4X <pares…>.
    size_t skip = (isCan || ecu[0] == '\0') ? 2 : 1;

    uint8_t bytes[OBD_MAX_PAYLOAD * 4];
    size_t n = 0;
    for (size_t i = g; i < count; ++i) {
      const ObdMessage& m = messages[i];
      if (!matchService(m, &ctx) || strcmp(m.ecu, ecu) != 0) continue;
      for (size_t j = skip; j < m.length && n < sizeof(bytes); ++j) bytes[n++] = m.payload[j];
    }

    for (size_t i = 0; i + 1 < n; i += 2) {
      if (bytes[i] == 0 && bytes[i + 1] == 0) continue;
      char code[6];
      dtcDecode(bytes[i], bytes[i + 1], code);
      bool duplicate = false;
      for (size_t k = 0; k < written; ++k) {
        if (strcmp(out[k].code, code) == 0 && strcmp(out[k].ecu, ecu) == 0) duplicate = true;
      }
      if (duplicate || written >= maxOut) continue;
      Dtc& d = out[written++];
      memcpy(d.code, code, sizeof(d.code));
      strncpy(d.ecu, ecu, OBD_ECU_LEN - 1);
      d.ecu[OBD_ECU_LEN - 1] = '\0';
      d.kind = kind;
    }
  }
  return written;
}

bool extractVin(const ObdMessage* messages, size_t count, bool isCan, char* out, size_t capacity) {
  if (capacity == 0) return false;
  out[0] = '\0';
  for (size_t g = 0; g < count; ++g) {
    if (!matchVin(messages[g], nullptr) || !firstOccurrence(messages, g, matchVin, nullptr)) continue;
    const char* ecu = messages[g].ecu;

    // Índices de los mensajes de esta ECU; en J1850/KWP se ordenan por el número de línea (byte 2).
    size_t idx[OBD_MAX_MESSAGES];
    size_t n = 0;
    for (size_t i = g; i < count && n < OBD_MAX_MESSAGES; ++i) {
      if (matchVin(messages[i], nullptr) && strcmp(messages[i].ecu, ecu) == 0) idx[n++] = i;
    }
    if (!isCan) {
      for (size_t i = 1; i < n; ++i) {  // inserción: estable, como OrderBy en C#
        size_t key = idx[i];
        size_t j = i;
        while (j > 0 && messages[idx[j - 1]].payload[2] > messages[key].payload[2]) {
          idx[j] = idx[j - 1];
          --j;
        }
        idx[j] = key;
      }
    }

    char vin[OBD_MAX_PAYLOAD * 2];
    size_t len = 0;
    for (size_t k = 0; k < n; ++k) {
      const ObdMessage& m = messages[idx[k]];
      for (size_t j = 3; j < m.length && len < sizeof(vin) - 1; ++j) {
        if (m.payload[j] >= 0x20 && m.payload[j] < 0x7F) vin[len++] = static_cast<char>(m.payload[j]);
      }
    }
    // Recortar espacios en los extremos.
    size_t start = 0;
    while (start < len && vin[start] == ' ') ++start;
    while (len > start && vin[len - 1] == ' ') --len;
    size_t size = len - start;
    if (size == 0) continue;
    if (size >= 17) {
      start = len - 17;
      size = 17;
    }
    if (size >= capacity) size = capacity - 1;
    memcpy(out, vin + start, size);
    out[size] = '\0';
    return true;
  }
  return false;
}

}  // namespace obd
