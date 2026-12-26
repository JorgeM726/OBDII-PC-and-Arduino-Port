// ObdReader – Búsqueda profunda de protocolo
// Para vehículos que no responden con los protocolos estándar (frecuente en Suzuki y otros con K-line):
// prueba los 9 protocolos del ELM327 y, si ninguno responde, las variantes de spec/protocol-variants.csv
// (CAN con direccionamiento físico; K-line con otra velocidad, dirección de despertar o cabecera).
// Puede tardar unos minutos. Al terminar indica qué variante usar con beginWithVariant().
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

void printProgress(const char* message, void*) {
  Serial.print("[");
  Serial.print(millis() / 1000);
  Serial.print(" s] ");
  Serial.println(message);
}

// Muestra en el Monitor Serie lo que responde el adaptador (útil para diagnosticar).
void printTraffic(char direction, const char* text, void*) {
  if (direction == '<') {
    Serial.print("      << ");
    Serial.println(text);
  }
}

bool connectTransport() {
#if OBD_TRANSPORT == 1
  return transport.connect(BLE_FILTER);
#elif OBD_TRANSPORT == 2
  return transport.connectNetwork(WIFI_SSID, WIFI_PASSWORD) && transport.connect();
#else
  // Simula un vehículo K-line que solo responde con cabecera física 81 10 F1.
  transport.simulator.carProtocol = 5;
  strcpy(transport.simulator.requiredHeader, "8110F1");
  return true;
#endif
}

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  Serial.println("\n=== ObdReader: búsqueda profunda de protocolo ===");
  Serial.println("Llave en ON (o motor encendido). Puede tardar unos minutos.\n");
  if (!connectTransport()) {
    Serial.println("No se pudo conectar con el adaptador.");
    return;
  }
  client.elm().setTrafficLogger(printTraffic, nullptr);

  bool ok = client.begin(0, printProgress, nullptr, true);
  client.elm().setTrafficLogger(nullptr, nullptr);

  Serial.println();
  Serial.print("Adaptador: ");
  Serial.println(client.adapterVersion());
  if (client.unsupportedAtCommands()[0]) {
    Serial.print("Comandos que el adaptador NO soporta: ");
    Serial.println(client.unsupportedAtCommands());
  }
  if (!ok) {
    Serial.print("RESULTADO: sin conexión. ");
    Serial.println(client.lastErrorText());
    Serial.println("Si todas las variantes K-line respondieron 'BUS INIT: ...ERROR', el adaptador probablemente");
    Serial.println("no tiene el circuito de K-line (pin 7): se necesita otro adaptador.");
    return;
  }

  Serial.print("RESULTADO: conectado con ");
  Serial.println(obd::protocolName(client.protocol()));
  if (const obd::ProtocolVariant* v = client.activeVariant()) {
    Serial.print("Variante: ");
    Serial.print(v->name);
    Serial.print("  ->  usa client.beginWithVariant(\"");
    Serial.print(v->id);
    Serial.println("\") en tus sketches para conectar directo.");
  }

  obd::Dtc dtcs[16];
  int count = client.readDtcs(dtcs, 16);
  Serial.print("Códigos leídos: ");
  Serial.println(count);
  for (int i = 0; i < count; ++i) {
    Serial.print("  ");
    Serial.print(dtcs[i].code);
    Serial.print(" (");
    Serial.print(obd::dtcKindName(dtcs[i].kind));
    Serial.println(")");
  }
}

void loop() {}
