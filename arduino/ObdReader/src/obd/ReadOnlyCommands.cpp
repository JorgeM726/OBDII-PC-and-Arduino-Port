#include "ReadOnlyCommands.h"

#include <ctype.h>
#include <string.h>

#include "Protocols.h"
#include "SpecTables.h"

namespace obd {

namespace {

// Con espacios incluidos. Más largo que cualquier comando permitido y menor que el búfer de cualquier adaptador.
const size_t kMaxLength = 32;

// Consultas al adaptador. Ninguna cambia cómo se envían las peticiones al vehículo.
const char* const kQueries[] = {"ATI", "AT@1", "ATDP", "ATDPN", "ATRV", "ATKW", "ATCS", "ATIGN", "ATPPS"};

// Configuración del adaptador. Suelta sería peligrosa: una cabecera de K-line usada en CAN saldría con un identificador
// que no es de diagnóstico. Por eso solo la envía ObdClient: al conectar, siempre completa, y al esperar una respuesta lenta
// (ATAT0, ATSTFF y ATST32 solo cambian cuánto espera el adaptador).
const char* const kSetup[] = {"ATAT0", "ATSTFF", "ATST32",
                              "ATZ",   "ATD",   "ATPC",  "ATE0",  "ATL0",  "ATS1",  "ATH1",  "ATAT1", "ATCAF1", "ATSP0",
                              "ATSP1", "ATSP2", "ATSP3", "ATSP4", "ATSP5", "ATSP6", "ATSP7", "ATSP8", "ATSP9"};

template <size_t N>
bool contains(const char* const (&list)[N], const char* text) {
  for (const char* item : list) {
    if (strcmp(item, text) == 0) return true;
  }
  return false;
}

// Sin espacios y en mayúsculas. false si trae algo que no debe: un '\r' en medio metería un segundo comando, que nadie
// habría revisado.
bool normalize(const char* command, char (&text)[kMaxLength + 1]) {
  if (strlen(command) > kMaxLength) return false;
  size_t length = 0;
  for (const char* p = command; *p; ++p) {
    if (*p == ' ') continue;
    unsigned char c = static_cast<unsigned char>(*p);
    if (c > 0x7E || (!isalnum(c) && c != '@')) return false;
    text[length++] = static_cast<char>(toupper(c));
  }
  text[length] = '\0';
  return true;
}

// Servicios de lectura de SAE J1979, con la cantidad exacta de bytes de cada uno. Faltan a propósito el 04 (borra
// códigos) y el 08 (activa sistemas), y todos los de UDS y KWP2000: algunos leen, pero otros escriben, codifican o mueven
// actuadores. Siempre en pares de dígitos: uno suelto al final es, para el ELM327, un límite de respuestas.
bool isReadRequest(const char* text) {
  size_t length = strlen(text);
  if (length < 2 || length % 2 != 0 || text[0] != '0') return false;
  for (const char* p = text; *p; ++p) {
    if (!isxdigit(static_cast<unsigned char>(*p))) return false;
  }
  size_t data = length / 2 - 1;
  switch (text[1]) {
    case '1': return data >= 1 && data <= 6;
    case '2': return data == 2;
    case '3':
    case '7':
    case 'A': return data == 0;
    case '5': return data == 1 || data == 2;
    case '6':
    case '9': return data == 1;
    default: return false;
  }
}

bool isVariantCommand(const char* text) {
  char command[24];
  for (size_t v = 0; v < kProtocolVariantCount; ++v) {
    for (size_t i = 0; protocolVariantCommand(kProtocolVariants[v], i, command, sizeof(command)); ++i) {
      if (strcmp(command, text) == 0) return true;
    }
  }
  return false;
}

}  // namespace

bool isReadOnlyCommand(const char* command) {
  char text[kMaxLength + 1];
  if (!normalize(command, text)) return false;
  return strncmp(text, "AT", 2) == 0 ? contains(kQueries, text) : isReadRequest(text);
}

bool isReadOnlyWhileConnecting(const char* command) {
  if (isReadOnlyCommand(command)) return true;
  char text[kMaxLength + 1];
  return normalize(command, text) && (contains(kSetup, text) || isVariantCommand(text));
}

}  // namespace obd
