#include "ResponseParser.h"

#include <ctype.h>
#include <string.h>

namespace obd {

namespace {

const size_t kMaxLineBytes = 40;
const size_t kMaxCompact = 2 * kMaxLineBytes + 8;

int hexValue(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  if (c >= 'A' && c <= 'F') return c - 'A' + 10;
  if (c >= 'a' && c <= 'f') return c - 'a' + 10;
  return -1;
}

struct Pending {
  bool used;
  char ecu[OBD_ECU_LEN];
  uint16_t total;
  uint16_t have;
  uint8_t data[OBD_MAX_PAYLOAD];
};

void addMessage(const char* ecu, const uint8_t* data, size_t length, ObdMessage* out, size_t maxOut, size_t& count) {
  if (count >= maxOut) return;
  ObdMessage& m = out[count++];
  strncpy(m.ecu, ecu, OBD_ECU_LEN - 1);
  m.ecu[OBD_ECU_LEN - 1] = '\0';
  if (length > OBD_MAX_PAYLOAD) length = OBD_MAX_PAYLOAD;
  m.length = static_cast<uint8_t>(length);
  memcpy(m.payload, data, length);
}

// Separa cabecera y datos según la familia. Equivale a ResponseParser.TrySplit en C#.
bool trySplit(const char* line, ProtocolFamily family, char* ecu, uint8_t* data, size_t& dataLength) {
  size_t headerChars = 0;
  switch (family) {
    case ProtocolFamily::Can11: headerChars = 3; break;
    case ProtocolFamily::Can29: headerChars = 8; break;
    case ProtocolFamily::J1850:
    case ProtocolFamily::IsoKwp: headerChars = 6; break;
    default: return false;
  }

  if (strchr(line, ' ') != nullptr) {
    bool first = true;
    const char* p = line;
    while (*p) {
      while (*p == ' ') ++p;
      if (!*p) break;
      const char* start = p;
      while (*p && *p != ' ') ++p;
      size_t length = static_cast<size_t>(p - start);
      if (family == ProtocolFamily::Can11) {
        if (first && length != 3) return false;
      } else if (length != 2) {
        return false;
      }
      first = false;
    }
  }

  char compact[kMaxCompact];
  size_t n = 0;
  for (const char* p = line; *p; ++p) {
    if (*p == ' ') continue;
    if (n >= sizeof(compact) - 1) return false;
    compact[n++] = static_cast<char>(toupper(static_cast<unsigned char>(*p)));
  }
  compact[n] = '\0';
  if (n < headerChars + 2) return false;
  size_t bodyChars = n - headerChars;
  if (bodyChars % 2 != 0) return false;

  dataLength = bodyChars / 2;
  if (dataLength > kMaxLineBytes) return false;
  for (size_t i = 0; i < dataLength; ++i) {
    data[i] = static_cast<uint8_t>((hexValue(compact[headerChars + 2 * i]) << 4) | hexValue(compact[headerChars + 2 * i + 1]));
  }

  if (family == ProtocolFamily::Can11 || family == ProtocolFamily::Can29) {
    memcpy(ecu, compact, headerChars);
    ecu[headerChars] = '\0';
  } else {
    // J1850 / KWP: el tercer byte de la cabecera es la ECU que responde.
    ecu[0] = compact[4];
    ecu[1] = compact[5];
    ecu[2] = '\0';
  }
  return true;
}

// Respaldo: línea sin cabecera ("41 0C 1A F8").
bool tryParseHeaderless(const char* line, uint8_t* data, size_t& dataLength) {
  dataLength = 0;
  const char* p = line;
  while (*p) {
    while (*p == ' ') ++p;
    if (!*p) break;
    const char* start = p;
    while (*p && *p != ' ') ++p;
    if (p - start != 2 || dataLength >= kMaxLineBytes) return false;
    data[dataLength++] = static_cast<uint8_t>((hexValue(start[0]) << 4) | hexValue(start[1]));
  }
  return dataLength >= 2;
}

void handleCanFrame(const char* ecu, const uint8_t* d, size_t length, Pending* pending, ObdMessage* out, size_t maxOut,
                    size_t& count) {
  if (length == 0) return;
  switch (d[0] >> 4) {
    case 0: {  // Single Frame
      size_t len = d[0] & 0x0F;
      if (len > length - 1) len = length - 1;
      if (len > 0) addMessage(ecu, d + 1, len, out, maxOut, count);
      break;
    }
    case 1: {  // First Frame
      if (length < 3) return;
      Pending* slot = nullptr;
      for (size_t i = 0; i < OBD_MAX_ISOTP_PENDING; ++i) {
        if (pending[i].used && strcmp(pending[i].ecu, ecu) == 0) slot = &pending[i];
      }
      for (size_t i = 0; slot == nullptr && i < OBD_MAX_ISOTP_PENDING; ++i) {
        if (!pending[i].used) slot = &pending[i];
      }
      if (slot == nullptr) return;
      slot->used = true;
      strncpy(slot->ecu, ecu, OBD_ECU_LEN - 1);
      slot->ecu[OBD_ECU_LEN - 1] = '\0';
      slot->total = static_cast<uint16_t>(((d[0] & 0x0F) << 8) | d[1]);
      slot->have = 0;
      for (size_t i = 2; i < length && slot->have < OBD_MAX_PAYLOAD; ++i) slot->data[slot->have++] = d[i];
      break;
    }
    case 2: {  // Consecutive Frame
      for (size_t i = 0; i < OBD_MAX_ISOTP_PENDING; ++i) {
        Pending& p = pending[i];
        if (!p.used || strcmp(p.ecu, ecu) != 0) continue;
        for (size_t j = 1; j < length && p.have < OBD_MAX_PAYLOAD; ++j) p.data[p.have++] = d[j];
        if (p.have >= p.total || p.have >= OBD_MAX_PAYLOAD) {
          size_t total = p.total < p.have ? p.total : p.have;
          addMessage(p.ecu, p.data, total, out, maxOut, count);
          p.used = false;
        }
        break;
      }
      break;
    }
    default:  // 3 = Flow Control
      break;
  }
}

}  // namespace

bool isHexLine(const char* line) {
  if (line == nullptr || *line == '\0') return false;
  for (const char* p = line; *p; ++p) {
    if (*p != ' ' && hexValue(*p) < 0) return false;
  }
  return true;
}

size_t parseResponse(const char* lines, size_t lineCount, ProtocolFamily family, ObdMessage* out, size_t maxOut) {
  Pending pending[OBD_MAX_ISOTP_PENDING];
  memset(pending, 0, sizeof(pending));
  size_t count = 0;
  const char* line = lines;
  for (size_t i = 0; i < lineCount; ++i, line += strlen(line) + 1) {
    if (!isHexLine(line)) continue;

    char ecu[OBD_ECU_LEN];
    uint8_t data[kMaxLineBytes];
    size_t dataLength = 0;
    if (!trySplit(line, family, ecu, data, dataLength)) {
      if (tryParseHeaderless(line, data, dataLength)) addMessage("", data, dataLength, out, maxOut, count);
      continue;
    }

    switch (family) {
      case ProtocolFamily::Can11:
      case ProtocolFamily::Can29:
        handleCanFrame(ecu, data, dataLength, pending, out, maxOut, count);
        break;
      case ProtocolFamily::J1850:
      case ProtocolFamily::IsoKwp:
        if (dataLength >= 2) addMessage(ecu, data, dataLength - 1, out, maxOut, count);  // sin checksum
        break;
      default:
        addMessage(ecu, data, dataLength, out, maxOut, count);
        break;
    }
  }
  return count;
}

size_t toHex(const uint8_t* data, size_t length, char* out, size_t capacity) {
  static const char kDigits[] = "0123456789ABCDEF";
  size_t n = 0;
  for (size_t i = 0; i < length && n + 2 < capacity; ++i) {
    out[n++] = kDigits[data[i] >> 4];
    out[n++] = kDigits[data[i] & 0x0F];
  }
  if (capacity > 0) out[n] = '\0';
  return n;
}

int fromHex(const char* hex, uint8_t* out, size_t capacity) {
  size_t length = strlen(hex);
  if (length % 2 != 0 || length / 2 > capacity) return -1;
  for (size_t i = 0; i < length / 2; ++i) {
    int hi = hexValue(hex[2 * i]);
    int lo = hexValue(hex[2 * i + 1]);
    if (hi < 0 || lo < 0) return -1;
    out[i] = static_cast<uint8_t>((hi << 4) | lo);
  }
  return static_cast<int>(length / 2);
}

}  // namespace obd
