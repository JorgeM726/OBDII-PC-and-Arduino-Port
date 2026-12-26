// ObdReader – Indicador en la matriz LED del UNO R4 WiFi
// Muestra el número de códigos confirmados y, a la izquierda, una barra que parpadea si la luz MIL
// está encendida. Mientras conecta muestra un guion; si falla, una X.
//
// Transporte: 1 = adaptador Bluetooth LE, 2 = adaptador WiFi, 3 = simulador (sin hardware)
#ifndef OBD_TRANSPORT
#define OBD_TRANSPORT 3
#endif

#include <Arduino_LED_Matrix.h>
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

ArduinoLEDMatrix matrix;
obd::ObdClient client(transport);
uint8_t frame[8][12];
bool ready = false;
bool milOn = false;
int dtcCount = -1;

// Dígitos de 3x5
const uint8_t DIGITS[10][5] = {
    {0b111, 0b101, 0b101, 0b101, 0b111}, {0b010, 0b110, 0b010, 0b010, 0b111}, {0b111, 0b001, 0b111, 0b100, 0b111},
    {0b111, 0b001, 0b111, 0b001, 0b111}, {0b101, 0b101, 0b111, 0b001, 0b001}, {0b111, 0b100, 0b111, 0b001, 0b111},
    {0b111, 0b100, 0b111, 0b101, 0b111}, {0b111, 0b001, 0b001, 0b001, 0b001}, {0b111, 0b101, 0b111, 0b101, 0b111},
    {0b111, 0b101, 0b111, 0b001, 0b111},
};

void drawDigit(int digit, int column) {
  for (int row = 0; row < 5; ++row) {
    for (int bit = 0; bit < 3; ++bit) {
      frame[row + 1][column + bit] = (DIGITS[digit][row] >> (2 - bit)) & 1;
    }
  }
}

void showDash() {
  memset(frame, 0, sizeof(frame));
  for (int c = 4; c <= 9; ++c) frame[3][c] = 1;
  matrix.renderBitmap(frame, 8, 12);
}

void showCross() {
  memset(frame, 0, sizeof(frame));
  for (int i = 0; i < 6; ++i) {
    frame[1 + i][3 + i] = 1;
    frame[6 - i][3 + i] = 1;
  }
  matrix.renderBitmap(frame, 8, 12);
}

void showStatus(bool blinkOn) {
  memset(frame, 0, sizeof(frame));
  int n = dtcCount > 99 ? 99 : dtcCount;
  if (n >= 10) drawDigit(n / 10, 4);
  drawDigit(n % 10, 8);
  if (milOn && blinkOn) {
    for (int row = 0; row < 8; ++row) {
      frame[row][0] = 1;
      frame[row][1] = 1;
    }
  }
  matrix.renderBitmap(frame, 8, 12);
}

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
  matrix.begin();
  showDash();
  if (!connectTransport() || !client.begin()) {
    Serial.print("No se pudo iniciar: ");
    Serial.println(client.lastErrorText());
    showCross();
    return;
  }
  ready = true;
}

void loop() {
  if (!ready) return;
  static uint32_t lastRead = 0;
  static uint32_t lastBlink = 0;
  static bool blink = true;

  if (dtcCount < 0 || millis() - lastRead > 5000) {
    obd::MonitorStatus status;
    if (client.readMonitorStatus(status)) {
      milOn = status.milOn;
      dtcCount = status.dtcCount;
    } else if (client.lastError() == obd::ObdError::AdapterReset) {
      // Suele pasar al dar marcha: no se muestra un dato viejo como si fuera actual.
      dtcCount = -1;
      showDash();
      while (!client.begin()) delay(2000);
    }
    lastRead = millis();
  }
  if (millis() - lastBlink > 500) {
    blink = !blink;
    lastBlink = millis();
    if (dtcCount >= 0) showStatus(blink);
  }
}
