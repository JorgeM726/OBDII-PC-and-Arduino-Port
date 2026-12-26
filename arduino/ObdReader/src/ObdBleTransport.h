#pragma once
// Transporte Bluetooth LE para adaptadores ELM327 BLE (Vgate, Veepeak, vLinker, OBDLink CX, …).
// Usa ArduinoBLE; en el UNO R4 WiFi el radio BLE es el ESP32-S3.
// Nota: el UNO R4 WiFi no puede usar WiFi y BLE al mismo tiempo.
//
// Perfiles conocidos (spec/PROTOCOL.md §1): FFF0/FFF1/FFF2, FFE0/FFE1/FFE1, 18F0/2AF0/2AF1.
// Si el adaptador no usa ninguno, se prueba cada par notify/write enviando "ATZ" y esperando "ELM" o '>'.

#include <Arduino.h>
#include <ArduinoBLE.h>

#include "obd/ObdTransport.h"

namespace obd {

class ObdBleTransport : public ObdTransport {
 public:
  // Inicia el radio BLE. Devuelve false si el módulo no responde.
  bool begin() {
    if (!_started) _started = BLE.begin();
    return _started;
  }

  // Busca y se conecta al adaptador.
  //   filter: parte del nombre ("OBDII", "VEEPEAK") o dirección MAC ("aa:bb:cc:dd:ee:ff").
  //           nullptr = el primer dispositivo que parezca un adaptador OBD.
  bool connect(const char* filter = nullptr, uint32_t scanTimeoutMs = 15000) {
    if (!begin()) return false;
    disconnect();
    s_instance = this;
    BLE.scan();
    uint32_t start = millis();
    while (millis() - start < scanTimeoutMs) {
      BLEDevice device = BLE.available();
      if (!device) {
        BLE.poll();
        continue;
      }
      if (!looksLikeAdapter(device, filter)) continue;
      BLE.stopScan();
      if (device.connect()) {
        if (device.discoverAttributes()) {
          _peripheral = device;
          if (selectCharacteristics()) {
            snprintf(_description, sizeof(_description), "BLE %s (%s) perfil %s", device.localName().c_str(),
                     device.address().c_str(), _profile);
            return true;
          }
        }
        device.disconnect();
      }
      _peripheral = BLEDevice();
      BLE.scan();
    }
    BLE.stopScan();
    return false;
  }

  void disconnect() {
    if (_peripheral && _peripheral.connected()) _peripheral.disconnect();
    _peripheral = BLEDevice();
    _head = _tail = 0;
  }

  bool isConnected() override { return _peripheral && _peripheral.connected(); }

  size_t write(const uint8_t* data, size_t length) override {
    if (!isConnected()) return 0;
    bool withResponse = (_tx.properties() & BLEWriteWithoutResponse) == 0;
    for (size_t offset = 0; offset < length; offset += kChunk) {
      size_t n = length - offset < kChunk ? length - offset : kChunk;
      if (!_tx.writeValue(data + offset, static_cast<int>(n), withResponse)) return offset;
    }
    return length;
  }

  int read() override {
    if (_head == _tail) return -1;
    uint8_t c = _buffer[_tail];
    _tail = (_tail + 1) % sizeof(_buffer);
    return c;
  }

  void poll() override { BLE.poll(); }

  void discardInput() override {
    BLE.poll();
    _head = _tail = 0;
  }

  const char* description() const override { return _description; }

  const char* profile() const { return _profile; }

 private:
  static const size_t kChunk = 20;  // MTU por defecto (23) - 3 bytes de cabecera ATT

  struct Profile {
    const char* service;
    const char* notify;
    const char* write;
    const char* name;
  };

  inline static ObdBleTransport* s_instance = nullptr;

  static void onNotify(BLEDevice, BLECharacteristic characteristic) {
    if (s_instance) s_instance->push(characteristic.value(), characteristic.valueLength());
  }

  void push(const uint8_t* data, int length) {
    for (int i = 0; i < length; ++i) {
      size_t next = (_head + 1) % sizeof(_buffer);
      if (next == _tail) return;  // buffer lleno: se descarta (no debería pasar con respuestas ELM)
      _buffer[_head] = data[i];
      _head = next;
    }
  }

