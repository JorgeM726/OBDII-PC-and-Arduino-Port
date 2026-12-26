// ObdReader – Datos en vivo
// Consulta qué PIDs soporta el vehículo y muestra en bucle los más comunes que estén disponibles.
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
obd::PidBitmap supported;
bool ready = false;

// RPM, velocidad, refrigerante, carga, acelerador, aire de admisión, voltaje, combustible
const uint8_t WATCH[] = {0x0C, 0x0D, 0x05, 0x04, 0x11, 0x0F, 0x42, 0x2F};

bool connectTransport() {
#if OBD_TRANSPORT == 1
  return transport.connect(BLE_FILTER);
#elif OBD_TRANSPORT == 2
  return transport.connectNetwork(WIFI_SSID, WIFI_PASSWORD) && transport.connect();
#else
  return true;
#endif
}

void printReading(const obd::PidReading& r) {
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

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  Serial.println("\n=== ObdReader: datos en vivo ===");
  if (!connectTransport() || !client.begin()) {
    Serial.print("No se pudo iniciar: ");
    Serial.println(client.lastErrorText());
    return;
  }
  Serial.print("Protocolo: ");
  Serial.println(obd::protocolName(client.protocol()));
  if (!client.readSupportedPids(supported)) {
    Serial.println("No se pudo leer la lista de PIDs soportados.");
    return;
  }
  Serial.print("El vehículo soporta ");
  Serial.print(supported.count());
  Serial.println(" parámetros del modo 01.");
  ready = true;
}

void loop() {
  if (!ready) return;
  uint32_t start = millis();
  Serial.println("----");
  for (uint8_t pid : WATCH) {
    if (!supported.has(pid)) continue;
    obd::PidReading reading;
    if (client.readPid(pid, reading)) {
      printReading(reading);
    } else if (client.lastError() == obd::ObdError::AdapterReset) {
      // Suele pasar al dar marcha: perdió su configuración y no contesta hasta volver a conectar.
      Serial.println("El adaptador se reinició. Conectando otra vez...");
      while (!client.begin()) {
        Serial.println(client.lastErrorText());
        delay(2000);
      }
      return;
    }
  }
  Serial.print("  (ciclo de ");
  Serial.print(millis() - start);
  Serial.println(" ms)");
  delay(500);
}
