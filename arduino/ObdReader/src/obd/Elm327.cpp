#include "Elm327.h"

#include <ctype.h>
#include <string.h>

#include "ObdPlatform.h"
#include "ReadOnlyCommands.h"

namespace obd {

namespace {

bool isWhite(char c) { return c == ' ' || c == '\t' || c == '\v' || c == '\f'; }

// Compara ignorando espacios y mayúsculas (detección de eco).
bool sameIgnoringSpaces(const char* a, size_t aLength, const char* b) {
  size_t i = 0;
  const char* p = b;
  while (true) {
    while (i < aLength && a[i] == ' ') ++i;
    while (*p == ' ') ++p;
    if (i == aLength || *p == '\0') return i == aLength && *p == '\0';
    if (toupper(static_cast<unsigned char>(a[i])) != toupper(static_cast<unsigned char>(*p))) return false;
    ++i;
    ++p;
  }
}

bool startsWithIgnoreCase(const char* s, size_t length, const char* prefix) {
  size_t n = strlen(prefix);
  if (length < n) return false;
  for (size_t i = 0; i < n; ++i) {
    if (toupper(static_cast<unsigned char>(s[i])) != toupper(static_cast<unsigned char>(prefix[i]))) return false;
  }
  return true;
}

// Índice de `needle` en s[0..length) sin distinguir mayúsculas; -1 si no está. `last` busca la última.
long find(const char* s, size_t length, const char* needle, bool ignoreCase, bool last) {
  size_t n = strlen(needle);
  if (n == 0 || length < n) return -1;
  long found = -1;
  for (size_t i = 0; i + n <= length; ++i) {
    bool match = true;
    for (size_t j = 0; j < n && match; ++j) {
      char a = s[i + j];
      char b = needle[j];
      match = ignoreCase ? toupper(static_cast<unsigned char>(a)) == toupper(static_cast<unsigned char>(b)) : a == b;
    }
    if (match) {
      found = static_cast<long>(i);
      if (!last) return found;
    }
  }
  return found;
}

}  // namespace

size_t Elm327::cleanResponse(char* buffer, size_t length, const char* command, size_t* lineCount) {
  // 1) Quitar bytes '\0'.
  size_t n = 0;
  for (size_t i = 0; i < length; ++i) {
    if (buffer[i] != '\0') buffer[n++] = buffer[i];
  }
  length = n;

  size_t write = 0;
  size_t lines = 0;
  size_t read = 0;
  while (read < length) {
    size_t start = read;
    while (read < length && buffer[read] != '\r' && buffer[read] != '\n') ++read;
    size_t end = read;
    while (read < length && (buffer[read] == '\r' || buffer[read] == '\n')) ++read;

    while (start < end && isWhite(buffer[start])) ++start;
    while (end > start && isWhite(buffer[end - 1])) --end;
    if (start == end) continue;

    const char* text = buffer + start;
    size_t textLength = end - start;
    if (lines == 0 && sameIgnoringSpaces(text, textLength, command)) continue;  // eco
    if (startsWithIgnoreCase(text, textLength, "SEARCHING")) continue;
    if (startsWithIgnoreCase(text, textLength, "BUS INIT")) {
      long ok = find(text, textLength, "OK", true, false);
      long dots = find(text, textLength, "...", false, true);
      size_t cut = ok >= 0 ? static_cast<size_t>(ok) + 2 : dots >= 0 ? static_cast<size_t>(dots) + 3 : textLength;
      start += cut;
      while (start < end && isWhite(buffer[start])) ++start;
      if (start >= end) continue;
    }

    size_t keep = end - start;
    memmove(buffer + write, buffer + start, keep);
    write += keep;
    buffer[write++] = '\0';
    ++lines;
  }
  if (write == 0) buffer[0] = '\0';
  if (lineCount) *lineCount = lines;
  return write;
}

// ¿Alguna línea dice que se reinició? Por voltaje bajo ("LV RESET") o sin aviso, y entonces manda su saludo. Al conectar, el
// saludo no cuenta: hay clones que lo mandan tarde, después de haber contestado al ATZ.
bool Elm327::announcesReset(bool connecting) const {
  for (size_t i = 0; i < _lineCount; ++i) {
    size_t length = strlen(line(i));
    if (startsWithIgnoreCase(line(i), length, "LV RESET")) return true;
    if (!connecting && startsWithIgnoreCase(line(i), length, "ELM327")) return true;
  }
  return false;
}

// Descarta lo que llegue hasta que el adaptador calle 200 ms.
void Elm327::waitForQuiet() {
  uint32_t since = platformMillis();
  while (platformMillis() - since < 200) {
    _transport.poll();
    if (_transport.read() >= 0) {
      since = platformMillis();
    } else {
      platformYield();
    }
  }
}

// Lee hasta el prompt y luego hasta que el adaptador calle: interrumpido, contesta dos veces ("STOPPED>" y la respuesta a lo
// que entendió). false si el prompt no llegó. Con `echo`, que ese texto aparezca también cuenta como reinicio.
bool Elm327::readLate(uint32_t timeoutMs, bool connecting, bool* restarted, const char* echo) {
  size_t received = 0;
  bool finished = false;
  uint32_t since = platformMillis();
  while (platformMillis() - since < (finished ? 200u : timeoutMs)) {
    _transport.poll();
    int c = _transport.read();
    if (c < 0) {
      platformYield();
      continue;
    }
    if (c == '>') finished = true;
    if (finished) since = platformMillis();
    if (received < sizeof(_buffer) - 1) _buffer[received++] = c == '>' ? '\r' : static_cast<char>(c);
  }
  cleanResponse(_buffer, received, "", &_lineCount);
  if (announcesReset(connecting)) *restarted = true;
  for (size_t i = 0; echo != nullptr && i < _lineCount; ++i) {
    if (sameIgnoringSpaces(line(i), strlen(line(i)), echo)) *restarted = true;
  }
  _buffer[0] = '\0';
  _lineCount = 0;
  return finished;
}

// El comando anterior no terminó y el adaptador puede seguir ocupado. Si se le escribe así, pierde el primer carácter:
// "0111" llegaría como "111", que es otro servicio (spec §2). Por eso primero se espera el prompt y, si no llega, se
// interrumpe con ATI: aunque pierda caracteres, lo que quede no es una petición al vehículo.
// false si el adaptador no volvió.
bool Elm327::resync(bool connecting, bool* restarted) {
  log('!', "Esperando a que el adaptador termine el comando anterior...");
  if (!readLate(1000, connecting, restarted)) {
    log('>', "ATI");
    _transport.write(reinterpret_cast<const uint8_t*>("ATI\r"), 4);
    if (!readLate(5000, true, restarted)) return false;
    if (_echoOff) {
      // ATI contesta con el mismo saludo que un reinicio, así que no los distingue. El eco sí.
      log('>', "ATRV");
      _transport.write(reinterpret_cast<const uint8_t*>("ATRV\r"), 5);
      if (!readLate(5000, connecting, restarted, "ATRV")) return false;
    }
  }
  _answerPending = false;
  return true;
}

// Saca lo que ya llegó y nadie leyó. true si era el aviso de un reinicio (al dar marcha, por ejemplo).
bool Elm327::takePending(bool connecting) {
  size_t received = 0;
  _transport.poll();
  for (int c = _transport.read(); c >= 0; c = _transport.read()) {
    if (received < sizeof(_buffer) - 1) _buffer[received++] = c == '>' ? '\r' : static_cast<char>(c);
  }
  cleanResponse(_buffer, received, "", &_lineCount);
  bool restarted = announcesReset(connecting);
  _buffer[0] = '\0';
  _lineCount = 0;
  return restarted;
}

Elm327::Status Elm327::send(const char* command, uint32_t timeoutMs, bool connecting) {
  bool blocked = _readOnly && !(connecting ? isReadOnlyWhileConnecting(command) : isReadOnlyCommand(command));
  auto is = [command](const char* name) { return sameIgnoringSpaces(command, strlen(command), name); };
  bool resets = is("ATZ");  // es justo lo que resuelve un reinicio
  bool turnsEchoOn = resets || is("ATD") || is("ATWS") || is("ATE1");
  bool unconfigured = _needsSetup && !startsWithIgnoreCase(command, strlen(command), "AT");
  Status ready = blocked ? Status::Blocked : unconfigured ? Status::Reset : Status::Ok;
  bool wasRestarted = false;
  if (ready == Status::Ok && _answerPending && !resync(connecting, &wasRestarted)) ready = Status::Timeout;
  if (ready == Status::Ok && (takePending(connecting) || wasRestarted) && !resets) {
    _needsSetup = true;
    ready = Status::Reset;
  }
  if (ready != Status::Ok) {
    if (blocked) log('!', "BLOQUEADO (solo lectura): no se envió");
    _buffer[0] = '\0';
    _lineCount = 0;
    return ready;
  }
  log('>', command);
  if (resets || (connecting && is("ATD"))) _needsSetup = false;
  if (turnsEchoOn) _echoOff = false;
  _answerPending = true;

  char out[72];
  size_t length = strlen(command);
  if (length > sizeof(out) - 2) length = sizeof(out) - 2;
  memcpy(out, command, length);
  out[length++] = '\r';
  _transport.write(reinterpret_cast<const uint8_t*>(out), length);

  size_t received = 0;
  _overflow = false;
  _lineCount = 0;
  uint32_t start = platformMillis();
  while (true) {
    _transport.poll();
    int c = _transport.read();
    if (c >= 0) {
      if (c == '>') break;
      if (received < sizeof(_buffer) - 1) {
        _buffer[received++] = static_cast<char>(c);
      } else {
        _overflow = true;
      }
    } else {
      platformYield();
    }
    if (platformMillis() - start > timeoutMs) {
      _buffer[received] = '\0';
      log('!', "TIMEOUT: el adaptador no envió el prompt '>'");
      _buffer[0] = '\0';
      return Status::Timeout;
    }
  }

  _answerPending = false;
  // El eco se apaga al conectar y vuelve encendido con cada reinicio. Si reaparece, el adaptador se reinició sin que llegara
  // su aviso.
  size_t kept = 0;
  for (size_t i = 0; i < received; ++i) {
    if (_buffer[i] != '\0') _buffer[kept++] = _buffer[i];
  }
  received = kept;
  size_t first = 0;
  while (first < received && (isWhite(_buffer[first]) || strchr("\r\n", _buffer[first]) != nullptr)) ++first;
  size_t last = first;
  while (last < received && _buffer[last] != '\r' && _buffer[last] != '\n') ++last;
  while (last > first && isWhite(_buffer[last - 1])) --last;
  bool echoed = last > first && sameIgnoringSpaces(_buffer + first, last - first, command);
  bool restarted = echoed && _echoOff && !connecting;
  if (!echoed && !connecting && !turnsEchoOn) _echoOff = true;

  cleanResponse(_buffer, received, command, &_lineCount);
  for (size_t i = 0; i < _lineCount; ++i) log('<', line(i));
  if (_overflow) log('!', "Respuesta truncada: aumenta OBD_RX_BUFFER_SIZE");
  for (size_t i = 0; i < _lineCount; ++i) {
    if (!startsWithIgnoreCase(line(i), strlen(line(i)), "STOPPED")) continue;
    waitForQuiet();  // atendía otra cosa: falta la respuesta a lo que entendió
    break;
  }

  if (!is("ATZ") && !is("ATWS") && !is("ATI") && announcesReset(connecting)) restarted = true;
  if (restarted) {
    log('!', "El adaptador se reinició: hay que volver a conectar");
    _needsSetup = true;
    return Status::Reset;
  }
  return Status::Ok;
}

const char* Elm327::line(size_t index) const {
  if (index >= _lineCount) return "";
  const char* p = _buffer;
  for (size_t i = 0; i < index; ++i) p += strlen(p) + 1;
  return p;
}

size_t Elm327::joinLines(const char* separator, char* out, size_t capacity) const {
  if (capacity == 0) return 0;
  size_t n = 0;
  out[0] = '\0';
  const char* p = _buffer;
  for (size_t i = 0; i < _lineCount; ++i, p += strlen(p) + 1) {
    const char* parts[2] = {i ? separator : "", p};
    for (const char* part : parts) {
      for (const char* q = part; *q && n + 1 < capacity; ++q) out[n++] = *q;
    }
  }
  out[n] = '\0';
  return n;
}

}  // namespace obd
