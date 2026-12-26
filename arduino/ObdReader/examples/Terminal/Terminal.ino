// ObdReader – Terminal
// Escribe comandos en el Monitor Serie (115200, "Retorno de carro" o "Ambos NL & CR") y se envían
// tal cual al adaptador: ATI, ATRV, ATDP, 0100, 010C, 03, …
// Útil para diagnosticar un adaptador nuevo antes de usar los otros ejemplos.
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

obd::Elm327 elm(transport);
char line[64];
size_t lineLength = 0;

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
  Serial.println("\n=== ObdReader: terminal ===");
  if (!connectTransport()) {
    Serial.println("No se pudo conectar con el adaptador.");
    return;
  }
  Serial.print("Conectado: ");
  Serial.println(transport.description());
  Serial.println("Prueba: ATZ, ATI, ATRV, ATSP0, 0100");
  Serial.print("> ");
}

void loop() {
  while (Serial.available()) {
    char c = Serial.read();
    if (c == '\r' || c == '\n') {
      if (lineLength == 0) continue;
      line[lineLength] = '\0';
      lineLength = 0;
      Serial.println(line);
      obd::Elm327::Status status = elm.send(line, 10000);
      if (status == obd::Elm327::Status::Timeout) {
        Serial.println("(timeout: no llegó el prompt '>')");
      } else if (status == obd::Elm327::Status::Reset) {
        Serial.println("(el adaptador se reinició: escribe ATZ para volver a empezar)");
      }
      for (size_t i = 0; i < elm.lineCount(); ++i) Serial.println(elm.line(i));
      Serial.print("> ");
    } else if (lineLength < sizeof(line) - 1) {
      line[lineLength++] = c;
    }
  }
  transport.poll();
}
