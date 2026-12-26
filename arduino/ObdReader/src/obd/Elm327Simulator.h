#pragma once
// Emulador de un ELM327 conectado a un auto CAN de 11 bits (motor 7E8 + transmisión 7E9).
// Es el mismo vehículo que el simulador de la versión de PC (Elm327Simulator.cs).

#include "ObdConfig.h"
#include "ObdTransport.h"

namespace obd {

class Elm327Simulator {
 public:
  Elm327Simulator();

  // Recibe bytes; cada '\r' procesa un comando y agrega la respuesta a `out`.
  // Devuelve cuántos bytes se escribieron.
  size_t receive(const uint8_t* data, size_t length, char* out, size_t capacity);

  // Escenario
  bool autoSearchFails = false;  // simula un clon cuya búsqueda automática (ATSP0) falla
  uint8_t carProtocol = 6;       // 6 = CAN 11/500; 3, 4 o 5 = K-line
  // Si no está vacío, la ECU solo responde con esta cabecera (ATSH): "8110F1" = K-line con direccionamiento
  // físico; "7E0" = ECU CAN que ignora la petición funcional 7DF. Para probar la búsqueda profunda (spec §3b).
  char requiredHeader[12] = "";
  char confirmed[4][6] = {"P0301", "P0420"};
  uint8_t confirmedCount = 2;
  char pending[4][6] = {"P0171"};
  uint8_t pendingCount = 1;
  char permanent[4][6] = {"P0420"};
  uint8_t permanentCount = 1;
  char freezeFrameDtc[6] = "P0301";
  char vin[18] = "1SIMOBD2PC0000001";

  // Estado del "chip" (público para las pruebas)
  bool echo = true;
  bool linefeeds = true;
  bool spaces = true;
  bool headers = false;
  uint8_t selectedProtocol = 0;
  int8_t detectedProtocol = -1;
  char header[12] = "";      // último ATSH ("" = cabecera por defecto)
  char isoBaud[4] = "10";    // ATIB
  char initAddress[4] = "33";  // ATIIA

 private:
  class Writer;
  bool isKLine() const { return carProtocol >= 3 && carProtocol <= 5; }
  void formatKwp(const uint8_t* payload, size_t length, Writer& w);
  bool _busInitialized = false;
  void process(const char* rawCommand, Writer& w);
  void handleAt(const char* at, Writer& w);
  void handleObd(const char* command, Writer& w);
  void respond(const char* header, const uint8_t* payload, size_t length, Writer& w);
  size_t engineMode01(uint8_t pid, uint8_t* out);
  size_t transmissionMode01(uint8_t pid, uint8_t* out);
  size_t freezeFrame(uint8_t pid, uint8_t* out);
  void reset();

  char _input[64];
  size_t _inputLength = 0;
  char _last[64] = "";
};

// Transporte en memoria conectado al simulador.
class SimulatorTransport : public ObdTransport {
 public:
  Elm327Simulator simulator;

  // Vuelve al estado inicial (vehículo con códigos, adaptador recién encendido).
  void reset() {
    simulator = Elm327Simulator();
    _head = _tail = 0;
  }

  bool isConnected() override { return true; }
  size_t write(const uint8_t* data, size_t length) override;
  int read() override;
  void discardInput() override { _head = _tail = 0; }
  const char* description() const override { return "Simulador ELM327 (sin hardware)"; }

 private:
  char _out[OBD_RX_BUFFER_SIZE];
  size_t _head = 0;
  size_t _tail = 0;
};

}  // namespace obd
