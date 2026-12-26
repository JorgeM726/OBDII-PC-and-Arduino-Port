#include "Protocols.h"

#include <ctype.h>
#include <stdio.h>
#include <string.h>

#include "SpecTables.h"

namespace obd {

namespace {
const char* const kNames[] = {
    "Automático",
    "SAE J1850 PWM (41.6 kbaud)",
    "SAE J1850 VPW (10.4 kbaud)",
    "ISO 9141-2 (5 baud init, 10.4 kbaud)",
    "ISO 14230-4 KWP (5 baud init, 10.4 kbaud)",
    "ISO 14230-4 KWP (fast init, 10.4 kbaud)",
    "ISO 15765-4 CAN (11 bit ID, 500 kbaud)",
    "ISO 15765-4 CAN (29 bit ID, 500 kbaud)",
    "ISO 15765-4 CAN (11 bit ID, 250 kbaud)",
    "ISO 15765-4 CAN (29 bit ID, 250 kbaud)",
};
}  // namespace

const uint8_t kProtocolSearchOrder[] = {6, 8, 7, 9, 5, 4, 3, 2, 1};
const size_t kProtocolSearchOrderCount = sizeof(kProtocolSearchOrder) / sizeof(kProtocolSearchOrder[0]);

const char* protocolName(uint8_t number) {
  return number < sizeof(kNames) / sizeof(kNames[0]) ? kNames[number] : "Protocolo desconocido";
}

ProtocolFamily protocolFamily(uint8_t number) {
  switch (number) {
    case 1:
    case 2:
      return ProtocolFamily::J1850;
    case 3:
    case 4:
    case 5:
      return ProtocolFamily::IsoKwp;
    case 6:
    case 8:
      return ProtocolFamily::Can11;
    case 7:
    case 9:
      return ProtocolFamily::Can29;
    default:
      return ProtocolFamily::Unknown;
  }
}

bool isCanFamily(ProtocolFamily family) {
  return family == ProtocolFamily::Can11 || family == ProtocolFamily::Can29;
}

const ProtocolVariant* findProtocolVariant(const char* id) {
  if (id == nullptr) return nullptr;
  for (size_t i = 0; i < kProtocolVariantCount; ++i) {
    const char* a = kProtocolVariants[i].id;
    const char* b = id;
    while (*a && *b && toupper(static_cast<unsigned char>(*a)) == toupper(static_cast<unsigned char>(*b))) {
      ++a;
      ++b;
    }
    if (*a == '\0' && *b == '\0') return &kProtocolVariants[i];
  }
  return nullptr;
}

bool protocolVariantCommand(const ProtocolVariant& variant, size_t index, char* out, size_t capacity) {
  if (capacity == 0) return false;
  if (index == 0) {
    snprintf(out, capacity, "ATSP%X", variant.base);
    return true;
  }
  const char* p = variant.commands;
  for (size_t i = 1;; ++i) {
    while (*p == ' ') ++p;
    if (*p == '\0') return false;
    const char* start = p;
    while (*p && *p != ' ') ++p;
    if (i == index) {
      size_t n = static_cast<size_t>(p - start);
      if (n >= capacity) n = capacity - 1;
      memcpy(out, start, n);
      out[n] = '\0';
      return true;
    }
  }
}

size_t protocolVariantSequence(const ProtocolVariant& variant, char* out, size_t capacity) {
  size_t length = 0;
  char command[24];
  for (size_t i = 0; protocolVariantCommand(variant, i, command, sizeof(command)); ++i) {
    int n = snprintf(out + length, capacity - length, "%s%s", i ? " " : "", command);
    if (n < 0 || length + static_cast<size_t>(n) >= capacity) break;
    length += static_cast<size_t>(n);
  }
  return length;
}

uint8_t parseDpn(const char* response) {
  if (response == nullptr) return 0;
  // Recortar espacios y pasar a mayúsculas en una copia corta.
  char t[8];
  size_t n = 0;
  for (const char* p = response; *p && n < sizeof(t) - 1; ++p) {
    if (!isspace(static_cast<unsigned char>(*p))) t[n++] = static_cast<char>(toupper(static_cast<unsigned char>(*p)));
  }
  t[n] = '\0';
  if (n == 0) return 0;
  if (strcmp(t, "A") == 0 || strcmp(t, "A0") == 0) return 0;
  char last = t[n - 1];
  if (last >= '0' && last <= '9') return static_cast<uint8_t>(last - '0');
  if (last >= 'A' && last <= 'F') return static_cast<uint8_t>(last - 'A' + 10);
  return 0;
}

}  // namespace obd
