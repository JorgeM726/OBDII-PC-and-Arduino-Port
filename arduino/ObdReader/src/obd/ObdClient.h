#pragma once
// Cliente OBD-II de alto nivel (equivalente a ObdClient en la versión de PC).

#include "Dtc.h"
#include "Elm327.h"
#include "MonitorStatus.h"
#include "Pids.h"
#include "Protocols.h"
#include "ResponseParser.h"
#include "SpecTables.h"

namespace obd {

enum class ObdError : uint8_t {
  None,
  Timeout,        // el adaptador no respondió a tiempo
  NotRecognized,  // el adaptador respondió '?'
  BusError,       // UNABLE TO CONNECT, CAN ERROR, BUS ERROR, …
  Stopped,        // respuesta interrumpida (STOPPED) dos veces
  NoProtocol,     // el vehículo no respondió con ningún protocolo
  ReadOnly,       // la conexión es de solo lectura y el comando no lo es: no se envió
  AdapterReset,   // el adaptador se reinició solo (p. ej. al dar marcha): hay que volver a llamar a begin()
};

typedef void (*ObdProgressFn)(const char* message, void* context);

struct FreezeFrame {
  char ecu[OBD_ECU_LEN];
  bool hasDtc;
  char dtc[6];
  uint8_t readingCount;
  PidReading readings[OBD_MAX_FREEZE_READINGS];
};

class ObdClient {
 public:
  explicit ObdClient(ObdTransport& transport);

  // Reinicia y configura el adaptador y detecta el protocolo (spec §3).
  // requestedProtocol: 0 = automático, 1-9 = forzar.
  // deepSearch: si la búsqueda estándar falla, prueba las variantes de spec/protocol-variants.csv (spec §3b).
  bool begin(uint8_t requestedProtocol = 0, ObdProgressFn progress = nullptr, void* context = nullptr,
             bool deepSearch = false);

  // Como begin(), pero aplica directamente una variante conocida (p. ej. "kwp-fast-8110f1").
  bool beginWithVariant(const char* variantId, ObdProgressFn progress = nullptr, void* context = nullptr);

  // Variante activa si se conectó por búsqueda profunda o con beginWithVariant(); nullptr si no.
  const ProtocolVariant* activeVariant() const { return _variant; }

  uint8_t protocol() const { return _protocol; }
  ProtocolFamily family() const { return protocolFamily(_protocol); }
  bool isCan() const { return isCanFamily(family()); }
  const char* adapterVersion() const { return _adapterVersion; }
  const char* protocolDescription() const { return _protocolDescription; }
  const char* unsupportedAtCommands() const { return _unsupported; }  // "ATAT1, ATL0" o ""

  ObdError lastError() const { return _lastError; }
  const char* lastErrorText() const { return _lastErrorText; }

  Elm327& elm() { return _elm; }

  // Petición OBD en hex (p. ej. "010C"). Devuelve la cantidad de mensajes (0 = NO DATA) o -1 si hay error.
  int request(const char* command, uint32_t timeoutMs = 3000);
  const ObdMessage* messages() const { return _messages; }
  size_t messageCount() const { return _messageCount; }

  bool readSupportedPids(PidBitmap& out);

  // Lee un PID del modo 01 (primera ECU que conteste). false si nadie contestó o hubo error.
  bool readPid(uint8_t pid, PidReading& out);
  // Una lectura por cada ECU que conteste. Devuelve la cantidad o -1.
  int readPid(uint8_t pid, PidReading* out, size_t maxOut);

  // Confirmados (03) + pendientes (07) + permanentes (0A). Devuelve la cantidad o -1.
  int readDtcs(Dtc* out, size_t maxOut);
  int readDtcs(uint8_t service, DtcKind kind, Dtc* out, size_t maxOut);

  // Modo 04: borra códigos, apaga la MIL, borra el freeze frame y reinicia los monitores.
  // Con elm().setReadOnly(true) no envía nada y el error es ObdError::ReadOnly.
  bool clearDtcs();

  bool readVin(char* out, size_t capacity);
  bool readMonitorStatus(MonitorStatus& out);
  bool readFreezeFrame(FreezeFrame& out);
  bool readBatteryVoltage(char* out, size_t capacity);

 private:
  bool setupAdapter(ObdProgressFn progress, void* context);
  bool resetAdapter();
  int requestOnce(const char* command, uint32_t timeoutMs);
  int requestPatiently(const char* command);

  // El último error no es del vehículo sino del adaptador: seguir buscando no sirve, y hay que conservarlo.
  bool adapterFailed() const { return _lastError == ObdError::Timeout || _lastError == ObdError::AdapterReset; }
  bool sendAt(const char* command, bool* supported = nullptr);
  bool detectProtocol(uint8_t requested, bool deepSearch, ObdProgressFn progress, void* context);
  bool tryProtocol(uint8_t protocol);
  bool tryVariant(const ProtocolVariant& variant);
  bool finishBegin();
  bool probe(uint32_t timeoutMs);
  void wait(uint32_t ms);
  void setError(ObdError error, const char* text);
  void setError(Elm327::Status status, const char* command);

  Elm327 _elm;
  uint8_t _protocol = 0;
  const ProtocolVariant* _variant = nullptr;
  char _adapterVersion[40] = "";
  char _protocolDescription[64] = "";
  char _unsupported[64] = "";
  ObdError _lastError = ObdError::None;
  char _lastErrorText[64] = "";
  ObdMessage _messages[OBD_MAX_MESSAGES];
  size_t _messageCount = 0;
};

}  // namespace obd