  static bool containsIgnoreCase(const String& text, const char* needle) {
    String a = text;
    String b = needle;
    a.toUpperCase();
    b.toUpperCase();
    return a.indexOf(b) >= 0;
  }

  static bool looksLikeAdapter(BLEDevice& device, const char* filter) {
    String name = device.localName();
    if (filter != nullptr && *filter) {
      return containsIgnoreCase(name, filter) || device.address().equalsIgnoreCase(filter);
    }
    static const char* const kServices[] = {"fff0", "ffe0", "18f0"};
    for (int i = 0; i < device.advertisedServiceUuidCount(); ++i) {
      String uuid = device.advertisedServiceUuid(i);
      for (const char* s : kServices) {
        if (uuid.equalsIgnoreCase(s)) return true;
      }
    }
    static const char* const kNames[] = {"OBD", "ELM", "VLINK", "V-LINK", "VEEPEAK", "VIECAR", "KIWI", "VGATE", "ICAR"};
    for (const char* n : kNames) {
      if (containsIgnoreCase(name, n)) return true;
    }
    return false;
  }

  static bool canNotify(BLECharacteristic& c) { return (c.properties() & (BLENotify | BLEIndicate)) != 0; }
  static bool canWrite(BLECharacteristic& c) { return (c.properties() & (BLEWrite | BLEWriteWithoutResponse)) != 0; }

  bool use(BLECharacteristic rx, BLECharacteristic tx, const char* profile) {
    rx.setEventHandler(BLEUpdated, onNotify);
    if (!rx.subscribe()) return false;
    _rx = rx;
    _tx = tx;
    snprintf(_profile, sizeof(_profile), "%s", profile);
    return true;
  }

  bool selectCharacteristics() {
    static const Profile kProfiles[] = {
        {"fff0", "fff1", "fff2", "FFF0"},
        {"ffe0", "ffe1", "ffe1", "FFE0"},
        {"18f0", "2af0", "2af1", "18F0"},
    };
    for (const Profile& p : kProfiles) {
      BLEService service = _peripheral.service(p.service);
      if (!service) continue;
      BLECharacteristic rx = service.characteristic(p.notify);
      BLECharacteristic tx = service.characteristic(p.write);
      if (rx && tx && canNotify(rx) && canWrite(tx) && use(rx, tx, p.name)) return true;
    }

    // Autodetección: cada par (notify, write) de cada servicio, probado con "ATZ".
    for (int s = 0; s < _peripheral.serviceCount(); ++s) {
      BLEService service = _peripheral.service(s);
      for (int i = 0; i < service.characteristicCount(); ++i) {
        BLECharacteristic rx = service.characteristic(i);
        if (!canNotify(rx)) continue;
        for (int j = 0; j < service.characteristicCount(); ++j) {
          BLECharacteristic tx = service.characteristic(j);
          if (!canWrite(tx)) continue;
          if (!use(rx, tx, "autodetectado")) continue;
          if (probeElm()) {
            snprintf(_profile, sizeof(_profile), "%s", service.uuid());
            return true;
          }
          rx.unsubscribe();
        }
      }
    }
    return false;
  }

  bool probeElm() {
    _head = _tail = 0;
    const uint8_t atz[] = {'A', 'T', 'Z', '\r'};
    write(atz, sizeof(atz));
    uint32_t start = millis();
    while (millis() - start < 1000) BLE.poll();
    char seen[64];
    size_t n = 0;
    int c;
    while ((c = read()) >= 0 && n < sizeof(seen) - 1) seen[n++] = static_cast<char>(toupper(c));
    seen[n] = '\0';
    _head = _tail = 0;
    return strstr(seen, "ELM") != nullptr || strchr(seen, '>') != nullptr;
  }

  bool _started = false;
  BLEDevice _peripheral;
  BLECharacteristic _rx;
  BLECharacteristic _tx;
  uint8_t _buffer[512];
  volatile size_t _head = 0;
  volatile size_t _tail = 0;
  char _profile[40] = "";
  char _description[80] = "BLE (sin conectar)";
};

}  // namespace obd
