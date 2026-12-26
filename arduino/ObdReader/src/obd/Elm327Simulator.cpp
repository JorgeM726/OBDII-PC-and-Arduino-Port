#include "Elm327Simulator.h"

#include <ctype.h>
#include <math.h>
#include <stdio.h>
#include <string.h>

#include "Dtc.h"
#include "ObdPlatform.h"

namespace obd {

namespace {

const uint8_t kEnginePids[] = {0x01, 0x03, 0x04, 0x05, 0x06, 0x07, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10,
                               0x11, 0x13, 0x1C, 0x1F, 0x21, 0x2F, 0x31, 0x33, 0x42, 0x46, 0x51, 0x5C};
const uint8_t kTransmissionPids[] = {0x01};
const uint8_t kFreezePids[] = {0x02, 0x04, 0x05, 0x0C, 0x0D, 0x11};

bool contains(const uint8_t* list, size_t count, uint8_t value) {
  for (size_t i = 0; i < count; ++i) {
    if (list[i] == value) return true;
  }
  return false;
}

// Mapa de PIDs soportados para el rango basePid+1..basePid+32 (0 si no hay nada por encima de basePid).
size_t supportBitmap(const uint8_t* pids, size_t count, int basePid, uint8_t* out) {
  bool anyAbove = false;
  for (size_t i = 0; i < count; ++i) anyAbove |= pids[i] > basePid;
  if (basePid > 0 && !anyAbove) return 0;
  memset(out, 0, 4);
  bool next = false;
  for (size_t i = 0; i < count; ++i) {
    int offset = pids[i] - basePid - 1;
    if (offset >= 0 && offset < 32) out[offset / 8] |= static_cast<uint8_t>(0x80 >> (offset % 8));
    next |= pids[i] > basePid + 0x20;
  }
  if (next) out[3] |= 0x01;
  return 4;
}

uint8_t pct(double p) {
  double v = round(p * 255 / 100);
  return static_cast<uint8_t>(v < 0 ? 0 : v > 255 ? 255 : v);
}

uint8_t temp(double c) {
  double v = c + 40;
  return static_cast<uint8_t>(v < 0 ? 0 : v > 255 ? 255 : v);
}

size_t word(double value, uint8_t* out) {
  long v = lround(value);
  if (v < 0) v = 0;
  if (v > 65535) v = 65535;
  out[0] = static_cast<uint8_t>(v >> 8);
  out[1] = static_cast<uint8_t>(v & 0xFF);
  return 2;
}

}  // namespace

// Escritor acotado sobre el buffer de salida.
class Elm327Simulator::Writer {
 public:
  Writer(char* out, size_t capacity) : _out(out), _capacity(capacity) {}
  void put(char c) {
    if (_length < _capacity) _out[_length++] = c;
  }
  void put(const char* s) {
    while (*s) put(*s++);
  }
  size_t length() const { return _length; }

