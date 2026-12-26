// ObdReader – Códigos de falla
// Lee códigos confirmados (03), pendientes (07) y permanentes (0A), y el estado de la luz MIL.
// En el Monitor Serie (115200): 'r' = volver a leer, 'b' = borrar códigos (pide confirmación).
//
// Transporte: 1 = adaptador Bluetooth LE, 2 = adaptador WiFi, 3 = simulador (sin hardware)
#ifndef OBD_TRANSPORT
#define OBD_TRANSPORT 3
#endif

#include <ObdReader.h>

#if OBD_TRANSPORT == 1
#include <ObdBleTransport.h>
obd::ObdBleTransport transport;
const char* BLE_FILTER = nullptr;  // parte del nombre ("OBDII") o MAC; nullptr = el primero que parezca OBD
#elif OBD_TRANSPORT == 2
#include <ObdWifiTransport.h>
obd::ObdWifiTransport transport;
const char* WIFI_SSID = "WiFi_OBDII";  // red que crea el adaptador
const char* WIFI_PASSWORD = nullptr;   // nullptr si es abierta
#else
obd::SimulatorTransport transport;
#endif

obd::ObdClient client(transport);
obd::Dtc dtcs[24];
bool ready = false;

void printProgress(const char* message, void*) { Serial.println(message); }

bool connectTransport() {
#if OBD_TRANSPORT == 1
  Serial.println("Buscando el adaptador Bluetooth LE...");
  return transport.connect(BLE_FILTER);
#elif OBD_TRANSPORT == 2
  Serial.print("Conectando a la red ");
  Serial.println(WIFI_SSID);
  return transport.connectNetwork(WIFI_SSID, WIFI_PASSWORD) && transport.connect();
#else
  return true;
#endif
}

void readCodes() {
  obd::MonitorStatus status;
  if (client.readMonitorStatus(status)) {
    char summary[64];
    obd::monitorStatusSummary(status, summary, sizeof(summary));
    Serial.print("Estado: ");
    Serial.println(summary);
  }

  int count = client.readDtcs(dtcs, sizeof(dtcs) / sizeof(dtcs[0]));
  if (count < 0) {
    Serial.print("Error al leer códigos: ");
    Serial.println(client.lastErrorText());
    return;
  }
  if (count == 0) {
    Serial.println("Sin códigos de falla.");
    return;
  }
  Serial.print(count);
  Serial.println(" código(s):");
  char description[128];
  for (int i = 0; i < count; ++i) {
    obd::dtcDescribe(dtcs[i].code, description, sizeof(description));
    Serial.print("  ");
    Serial.print(dtcs[i].code);
    Serial.print("  [");
    Serial.print(obd::dtcKindName(dtcs[i].kind));
    Serial.print(", ECU ");
    Serial.print(dtcs[i].ecu);
    Serial.print("]  ");
    Serial.println(description);
  }
}

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  Serial.println();
  Serial.println("=== ObdReader: códigos de falla ===");

  if (!connectTransport()) {
    Serial.println("No se pudo conectar con el adaptador.");
    return;
  }
  Serial.print("Transporte: ");
  Serial.println(transport.description());

  if (!client.begin(0, printProgress)) {
    Serial.print("Error: ");
    Serial.println(client.lastErrorText());
    return;
  }
  Serial.print("Adaptador: ");
  Serial.println(client.adapterVersion());
  Serial.print("Protocolo: ");
  Serial.println(obd::protocolName(client.protocol()));
  if (client.unsupportedAtCommands()[0]) {
    Serial.print("Comandos AT no soportados (¿clon?): ");
    Serial.println(client.unsupportedAtCommands());
  }
  ready = true;
  readCodes();
  Serial.println("\n'r' = leer de nuevo, 'b' = borrar códigos");
}

void loop() {
  if (!ready || !Serial.available()) return;
  char c = Serial.read();
  if (c == 'r') {
    readCodes();
  } else if (c == 'b') {
    Serial.println("Borrar apaga la MIL, borra el freeze frame y reinicia los monitores.");
    Serial.println("Llave en ON y motor APAGADO. Escribe 's' para confirmar.");
    uint32_t start = millis();
    while (!Serial.available() && millis() - start < 15000) {
    }
    if (Serial.available() && Serial.read() == 's') {
      Serial.println(client.clearDtcs() ? "Códigos borrados." : "La ECU no confirmó el borrado.");
      readCodes();
    } else {
      Serial.println("Cancelado.");
    }
  }
}
