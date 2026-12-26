#pragma once
// Canal de bytes hacia el adaptador (BLE, WiFi, UART o simulador). No sabe nada del ELM327.

#include <stddef.h>
#include <stdint.h>

namespace obd {

class ObdTransport {
 public:
  virtual ~ObdTransport() {}

  virtual bool isConnected() = 0;

  // Escribe los bytes (en bloques de 20 como mucho, spec §1).
  virtual size_t write(const uint8_t* data, size_t length) = 0;

  // Devuelve el siguiente byte recibido o -1 si no hay ninguno. No bloquea.
  virtual int read() = 0;

  // Procesa eventos pendientes (en BLE llama a BLE.poll()). Se invoca mientras se espera respuesta.
  virtual void poll() {}

  // Descarta lo que haya pendiente de leer.
  virtual void discardInput() {
    while (read() >= 0) {
    }
  }

  virtual const char* description() const = 0;
};

}  // namespace obd