 private:
  char* _out;
  size_t _capacity;
  size_t _length = 0;
};

Elm327Simulator::Elm327Simulator() { _input[0] = '\0'; }

void Elm327Simulator::reset() {
  echo = true;
  linefeeds = true;
  spaces = true;
  headers = false;
  selectedProtocol = 0;
  detectedProtocol = -1;
  header[0] = '\0';
  strcpy(isoBaud, "10");
  strcpy(initAddress, "33");
  _busInitialized = false;
}

size_t Elm327Simulator::receive(const uint8_t* data, size_t length, char* out, size_t capacity) {
  Writer w(out, capacity);
  for (size_t i = 0; i < length; ++i) {
    char c = static_cast<char>(data[i]);
    if (c == '\r') {
      _input[_inputLength] = '\0';
      process(_input, w);
      _inputLength = 0;
    } else if (c != '\n' && _inputLength < sizeof(_input) - 1) {
      _input[_inputLength++] = c;
    }
  }
  return w.length();
}

void Elm327Simulator::process(const char* rawCommand, Writer& w) {
  char command[64];
  size_t n = 0;
  for (const char* p = rawCommand; *p && n < sizeof(command) - 1; ++p) {
    if (*p != ' ') command[n++] = static_cast<char>(toupper(static_cast<unsigned char>(*p)));
  }
  command[n] = '\0';
  if (n == 0) {
    strcpy(command, _last);  // CR vacío repite el último comando
  } else {
    strcpy(_last, command);
  }

  const char* eol = linefeeds ? "\r\n" : "\r";
  if (echo) {
    w.put(rawCommand);
    w.put(eol);
  }
  if (strncmp(command, "AT", 2) == 0) {
    handleAt(command + 2, w);
  } else {
    handleObd(command, w);
  }
  w.put(eol);
  w.put('>');
}

void Elm327Simulator::handleAt(const char* at, Writer& w) {
  const char* eol = linefeeds ? "\r\n" : "\r";
  auto line = [&](const char* text) {
    w.put(text);
    w.put(eol);
  };

  if (strcmp(at, "Z") == 0 || strcmp(at, "WS") == 0) {
    reset();
    line("");
    line("ELM327 v1.5");
    return;
  }
  if (strcmp(at, "I") == 0) return line("ELM327 v1.5");
  if (strcmp(at, "@1") == 0) return line("OBDII to RS232 Interpreter");
  if (strcmp(at, "E0") == 0) { echo = false; return line("OK"); }
  if (strcmp(at, "E1") == 0) { echo = true; return line("OK"); }
  if (strcmp(at, "L0") == 0) { linefeeds = false; return line("OK"); }
  if (strcmp(at, "L1") == 0) { linefeeds = true; return line("OK"); }
  if (strcmp(at, "S0") == 0) { spaces = false; return line("OK"); }
  if (strcmp(at, "S1") == 0) { spaces = true; return line("OK"); }
  if (strcmp(at, "H0") == 0) { headers = false; return line("OK"); }
  if (strcmp(at, "H1") == 0) { headers = true; return line("OK"); }
  if (strcmp(at, "D") == 0) {
    reset();
    return line("OK");
  }
  if (strcmp(at, "PC") == 0) {
    _busInitialized = false;
    return line("OK");
  }
  if (strcmp(at, "RV") == 0) {
    char text[8];
    double volts = 12.4 + 0.2 * sin(platformMillis() / 1000.0);
    int tenths = static_cast<int>(lround(volts * 10));
    snprintf(text, sizeof(text), "%d.%dV", tenths / 10, tenths % 10);
    return line(text);
  }
  if (strcmp(at, "DPN") == 0) {
    char text[4];
    if (detectedProtocol >= 0) {
      snprintf(text, sizeof(text), "%s%X", selectedProtocol == 0 ? "A" : "", detectedProtocol);
    } else if (selectedProtocol == 0) {
      snprintf(text, sizeof(text), "A0");
    } else {
      snprintf(text, sizeof(text), "%X", selectedProtocol);
    }
    return line(text);
  }
  if (strcmp(at, "DP") == 0) {
    int p = detectedProtocol >= 0 ? detectedProtocol : carProtocol;
    const char* name = p == 3   ? "ISO 9141-2"
                       : p == 4 ? "ISO 14230-4 (KWP 5BAUD)"
                       : p == 5 ? "ISO 14230-4 (KWP FAST)"
                       : p == 8 ? "ISO 15765-4 (CAN 11/250)"
                                : "ISO 15765-4 (CAN 11/500)";
    char text[48];
    snprintf(text, sizeof(text), "%s%s", selectedProtocol == 0 ? "AUTO, " : "", name);
    return line(text);
  }
  if (strncmp(at, "SP", 2) == 0 || strncmp(at, "TP", 2) == 0) {
    const char* value = at + 2;
    if (*value == 'A') ++value;
    if (strlen(value) == 1 && isxdigit(static_cast<unsigned char>(value[0]))) {
      int p = isdigit(static_cast<unsigned char>(value[0])) ? value[0] - '0' : value[0] - 'A' + 10;
      if (p <= 0xC) {
        selectedProtocol = static_cast<uint8_t>(p);
        detectedProtocol = -1;
        _busInitialized = false;
        return line("OK");
      }
    }
    return line("?");
  }
  if (strncmp(at, "SH", 2) == 0) {
    snprintf(header, sizeof(header), "%s", at + 2);
    return line("OK");
  }
  if (strncmp(at, "IB", 2) == 0) {
    snprintf(isoBaud, sizeof(isoBaud), "%s", at + 2);
    return line("OK");
  }
  if (strncmp(at, "IIA", 3) == 0) {
    snprintf(initAddress, sizeof(initAddress), "%s", at + 3);
    return line("OK");
  }
  static const char* const kAccepted[] = {"AT", "ST", "CRA", "FC", "CAF", "M", "AL", "WM", "CP"};
  for (const char* prefix : kAccepted) {
    if (strncmp(at, prefix, strlen(prefix)) == 0) return line("OK");
  }
  line("?");
}

void Elm327Simulator::handleObd(const char* command, Writer& w) {
  const char* eol = linefeeds ? "\r\n" : "\r";
  size_t length = strlen(command);
  bool valid = length % 2 == 0 && length > 0;
  for (size_t i = 0; valid && i < length; ++i) valid = isxdigit(static_cast<unsigned char>(command[i])) != 0;
  if (!valid) {
    w.put("?");
    w.put(eol);
    return;
  }

  bool physicalOnly = requiredHeader[0] != '\0';
  bool headerOk = true;
  if (physicalOnly) {
    headerOk = strlen(header) == strlen(requiredHeader);
    for (size_t i = 0; headerOk && header[i]; ++i) {
      headerOk = toupper(static_cast<unsigned char>(header[i])) == toupper(static_cast<unsigned char>(requiredHeader[i]));
    }
  }
  if (selectedProtocol == 0) {
    // La búsqueda automática usa direccionamiento funcional: una ECU que exige cabecera física no contesta.
    if (autoSearchFails || physicalOnly) {
      w.put("SEARCHING...");
      w.put(eol);
      w.put("UNABLE TO CONNECT");
      w.put(eol);
      return;
    }
    if (detectedProtocol < 0) {
      w.put("SEARCHING...");
      w.put(eol);
      detectedProtocol = static_cast<int8_t>(carProtocol);
    }
  } else if (selectedProtocol != carProtocol || !headerOk) {
    if (selectedProtocol >= 3 && selectedProtocol <= 5) {
      w.put("BUS INIT: ...ERROR");
    } else {
      w.put(selectedProtocol == carProtocol ? "NO DATA" : "UNABLE TO CONNECT");
    }
    w.put(eol);
    return;
  } else {
    detectedProtocol = static_cast<int8_t>(carProtocol);
  }
  if (isKLine() && !_busInitialized) {
    w.put("BUS INIT: ...OK");
    w.put(eol);
    _busInitialized = true;
  }

  uint8_t request[16];
  size_t requestLength = length / 2;
  if (requestLength > sizeof(request)) requestLength = sizeof(request);
  for (size_t i = 0; i < requestLength; ++i) {
    unsigned int value = 0;
    char pair[3] = {command[2 * i], command[2 * i + 1], '\0'};
    sscanf(pair, "%x", &value);
    request[i] = static_cast<uint8_t>(value);
  }

  uint8_t payload[OBD_MAX_PAYLOAD];
  bool any = false;
  uint8_t service = request[0];
  auto send = [&](const char* ecuHeader, size_t len) {
    // Direccionamiento físico / K-line: solo contesta el motor.
    if ((isKLine() || physicalOnly) && strcmp(ecuHeader, "7E8") != 0) return;
    if (isKLine()) {
      formatKwp(payload, len, w);
    } else {
      respond(ecuHeader, payload, len, w);
    }
    any = true;
  };
  auto dtcPayload = [&](uint8_t responseService, char codes[][6], uint8_t count) -> size_t {
    size_t n = 0;
    payload[n++] = responseService;
    payload[n++] = count;
    for (uint8_t i = 0; i < count; ++i) {
      uint8_t a = 0, b = 0;
      dtcEncode(codes[i], a, b);
      payload[n++] = a;
      payload[n++] = b;
    }
    return n;
  };

  switch (service) {
    case 0x01:
      if (requestLength >= 2) {
        uint8_t data[8];
        size_t n = engineMode01(request[1], data);
        if (n > 0) {
          payload[0] = 0x41;
          payload[1] = request[1];
          memcpy(payload + 2, data, n);
          send("7E8", n + 2);
        }
        n = transmissionMode01(request[1], data);
        if (n > 0) {
          payload[0] = 0x41;
          payload[1] = request[1];
          memcpy(payload + 2, data, n);
          send("7E9", n + 2);
        }
      }
      break;
    case 0x02:
      if (requestLength >= 3) {
        uint8_t data[8];
        size_t n = freezeFrame(request[1], data);
        if (n > 0) {
          payload[0] = 0x42;
          payload[1] = request[1];
          payload[2] = request[2];
          memcpy(payload + 3, data, n);
          send("7E8", n + 3);
        }
      }
      break;
    case 0x03:
    case 0x07:
    case 0x0A: {
      uint8_t responseService = static_cast<uint8_t>(service + 0x40);
      size_t n = service == 0x03   ? dtcPayload(responseService, confirmed, confirmedCount)
                 : service == 0x07 ? dtcPayload(responseService, pending, pendingCount)
                                   : dtcPayload(responseService, permanent, permanentCount);
      send("7E8", n);
      payload[0] = responseService;
      payload[1] = 0;
      send("7E9", 2);
      break;
    }
    case 0x04:
      confirmedCount = 0;
      pendingCount = 0;
      freezeFrameDtc[0] = '\0';
      payload[0] = 0x44;
      send("7E8", 1);
      send("7E9", 1);
      break;
    case 0x09:
      if (requestLength >= 2 && request[1] == 0x00) {
        const uint8_t data[] = {0x49, 0x00, 0x40, 0x00, 0x00, 0x00};
        memcpy(payload, data, sizeof(data));
        send("7E8", sizeof(data));
      } else if (requestLength >= 2 && request[1] == 0x02) {
        payload[0] = 0x49;
        payload[1] = 0x02;
        payload[2] = 0x01;
        size_t n = strlen(vin);
        memcpy(payload + 3, vin, n);
        send("7E8", n + 3);
      }
      break;
    default:
      break;
  }
  if (!any) {
    w.put("NO DATA");
    w.put(eol);
  }
}

void Elm327Simulator::respond(const char* header, const uint8_t* payload, size_t length, Writer& w) {
  const char* eol = linefeeds ? "\r\n" : "\r";
  uint8_t frames[12][8];
  size_t frameCount = 0;
  if (length <= 7) {
    memset(frames[0], 0x55, 8);
    frames[0][0] = static_cast<uint8_t>(length);
    memcpy(&frames[0][1], payload, length);
    frameCount = 1;
  } else {
    memset(frames[0], 0x55, 8);
    frames[0][0] = static_cast<uint8_t>(0x10 | (length >> 8));
    frames[0][1] = static_cast<uint8_t>(length & 0xFF);
    memcpy(&frames[0][2], payload, 6);
    frameCount = 1;
    size_t index = 6;
    int sequence = 1;
    while (index < length && frameCount < 12) {
      uint8_t* f = frames[frameCount++];
      memset(f, 0x55, 8);
      f[0] = static_cast<uint8_t>(0x20 | (sequence & 0x0F));
      size_t n = length - index < 7 ? length - index : 7;
      memcpy(f + 1, payload + index, n);
      index += n;
      ++sequence;
    }
  }

  auto hex = [&](const uint8_t* data, size_t n) {
    char pair[4];
    for (size_t i = 0; i < n; ++i) {
      snprintf(pair, sizeof(pair), (spaces && i > 0) ? " %02X" : "%02X", data[i]);
      w.put(pair);
    }
  };

  if (headers) {
    for (size_t f = 0; f < frameCount; ++f) {
      w.put(header);
      if (spaces) w.put(' ');
      hex(frames[f], 8);
      w.put(eol);
    }
    return;
  }
  if (frameCount == 1) {
    hex(payload, length);
    w.put(eol);
    return;
  }
  // Sin cabeceras: longitud y líneas numeradas "0:", "1:", …
  char text[8];
  snprintf(text, sizeof(text), "%03X", static_cast<unsigned>(length));
  w.put(text);
  w.put(eol);
  w.put("0: ");
  hex(payload, 6);
  w.put(eol);
  for (size_t i = 6, n = 1; i < length; i += 7, ++n) {
    snprintf(text, sizeof(text), "%X: ", static_cast<unsigned>(n % 16));
    w.put(text);
    hex(payload + i, length - i < 7 ? length - i : 7);
    w.put(eol);
  }
}

void Elm327Simulator::formatKwp(const uint8_t* payload, size_t length, Writer& w) {
  // K-line (ISO 9141 / KWP): cabecera 8L F1 10 + datos + checksum. Códigos de 3 en 3 por línea (sin byte de
  // cantidad) y VIN en 5 líneas de 4 bytes, como un vehículo real.
  const char* eol = linefeeds ? "\r\n" : "\r";
  auto emit = [&](const uint8_t* data, size_t n) {
    uint8_t frame[16];
    size_t f = 0;
    if (headers) {
      frame[f++] = static_cast<uint8_t>(0x80 | n);
      frame[f++] = 0xF1;
      frame[f++] = 0x10;
    }
    for (size_t i = 0; i < n && f < sizeof(frame) - 1; ++i) frame[f++] = data[i];
    if (headers) {
      uint8_t sum = 0;
      for (size_t i = 0; i < f; ++i) sum = static_cast<uint8_t>(sum + frame[i]);
      frame[f++] = sum;
    }
    char pair[4];
    for (size_t i = 0; i < f; ++i) {
      snprintf(pair, sizeof(pair), (spaces && i > 0) ? " %02X" : "%02X", frame[i]);
      w.put(pair);
    }
    w.put(eol);
  };

  uint8_t service = payload[0];
  if (service == 0x43 || service == 0x47 || service == 0x4A) {
    const uint8_t* codes = payload + 2;
    size_t codeBytes = length > 2 ? length - 2 : 0;
    size_t lines = codeBytes == 0 ? 1 : (codeBytes + 5) / 6;
    for (size_t l = 0; l < lines; ++l) {
      uint8_t data[7] = {service, 0, 0, 0, 0, 0, 0};
      for (size_t j = 0; j < 6 && l * 6 + j < codeBytes; ++j) data[1 + j] = codes[l * 6 + j];
      emit(data, 7);
    }
  } else if (service == 0x49 && length > 3 && payload[1] == 0x02) {
    uint8_t vinBytes[24] = {0, 0, 0};
    size_t vinLength = 3;
    for (size_t i = 3; i < length && vinLength < sizeof(vinBytes); ++i) vinBytes[vinLength++] = payload[i];
    for (size_t l = 0; l * 4 < vinLength; ++l) {
      uint8_t data[7] = {0x49, 0x02, static_cast<uint8_t>(l + 1), 0, 0, 0, 0};
      size_t n = 3;
      for (size_t j = 0; j < 4 && l * 4 + j < vinLength; ++j) data[n++] = vinBytes[l * 4 + j];
      emit(data, n);
    }
  } else {
    emit(payload, length);
  }
}

size_t Elm327Simulator::engineMode01(uint8_t pid, uint8_t* out) {
  if (pid % 0x20 == 0) return supportBitmap(kEnginePids, sizeof(kEnginePids), pid, out);
  if (!contains(kEnginePids, sizeof(kEnginePids), pid)) return 0;
  double t = platformMillis() / 1000.0;
  double rpm = 850 + 350 * sin(t / 2);
  double speed = 40 + 40 * sin(t / 7);
  if (speed < 0) speed = 0;
  switch (pid) {
    case 0x01:
      out[0] = static_cast<uint8_t>((confirmedCount > 0 ? 0x80 : 0x00) | confirmedCount);
      out[1] = 0x07;
      out[2] = 0x65;
      out[3] = 0x04;
      return 4;
    case 0x03: out[0] = 0x02; out[1] = 0x00; return 2;
    case 0x04: out[0] = pct(25 + 10 * sin(t)); return 1;
    case 0x05: out[0] = temp(88); return 1;
    case 0x06: out[0] = 128 + 3; return 1;
    case 0x07: out[0] = 128 - 2; return 1;
    case 0x0B: out[0] = 35; return 1;
    case 0x0C: return word(rpm * 4, out);
    case 0x0D: out[0] = static_cast<uint8_t>(speed); return 1;
    case 0x0E: out[0] = (12 + 64) * 2; return 1;
    case 0x0F: out[0] = temp(31); return 1;
    case 0x10: return word((3.5 + rpm / 400) * 100, out);
    case 0x11: out[0] = pct(16 + 5 * sin(t)); return 1;
    case 0x13: out[0] = 0x03; return 1;
    case 0x1C: out[0] = 0x03; return 1;
    case 0x1F: return word(t, out);
    case 0x21: return word(120, out);
    case 0x2F: out[0] = pct(62); return 1;
    case 0x31: return word(3400, out);
    case 0x33: out[0] = 77; return 1;
    case 0x42: return word(14100, out);
    case 0x46: out[0] = temp(24); return 1;
    case 0x51: out[0] = 0x01; return 1;
    case 0x5C: out[0] = temp(95); return 1;
    default: return 0;
  }
}

size_t Elm327Simulator::transmissionMode01(uint8_t pid, uint8_t* out) {
  if (pid % 0x20 == 0) return supportBitmap(kTransmissionPids, sizeof(kTransmissionPids), pid, out);
  if (pid != 0x01) return 0;
  memset(out, 0, 4);
  return 4;
}

size_t Elm327Simulator::freezeFrame(uint8_t pid, uint8_t* out) {
  if (pid % 0x20 == 0) return supportBitmap(kFreezePids, sizeof(kFreezePids), pid, out);
  switch (pid) {
    case 0x02:
      if (freezeFrameDtc[0] == '\0') {
        out[0] = 0;
        out[1] = 0;
      } else {
        dtcEncode(freezeFrameDtc, out[0], out[1]);
      }
      return 2;
    case 0x04: out[0] = pct(78); return 1;
    case 0x05: out[0] = temp(92); return 1;
    case 0x0C: return word(2450 * 4, out);
    case 0x0D: out[0] = 64; return 1;
    case 0x11: out[0] = pct(41); return 1;
    default: return 0;
  }
}

// ---------------------------------------------------------------- SimulatorTransport

size_t SimulatorTransport::write(const uint8_t* data, size_t length) {
  // Compacta lo pendiente al inicio del buffer y agrega la respuesta.
  if (_head > 0) {
    memmove(_out, _out + _head, _tail - _head);
    _tail -= _head;
    _head = 0;
  }
  _tail += simulator.receive(data, length, _out + _tail, sizeof(_out) - _tail);
  return length;
}

int SimulatorTransport::read() {
  if (_head >= _tail) return -1;
  return static_cast<uint8_t>(_out[_head++]);
}

}  // namespace obd
