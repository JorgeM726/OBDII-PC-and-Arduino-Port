#pragma once
// Transporte WiFi para adaptadores ELM327 WiFi (UNO R4 WiFi, librería WiFiS3).
// El adaptador crea su propia red (p. ej. "WiFi_OBDII", normalmente abierta) y escucha en
// 192.168.0.10:35000. El UNO R4 se une a esa red y abre un socket TCP.
// Nota: el UNO R4 WiFi no puede usar WiFi y BLE al mismo tiempo.

#include <Arduino.h>
#include <WiFiS3.h>

#include "obd/ObdTransport.h"

namespace obd {

class ObdWifiTransport : public ObdTransport {
 public:
  // Se une a la red del adaptador. password = nullptr para redes abiertas.
  bool connectNetwork(const char* ssid, const char* password = nullptr, uint32_t timeoutMs = 20000) {
    if (WiFi.status() == WL_NO_MODULE) return false;
    if (password != nullptr && *password) {
      WiFi.begin(ssid, password);
    } else {
      WiFi.begin(ssid);
    }
    uint32_t start = millis();
    while (WiFi.status() != WL_CONNECTED && millis() - start < timeoutMs) delay(250);
    return WiFi.status() == WL_CONNECTED;
  }

  bool connect(const char* host = "192.168.0.10", uint16_t port = 35000) {
    _client.stop();
    bool ok = _client.connect(host, port);
    snprintf(_description, sizeof(_description), "WiFi %s:%u", host, static_cast<unsigned>(port));
    return ok;
  }

  void disconnect() { _client.stop(); }

  bool isConnected() override { return _client.connected(); }

  size_t write(const uint8_t* data, size_t length) override { return _client.write(data, length); }

  int read() override { return _client.available() > 0 ? _client.read() : -1; }

  void discardInput() override {
    while (_client.available() > 0) _client.read();
  }

  const char* description() const override { return _description; }

 private:
  WiFiClient _client;
  char _description[48] = "WiFi (sin conectar)";
};

}  // namespace obd
