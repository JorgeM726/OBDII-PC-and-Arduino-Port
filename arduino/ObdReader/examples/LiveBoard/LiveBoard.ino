// ObdReader – Base del tablero con pantalla (docs/ARDUINO-PANTALLA.md)
// Lee por turnos, calcula consumo, marcha y viaje, y le entrega los números a draw(). Hoy draw() escribe en el Monitor Serie:
// con una pantalla solo cambia esa función. Solo lee: no puede borrar códigos ni cambiar nada en el auto.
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

// Isuzu D-Max 2015, 2.5 L y caja manual de 5: los mismos números que DMax2015.cs en la app Android.
const float FULL_LOAD_MM3 = 74;
const float RATIOS[] = {4.008f, 2.301f, 1.427f, 1.000f, 0.745f};
const obd::GearboxSpec GEARBOX = {RATIOS, 5, 26, 33};

// Lo que mueve las agujas y lo que hace falta para calcular va en cada vuelta. De lo demás, un dato por vuelta.
const uint8_t RPM = 0x0C, SPEED = 0x0D, LOAD = 0x04, COOLANT = 0x05, VOLTAGE = 0x42;
const uint8_t ALWAYS[] = {RPM, SPEED, LOAD};
const uint8_t IN_TURNS[] = {COOLANT, VOLTAGE};

// Lo que se ve. NAN = no hay dato: se muestra una raya, nunca el número anterior.
struct Board {
  const char* message = "Conectando...";  // vacío mientras se lee con normalidad
  float rpm = NAN, speed = NAN, load = NAN, coolant = NAN, voltage = NAN;
  float kmPerGallon = NAN, gallonsPerHour = NAN;  // en movimiento, el primero; detenido, el segundo
  int gear = 0;                                   // 0 = no se sabe
  double tripKm = 0;
  uint32_t lapMs = 0;  // cuánto tardó la última vuelta: dice qué tan seguido se puede mover una aguja
};

obd::ObdClient client(transport);
obd::PidBitmap supported;
obd::Gearbox gearbox(GEARBOX);
obd::Trip trip;
Board board;

// Una raya si no hay dato.
void show(float value, int decimals, const char* unit) {
  if (isnan(value)) {
    Serial.print('-');
  } else {
    Serial.print(value, decimals);
  }
  Serial.print(unit);
}

void draw(const Board& b) {
  if (*b.message) {
    Serial.println(b.message);
    return;
  }
  show(b.rpm, 0, " rpm | ");
  show(b.speed, 0, " km/h | ");
  if (isnan(b.gallonsPerHour)) {
    show(b.kmPerGallon, 0, " km/gal | marcha ");
  } else {
    show(b.gallonsPerHour, 2, " gal/h | marcha ");
  }
  show(b.gear > 0 ? b.gear : NAN, 0, " | ");
  show(b.coolant, 0, " C | ");
  show(b.voltage, 1, " V | ");
  show(b.tripKm, 1, " km | vuelta de ");
  Serial.print(b.lapMs);
  Serial.println(" ms");
}

bool connectTransport() {
#if OBD_TRANSPORT == 1
  return transport.isConnected() || transport.connect(BLE_FILTER);
#elif OBD_TRANSPORT == 2
  return transport.isConnected() || (transport.connectNetwork(WIFI_SSID, WIFI_PASSWORD) && transport.connect());
#else
  return true;
#endif
}

// Si el adaptador se queda sin corriente no se despide, y la conexión parece seguir abierta: hay que soltarla para poder abrir otra.
void dropLink() {
#if OBD_TRANSPORT != 3
  transport.disconnect();
#endif
}

// Insiste hasta lograrlo: el auto puede estar apagado, o el adaptador tardar en encender.
void connect() {
  board = Board();
  draw(board);
  // Sin RPM en la lista, el auto contestó a medias: con esa lista el tablero se quedaría en rayas.
  while (!connectTransport() || !client.begin() || !client.readSupportedPids(supported) || !supported.has(RPM)) {
    board.message = "Sin conexion. Reintentando...";
    draw(board);
    dropLink();
    delay(3000);
  }
  board.message = "";
}

// false si hay que volver a conectar. Un dato que no llegó queda en NAN.
bool read(uint8_t pid, float& out) {
  out = NAN;
  if (!supported.has(pid)) return true;
  obd::PidReading reading;
  if (client.readPid(pid, reading)) {
    if (reading.hasValue) out = (float)reading.value;
    return true;
  }
  // Al dar marcha el adaptador se reinicia solo y pierde su configuración. Y siempre contesta algo, aunque sea NO DATA: si se venció el
  // tiempo, ya no está.
  obd::ObdError error = client.lastError();
  return error != obd::ObdError::AdapterReset && error != obd::ObdError::Timeout && transport.isConnected();
}

float& slotOf(uint8_t pid) {
  switch (pid) {
    case RPM: return board.rpm;
    case SPEED: return board.speed;
    case LOAD: return board.load;
    case COOLANT: return board.coolant;
    default: return board.voltage;
  }
}

void compute() {
  board.kmPerGallon = board.gallonsPerHour = NAN;
  board.gear = 0;
  if (isnan(board.rpm) || isnan(board.speed) || isnan(board.load)) return;
  double now = millis() / 1000.0;
  float liters = obd::dieselLitersPerHour(board.rpm, board.load, FULL_LOAD_MM3);
  float economy = obd::kmPerGallon(board.speed, liters);
  if (economy >= 0) {
    board.kmPerGallon = economy;
  } else {
    board.gallonsPerHour = liters / obd::kLitersPerGallon;
  }
  gearbox.add(now, board.rpm, board.speed);
  trip.add(now, board.rpm, board.speed, liters);
  board.gear = gearbox.gear();
  board.tripKm = trip.kilometers();
}

void setup() {
  Serial.begin(115200);
  while (!Serial && millis() < 4000) {
  }
  client.elm().setReadOnly(true);  // spec §2b
  connect();
}

void loop() {
  static size_t turn = 0;
  uint32_t start = millis();
  bool ok = true;
  for (uint8_t pid : ALWAYS) ok = ok && read(pid, slotOf(pid));
  uint8_t next = IN_TURNS[turn++ % (sizeof(IN_TURNS) / sizeof(IN_TURNS[0]))];
  ok = ok && read(next, slotOf(next));
  if (!ok) {
    dropLink();
    connect();
    return;
  }
  compute();
  board.lapMs = millis() - start;
  draw(board);
}
