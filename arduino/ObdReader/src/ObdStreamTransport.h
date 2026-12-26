#pragma once
// Transporte por puerto serie: un ELM327/STN cableado a Serial1 (pines 0/1 del UNO R4)
// o cualquier otro Stream. Fragmenta las escrituras en bloques de 20 bytes (spec §1).

#include <Arduino.h>

#include "obd/ObdTransport.h"

namespace obd {

class ObdStreamTransport : public ObdTransport {
 public:
  explicit ObdStreamTransport(Stream& stream, const char* description = "UART") : _stream(stream), _desc(description) {}

  bool isConnected() override { return true; }

  size_t write(const uint8_t* data, size_t length) override {
    size_t written = 0;
    while (written < length) {
      size_t n = length - written < kChunk ? length - written : kChunk;
      written += _stream.write(data + written, n);
    }
    return written;
  }

  int read() override { return _stream.available() > 0 ? _stream.read() : -1; }

  const char* description() const override { return _desc; }

 private:
  static const size_t kChunk = 20;
  Stream& _stream;
  const char* _desc;
};

}  // namespace obd
