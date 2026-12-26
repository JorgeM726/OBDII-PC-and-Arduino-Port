#include "ObdClient.h"

#include <ctype.h>
#include <stdio.h>
#include <string.h>

#include "ObdDecoders.h"
#include "ObdPlatform.h"

namespace obd {

namespace {

bool startsWithIgnoreCase(const char* s, const char* prefix) {
  for (; *prefix; ++s, ++prefix) {
    if (*s == '\0' || toupper(static_cast<unsigned char>(*s)) != toupper(static_cast<unsigned char>(*prefix))) return false;
  }
  return true;
}

bool isBusError(const char* line) {
  static const char* const kErrors[] = {"UNABLE TO CONNECT", "CAN ERROR", "BUS ERROR", "BUS BUSY", "FB ERROR",
                                        "DATA ERROR", "BUFFER FULL", "LV RESET", "ERR"};
  for (const char* e : kErrors) {
    if (startsWithIgnoreCase(line, e)) return true;
  }
  // Al final de una línea dañada. Sin esto se descartaría en silencio, y faltarían datos sin que se note.
  return strstr(line, "<DATA ERROR") != nullptr || strstr(line, "<RX ERROR") != nullptr;
}

// ¿Alguna línea contiene (o empieza con) este texto?
bool anyLine(const Elm327& elm, const char* text, bool atStart = false) {
  for (size_t i = 0; i < elm.lineCount(); ++i) {
    if (atStart ? startsWithIgnoreCase(elm.line(i), text) : strstr(elm.line(i), text) != nullptr) return true;
  }
  return false;
}

// ¿Alguna línea, sin espacios, contiene "4100"?
bool containsProbeReply(const Elm327& elm) {
  for (size_t i = 0; i < elm.lineCount(); ++i) {
    const char* line = elm.line(i);
    char compact[96];
    size_t n = 0;
    for (const char* p = line; *p && n < sizeof(compact) - 1; ++p) {
      if (*p != ' ') compact[n++] = static_cast<char>(toupper(static_cast<unsigned char>(*p)));
    }
    compact[n] = '\0';
    if (strstr(compact, "4100") != nullptr) return true;
  }
  return false;
}

void report(ObdProgressFn progress, void* context, const char* message) {
  if (progress) progress(message, context);
}

}  // namespace

ObdClient::ObdClient(ObdTransport& transport) : _elm(transport) {}

void ObdClient::setError(ObdError error, const char* text) {
  _lastError = error;
  snprintf(_lastErrorText, sizeof(_lastErrorText), "%s", text ? text : "");
}

void ObdClient::setError(Elm327::Status status, const char* command) {
  setError(status == Elm327::Status::Blocked ? ObdError::ReadOnly
           : status == Elm327::Status::Reset ? ObdError::AdapterReset
                                             : ObdError::Timeout,
           command);
}

void ObdClient::wait(uint32_t ms) {
  uint32_t start = platformMillis();
  while (platformMillis() - start < ms) {
    _elm.transport().poll();
    platformYield();
  }
}

bool ObdClient::sendAt(const char* command, bool* supported) {
  if (supported) *supported = true;
  Elm327::Status status = _elm.sendSetup(command);
  if (status == Elm327::Status::Ok && anyLine(_elm, "STOPPED", true)) {
    status = _elm.sendSetup(command);  // lo interrumpió: no lo ejecutó
  }
  if (status != Elm327::Status::Ok) {
    setError(status, command);
    return false;
  }
  for (size_t i = 0; i < _elm.lineCount(); ++i) {
    if (strchr(_elm.line(i), '?') != nullptr) {
      if (supported) *supported = false;
      if (strstr(_unsupported, command) == nullptr) {
        size_t n = strlen(_unsupported);
        snprintf(_unsupported + n, sizeof(_unsupported) - n, "%s%s", n ? ", " : "", command);
      }
      break;
    }
  }
  return true;
}

namespace {
// ATCAF1 parece de más porque es lo normal, pero otra app pudo dejar lo contrario grabado en el adaptador. Sin él,
// "0104" saldría al bus como la petición 04 (borrar códigos).
const char* const kBaseSetup[] = {"ATL0", "ATS1", "ATH1", "ATAT1", "ATCAF1"};
}

// Reinicia el adaptador y comprueba que reinició. Otra app pudo dejarlo monitoreando: entonces el primer ATZ solo detiene
// el monitoreo y contesta '?', y quedarían puestas las cabeceras y el formato de esa app.
bool ObdClient::resetAdapter() {
  bool confirmed = false;
  for (int attempt = 0; attempt < 2 && !confirmed; ++attempt) {
    if (_elm.sendSetup("ATZ", 5000) != Elm327::Status::Ok) break;  // algunos clones no devuelven '>' tras ATZ
    confirmed = _elm.lineCount() > 0 && !anyLine(_elm, "?") && !anyLine(_elm, "STOPPED", true);
  }
  wait(300);
  if (confirmed) return true;
  // Sin confirmación, ATD deja todo por defecto igual, y un saludo tardío prueba que el ATZ sí reinició. Si no llega ninguno
  // de los dos, no se sabe qué enviaría el adaptador al vehículo.
  if (_elm.sendSetup("ATD") == Elm327::Status::Ok && (anyLine(_elm, "OK") || anyLine(_elm, "ELM327", true))) return true;
  setError(ObdError::Timeout, "El adaptador no se pudo reiniciar");
  return false;
}

bool ObdClient::setupAdapter(ObdProgressFn progress, void* context) {
  _protocol = 0;
  _variant = nullptr;
  _unsupported[0] = '\0';
  setError(ObdError::None, "");

  report(progress, context, "Reiniciando el adaptador (ATZ)…");
  if (!resetAdapter()) return false;

  // Dos veces: varios clones ignoran el primer comando tras el reinicio.
  static const char* const kFirst[] = {"ATE0", "ATE0", "ATI"};
  for (const char* command : kFirst) {
    Elm327::Status status = _elm.sendSetup(command);
    if (status != Elm327::Status::Ok) {
      setError(status, "El adaptador no responde");
      return false;
    }
  }
  _elm.joinLines(" ", _adapterVersion, sizeof(_adapterVersion));

  report(progress, context, "Configurando el adaptador…");
  for (const char* command : kBaseSetup) {
    if (!sendAt(command)) return false;
  }
  return true;
}

bool ObdClient::finishBegin() {
  Elm327::Status status = _elm.send("ATDP");
  if (status != Elm327::Status::Ok) {
    setError(status, "ATDP");
    return false;
  }
  _elm.joinLines(" ", _protocolDescription, sizeof(_protocolDescription));
  setError(ObdError::None, "");
  return true;
}

bool ObdClient::begin(uint8_t requestedProtocol, ObdProgressFn progress, void* context, bool deepSearch) {
  if (!setupAdapter(progress, context)) return false;
  report(progress, context, "Buscando el protocolo del vehículo (puede tardar hasta 30 s)…");
  return detectProtocol(requestedProtocol, deepSearch, progress, context) && finishBegin();
}

bool ObdClient::beginWithVariant(const char* variantId, ObdProgressFn progress, void* context) {
  const ProtocolVariant* variant = findProtocolVariant(variantId);
  if (variant == nullptr) {
    setError(ObdError::NoProtocol, "Variante desconocida");
    return false;
  }
  if (!setupAdapter(progress, context)) return false;
  char message[96];
  snprintf(message, sizeof(message), "Probando la variante %s…", variant->name);
  report(progress, context, message);
  if (!tryVariant(*variant)) {
    _protocol = 0;
    if (!adapterFailed()) {
      snprintf(message, sizeof(message), "El vehículo no respondió con la variante %s.", variant->id);
      setError(ObdError::NoProtocol, message);
    }
    return false;
  }
  _variant = variant;
  return finishBegin();
}

bool ObdClient::detectProtocol(uint8_t requested, bool deepSearch, ObdProgressFn progress, void* context) {
  char message[96];
  if (requested != 0) {
    snprintf(message, sizeof(message), "Probando %s…", protocolName(requested));
    report(progress, context, message);
    if (tryProtocol(requested)) return true;
    _protocol = 0;
    if (adapterFailed()) return false;
    snprintf(message, sizeof(message), "El vehículo no respondió usando %s.", protocolName(requested));
    setError(ObdError::NoProtocol, message);
    return false;
  }

  // 1) Que el chip busque solo (ATSP0).
  if (!sendAt("ATSP0")) return false;
  _protocol = 0;
  if (probe(20000) && _elm.send("ATDPN") == Elm327::Status::Ok) {
    uint8_t detected = parseDpn(_elm.lineCount() ? _elm.line(0) : "");
    // Otra sonda, ya con el protocolo elegido: confirma que las peticiones salen con el formato correcto.
    if (detected > 0 && probe(detected >= 3 && detected <= 5 ? 15000 : 8000)) {
      _protocol = detected;
      return true;
    }
  }

  if (adapterFailed()) return false;

  // 2) Algunos clones fallan con la búsqueda automática: probar uno por uno.
  for (size_t i = 0; i < kProtocolSearchOrderCount; ++i) {
    uint8_t p = kProtocolSearchOrder[i];
    snprintf(message, sizeof(message), "Probando %s…", protocolName(p));
    report(progress, context, message);
    if (tryProtocol(p)) return true;
    if (adapterFailed()) {
      _protocol = 0;
      return false;
    }
  }

  // 3) Búsqueda profunda (spec §3b).
  if (deepSearch) {
    for (size_t i = 0; i < kProtocolVariantCount; ++i) {
      const ProtocolVariant& variant = kProtocolVariants[i];
      snprintf(message, sizeof(message), "Búsqueda profunda %u/%u: %s…", static_cast<unsigned>(i + 1),
               static_cast<unsigned>(kProtocolVariantCount), variant.name);
      report(progress, context, message);
      setError(ObdError::None, "");
      if (tryVariant(variant)) {
        _variant = &variant;
        return true;
      }
      if (adapterFailed()) return false;
    }
    _protocol = 0;
    setError(ObdError::NoProtocol, "Sin respuesta ni con la búsqueda profunda (¿adaptador sin K-line?)");
    return false;
  }
  _protocol = 0;
  setError(ObdError::NoProtocol, "El vehículo no respondió. ¿Llave en ON? Prueba la búsqueda profunda.");
  return false;
}

bool ObdClient::tryProtocol(uint8_t protocol) {
  char command[8];
  snprintf(command, sizeof(command), "ATSP%X", protocol);
  if (!sendAt(command)) return false;
  _protocol = protocol;
  // ISO 9141 / KWP con inicialización lenta tardan varios segundos en despertar a la ECU.
  return probe(protocol >= 3 && protocol <= 5 ? 15000 : 8000);
}

bool ObdClient::tryVariant(const ProtocolVariant& variant) {
  _elm.sendSetup("ATPC");  // cierra la sesión anterior (puede responder '?')
  bool restored = true;
  if (!sendAt("ATD", &restored)) return false;
  if (!restored) return false;  // seguiría puesta la cabecera de la variante anterior
  Elm327::Status status = _elm.sendSetup("ATE0");
  if (status != Elm327::Status::Ok) {
    setError(status, "ATE0");
    return false;
  }
  for (const char* command : kBaseSetup) {
    if (!sendAt(command)) return false;
  }
  char command[24];
  for (size_t i = 0; protocolVariantCommand(variant, i, command, sizeof(command)); ++i) {
    bool supported = true;
    if (!sendAt(command, &supported)) return false;
    if (!supported) return false;  // el adaptador no soporta este comando: no se puede probar la variante
  }
  _protocol = variant.base;
  return probe(variant.base >= 3 && variant.base <= 5 ? 15000 : 8000);
}
bool ObdClient::probe(uint32_t timeoutMs) {
  // Que el vehículo no conteste a tiempo no es un error del adaptador; que se reinicie, sí.
  Elm327::Status status = _elm.send("0100", timeoutMs);
  if (status == Elm327::Status::Reset) setError(status, "0100");
  return status == Elm327::Status::Ok && containsProbeReply(_elm);
}

namespace {

// "7F xx 78": estoy preparando la respuesta. "7F xx 21": estoy ocupada, vuelve a preguntar.
bool asksToWait(const ObdMessage& m) {
  return m.length >= 3 && m.payload[0] == 0x7F && (m.payload[2] == 0x78 || m.payload[2] == 0x21);
}

}  // namespace

int ObdClient::request(const char* command, uint32_t timeoutMs) {
  int count = requestOnce(command, timeoutMs);
  for (int i = 0; i < count; ++i) {
    if (asksToWait(_messages[i])) return requestPatiently(command);
  }
  return count;
}

// Un ELM327 genuino sigue esperando cuando la ECU pide tiempo, pero hay clones que dan la respuesta por terminada. La
// verdadera llega después, y mientras tanto la ECU no contesta nada más (visto en una D-Max con el VIN). Se le da al adaptador
// su espera más larga, cerca de 1 s, y se vuelve a preguntar.
int ObdClient::requestPatiently(const char* command) {
  if (!sendAt("ATAT0") || !sendAt("ATSTFF")) return -1;
  int count = 0;
  bool answered = false;
  for (int attempt = 0; attempt < 5 && !answered && count >= 0; ++attempt) {
    count = requestOnce(command, 10000);
    // Vacía significa que sigue ocupada con la petición anterior.
    for (int i = 0; i < count; ++i) answered = answered || !asksToWait(_messages[i]);
  }
  // Lo normal del ELM327. No toca _messages; si el enlace se cayó, lo dirá el siguiente comando.
  ObdError error = _lastError;
  char text[sizeof(_lastErrorText)];
  memcpy(text, _lastErrorText, sizeof(text));
  if (sendAt("ATST32")) sendAt("ATAT1");
  setError(error, text);
  return count;
}

int ObdClient::requestOnce(const char* command, uint32_t timeoutMs) {
  _messageCount = 0;
  for (int attempt = 0; attempt < 2; ++attempt) {
    Elm327::Status status = _elm.send(command, timeoutMs);
    if (status != Elm327::Status::Ok) {
      setError(status, command);
      return -1;
    }
    bool stopped = false;
    for (size_t i = 0; i < _elm.lineCount(); ++i) {
      const char* line = _elm.line(i);
      if (startsWithIgnoreCase(line, "NO DATA")) return 0;
      if (strcmp(line, "?") == 0) {
        setError(ObdError::NotRecognized, command);
        return -1;
      }
      if (startsWithIgnoreCase(line, "STOPPED")) {
        stopped = true;
      } else if (isBusError(line)) {
        const char* notice = strchr(line, '<');  // sin los datos de la línea dañada: podrían ser el VIN
        setError(ObdError::BusError, notice ? notice : line);
        return -1;
      }
    }
    if (!stopped) {
      _messageCount = parseResponse(_elm.lines(), _elm.lineCount(), family(), _messages, OBD_MAX_MESSAGES);
      return static_cast<int>(_messageCount);
    }
    wait(200);
  }
  setError(ObdError::Stopped, command);
  return -1;
}

bool ObdClient::readSupportedPids(PidBitmap& out) {
  out.clear();
  for (int base = 0; base <= 0xE0; base += 0x20) {
    char command[5];
    snprintf(command, sizeof(command), "01%02X", base);
    if (request(command) < 0) return false;
    bool hasNext = false;
    for (size_t m = 0; m < _messageCount; ++m) {
      const ObdMessage& msg = _messages[m];
      if (msg.length < 6 || msg.payload[0] != 0x41 || msg.payload[1] != base) continue;
      for (int i = 0; i < 32; ++i) {
        if (msg.payload[2 + i / 8] & (0x80 >> (i % 8))) out.set(static_cast<uint8_t>(base + i + 1));
      }
      if (base + 0x20 <= 0xFF && out.has(static_cast<uint8_t>(base + 0x20))) hasNext = true;
    }
    if (!hasNext) break;
  }
  return true;
}

int ObdClient::readPid(uint8_t pid, PidReading* out, size_t maxOut) {
  char command[5];
  snprintf(command, sizeof(command), "01%02X", pid);
  if (request(command) < 0) return -1;
  size_t n = 0;
  for (size_t m = 0; m < _messageCount && n < maxOut; ++m) {
    const ObdMessage& msg = _messages[m];
    if (msg.length < 2 || msg.payload[0] != 0x41 || msg.payload[1] != pid) continue;
    pidDecode(pid, msg.payload + 2, msg.length - 2, msg.ecu, out[n++]);
  }
  return static_cast<int>(n);
}

bool ObdClient::readPid(uint8_t pid, PidReading& out) { return readPid(pid, &out, 1) == 1; }

int ObdClient::readDtcs(uint8_t service, DtcKind kind, Dtc* out, size_t maxOut) {
  char command[3];
  snprintf(command, sizeof(command), "%02X", service);
  if (request(command, 5000) < 0) return -1;
  return static_cast<int>(extractDtcs(_messages, _messageCount, service, kind, isCan(), out, maxOut));
}

int ObdClient::readDtcs(Dtc* out, size_t maxOut) {
  int confirmed = readDtcs(0x03, DtcKind::Confirmed, out, maxOut);
  if (confirmed < 0) return -1;
  size_t total = static_cast<size_t>(confirmed);
  int pending = readDtcs(0x07, DtcKind::Pending, out + total, maxOut - total);
  if (pending < 0) return -1;
  total += static_cast<size_t>(pending);
  int permanent = readDtcs(0x0A, DtcKind::Permanent, out + total, maxOut - total);
  if (permanent > 0) {
    total += static_cast<size_t>(permanent);
  } else if (permanent < 0 && (_lastError == ObdError::Timeout || _lastError == ObdError::AdapterReset)) {
    return -1;  // el modo 0A puede no existir (NotRecognized / BusError se ignoran), pero un timeout o un reinicio es real
  }
  return static_cast<int>(total);
}

bool ObdClient::clearDtcs() {
  if (request("04", 10000) < 0) return false;
  for (size_t m = 0; m < _messageCount; ++m) {
    if (_messages[m].length >= 1 && _messages[m].payload[0] == 0x44) return true;
  }
  return false;
}

bool ObdClient::readVin(char* out, size_t capacity) {
  if (request("0902", 5000) < 0) return false;
  return extractVin(_messages, _messageCount, isCan(), out, capacity);
}

bool ObdClient::readMonitorStatus(MonitorStatus& out) {
  if (request("0101") < 0) return false;
  bool found = false;
  for (size_t m = 0; m < _messageCount; ++m) {
    const ObdMessage& msg = _messages[m];
    if (msg.length < 6 || msg.payload[0] != 0x41 || msg.payload[1] != 0x01) continue;
    MonitorStatus candidate;
    monitorStatusParse(msg.payload + 2, 4, msg.ecu, candidate);
    // Prioriza la ECU con la MIL encendida y, después, la que reporta más códigos.
    bool better = !found || (candidate.milOn && !out.milOn) ||
                  (candidate.milOn == out.milOn && candidate.dtcCount > out.dtcCount);
    if (better) {
      out = candidate;
      found = true;
    }
  }
  return found;
}

bool ObdClient::readFreezeFrame(FreezeFrame& out) {
  memset(&out, 0, sizeof(out));
  if (request("020200") < 0) return false;
  const ObdMessage* dtcMessage = nullptr;
  for (size_t m = 0; m < _messageCount && dtcMessage == nullptr; ++m) {
    const ObdMessage& msg = _messages[m];
    if (msg.length >= 5 && msg.payload[0] == 0x42 && msg.payload[1] == 0x02) dtcMessage = &msg;
  }
  if (dtcMessage == nullptr) return false;
  strncpy(out.ecu, dtcMessage->ecu, OBD_ECU_LEN - 1);
  if (dtcMessage->payload[3] == 0 && dtcMessage->payload[4] == 0) return true;  // no hay freeze frame
  out.hasDtc = true;
  dtcDecode(dtcMessage->payload[3], dtcMessage->payload[4], out.dtc);

  PidBitmap supported;
  supported.clear();
  for (int base = 0; base <= 0xE0; base += 0x20) {
    char command[7];
    snprintf(command, sizeof(command), "02%02X00", base);
    if (request(command) < 0) {
      if (adapterFailed()) return false;
      break;
    }
    bool found = false;
    for (size_t m = 0; m < _messageCount; ++m) {
      const ObdMessage& msg = _messages[m];
      if (msg.length < 7 || msg.payload[0] != 0x42 || msg.payload[1] != base || strcmp(msg.ecu, out.ecu) != 0) continue;
      for (int i = 0; i < 32; ++i) {
        if (msg.payload[3 + i / 8] & (0x80 >> (i % 8))) supported.set(static_cast<uint8_t>(base + i + 1));
      }
      found = true;
      break;
    }
    if (!found || base + 0x20 > 0xFF || !supported.has(static_cast<uint8_t>(base + 0x20))) break;
  }

  for (int pid = 1; pid < 256 && out.readingCount < OBD_MAX_FREEZE_READINGS; ++pid) {
    if (!supported.has(static_cast<uint8_t>(pid)) || pid % 0x20 == 0 || pid == 0x02) continue;
    char command[7];
    snprintf(command, sizeof(command), "02%02X00", pid);
    if (request(command) < 0) {
      if (adapterFailed()) return false;
      continue;
    }
    for (size_t m = 0; m < _messageCount; ++m) {
      const ObdMessage& msg = _messages[m];
      if (msg.length < 3 || msg.payload[0] != 0x42 || msg.payload[1] != pid || strcmp(msg.ecu, out.ecu) != 0) continue;
      pidDecode(static_cast<uint8_t>(pid), msg.payload + 3, msg.length - 3, out.ecu, out.readings[out.readingCount++]);
      break;
    }
  }
  return true;
}

bool ObdClient::readBatteryVoltage(char* out, size_t capacity) {
  Elm327::Status status = _elm.send("ATRV");
  if (status != Elm327::Status::Ok) {
    setError(status, "ATRV");
    return false;
  }
  _elm.joinLines(" ", out, capacity);
  return true;
}

}  // namespace obd
