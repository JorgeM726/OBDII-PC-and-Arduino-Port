#pragma once
// Diálogo de bajo nivel con un ELM327: comando + '\r', lectura hasta '>', half-duplex.
// Ver spec/PROTOCOL.md §2.

#include "ObdConfig.h"
#include "ObdTransport.h"

namespace obd {

// direction: '>' enviado, '<' recibido (una llamada por línea limpia), '!' aviso.
typedef void (*ObdTrafficFn)(char direction, const char* text, void* context);

class Elm327 {
 public:
  enum class Status : uint8_t {
    Ok,
    Timeout,
    Blocked,  // solo lectura: no se envió
    Reset,    // el adaptador se reinició solo y perdió su configuración: hay que volver a conectar (begin)
  };

  explicit Elm327(ObdTransport& transport) : _transport(transport) {}

  // Solo deja pasar los comandos de ReadOnlyCommands.h (spec §2b); los demás devuelven Status::Blocked sin enviarse.
  void setReadOnly(bool readOnly) { _readOnly = readOnly; }

  // Envía el comando y espera el prompt. Las líneas limpias quedan en lines()/line(i).
  // Nunca escribe si el adaptador no terminó el comando anterior (spec §2).
  Status send(const char* command, uint32_t timeoutMs = 3000) { return send(command, timeoutMs, false); }

  size_t lineCount() const { return _lineCount; }
  const char* lines() const { return _buffer; }  // cadenas consecutivas terminadas en '\0'
  const char* line(size_t index) const;

  // Une las líneas con `separator` (útil para mostrar ATI, ATRV, ATDP).
  size_t joinLines(const char* separator, char* out, size_t capacity) const;

  bool responseOverflowed() const { return _overflow; }

  void setTrafficLogger(ObdTrafficFn fn, void* context) {
    _logger = fn;
    _loggerContext = context;
  }

  ObdTransport& transport() { return _transport; }

  // Limpieza de la respuesta (spec §2), en el mismo buffer. Devuelve los bytes usados;
  // en `lineCount` deja cuántas líneas quedaron (cadenas consecutivas terminadas en '\0').
  // `buffer` necesita al menos length + 1 bytes.
  static size_t cleanResponse(char* buffer, size_t length, const char* command, size_t* lineCount);

 private:
  friend class ObdClient;

  // Como send(), y además permite la configuración del adaptador en solo lectura.
  Status sendSetup(const char* command, uint32_t timeoutMs = 3000) { return send(command, timeoutMs, true); }

  Status send(const char* command, uint32_t timeoutMs, bool connecting);
  bool resync(bool connecting, bool* restarted);
  bool takePending(bool connecting);
  bool readLate(uint32_t timeoutMs, bool connecting, bool* restarted, const char* echo = nullptr);
  bool announcesReset(bool connecting) const;
  void waitForQuiet();

  void log(char direction, const char* text) {
    if (_logger) _logger(direction, text, _loggerContext);
  }

  ObdTransport& _transport;
  char _buffer[OBD_RX_BUFFER_SIZE];
  size_t _lineCount = 0;
  bool _overflow = false;
  bool _readOnly = false;
  bool _answerPending = false;
  bool _needsSetup = false;
  bool _echoOff = false;
  ObdTrafficFn _logger = nullptr;
  void* _loggerContext = nullptr;
};

}  // namespace obd
