// ObdReader – Información del vehículo
// VIN, monitores de readiness, freeze frame y voltaje en el conector OBD.
//
// Transporte: 1 = adaptador Bluetooth LE, 2 = adaptador WiFi, 3 = simulador (sin hardware)
#ifndef OBD_TRANSPORT
#define OBD_TRANSPORT 3
#endif

#include <ObdReader.h>

#if OBD_TRANSPORT == 1
#include <ObdBleTransport.h>
obd::ObdBleTransport transport;
const char* BLE_FILTER = nullptr;
#elif OBD_TRANSPORT == 2
#include <ObdWifiTransport.h>
obd::ObdWifiTransport transport;
const char* WIFI_SSID = "WiFi_OBDII";
const char* WIFI_PASSWORD = nullptr;
#else
obd::SimulatorTransport transport;
#endif

obd::ObdClient client(transport);
obd::FreezeFrame freezeFrame;  // ~900 bytes: global para no llenar la pila

bool connectTransport() {
#if OBD_TRANSPORT == 1
  return transport.connect(BLE_FILTER);
#elif OBD_TRANSPORT == 2
  return transport.connectNetwork(WIFI_SSID, WIFI_PASSWORD) && transport.connect();
#else
  return true;
#endif
}

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  Serial.println("\n=== ObdReader: información del vehículo ===");
  if (!connectTransport() || !client.begin()) {
    Serial.print("No se pudo iniciar: ");
    Serial.println(client.lastErrorText());
    return;
  }

  char text[64];
  if (client.readBatteryVoltage(text, sizeof(text))) {
    Serial.print("Batería: ");
    Serial.println(text);
  }

  char vin[18];
  Serial.print("VIN: ");
  Serial.println(client.readVin(vin, sizeof(vin)) ? vin : "(el vehículo no lo reporta por OBD)");

  obd::MonitorStatus status;
  if (client.readMonitorStatus(status)) {
    obd::monitorStatusSummary(status, text, sizeof(text));
    Serial.print("\n");
    Serial.print(text);
    Serial.print(" — encendido por ");
    Serial.println(obd::monitorIgnitionType(status));
    Serial.println("Monitores de readiness:");
    for (uint8_t i = 0; i < status.monitorCount; ++i) {
      const obd::MonitorInfo& m = status.monitors[i];
      if (!m.available) continue;
      Serial.print(m.complete ? "  [OK]         " : "  [INCOMPLETO] ");
      Serial.println(m.name);
    }
  }

  Serial.println("\nFreeze frame:");
  if (!client.readFreezeFrame(freezeFrame)) {
    Serial.println("  (no disponible)");
  } else if (!freezeFrame.hasDtc) {
    Serial.println("  No hay freeze frame guardado.");
  } else {
    char description[128];
    obd::dtcDescribe(freezeFrame.dtc, description, sizeof(description));
    Serial.print("  Guardado por ");
    Serial.print(freezeFrame.dtc);
    Serial.print(": ");
    Serial.println(description);
    for (uint8_t i = 0; i < freezeFrame.readingCount; ++i) {
      const obd::PidReading& r = freezeFrame.readings[i];
      Serial.print("  ");
      Serial.print(r.name);
      Serial.print(": ");
      if (r.hasValue) {
        Serial.print(r.value, r.decimals > 0 ? r.decimals : 0);
        Serial.print(' ');
        Serial.println(r.unit);
      } else {
        Serial.println(r.text);
      }
    }
  }
}

void loop() {}
