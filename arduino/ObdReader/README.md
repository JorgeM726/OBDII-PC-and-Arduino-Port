# ObdReader: librería Arduino (UNO R4 WiFi)

Lector OBD-II para adaptadores **ELM327** conectados por **Bluetooth LE**, **WiFi** o **UART**.
Tiene la misma lógica y pasa los mismos vectores de prueba que la aplicación de PC del proyecto
(ver `spec/PROTOCOL.md` en la raíz del repositorio).

## Qué adaptador sirve

El radio del UNO R4 WiFi es un **ESP32-S3**, que solo tiene **Bluetooth LE** (no Bluetooth clásico).

| Adaptador | ¿Funciona con el UNO R4 WiFi? |
|---|---|
| ELM327 **BLE**: Vgate iCar Pro BLE, Veepeak OBDCheck BLE, vLinker MC/FS BLE, OBDLink CX, los "compatibles con iPhone" | ✅ `ObdBleTransport` |
| ELM327 **WiFi** (red "WiFi_OBDII", 192.168.0.10:35000) | ✅ `ObdWifiTransport` |
| ELM327 / STN cableado a `Serial1` | ✅ `ObdStreamTransport` |
| ELM327 **Bluetooth clásico** (se empareja con PIN y aparece como puerto COM en Windows) | ❌ |

¿No sabes cuál tienes? Conéctalo al auto, pon la llave en ON y escanea con la app **nRF Connect**
en el teléfono. Si aparece y lista un servicio `FFF0`, `FFE0` o `18F0`, es BLE.

> El UNO R4 WiFi no puede usar WiFi y BLE al mismo tiempo: elige uno.

## Instalación

- **Arduino IDE:** copia la carpeta `ObdReader` a `Documentos\Arduino\libraries\` e instala
  **ArduinoBLE** desde el Gestor de Librerías.
- **arduino-cli:** `arduino-cli lib install ArduinoBLE` y compila con `--library <ruta>/ObdReader`.

## Uso mínimo

```cpp
#include <ObdReader.h>
#include <ObdBleTransport.h>

obd::ObdBleTransport transport;
obd::ObdClient client(transport);
obd::Dtc dtcs[16];

void setup() {
  Serial.begin(115200);
  if (!transport.connect() || !client.begin()) {   // connect("OBDII") para filtrar por nombre
    Serial.println(client.lastErrorText());
    return;
  }
  int n = client.readDtcs(dtcs, 16);
  for (int i = 0; i < n; ++i) Serial.println(dtcs[i].code);
}
void loop() {}
```

## Ejemplos

Todos tienen `#define OBD_TRANSPORT` al inicio: **1 = BLE**, **2 = WiFi**, **3 = simulador**
(viene en 3, así se pueden probar sin hardware).

| Ejemplo | Qué hace |
|---|---|
| `SelfTest` | Corre el escenario completo contra el simulador y muestra PASA/FALLA. Sirve para validar la placa sin adaptador. |
| `ReadCodes` | Códigos confirmados, pendientes y permanentes, con descripción. Permite borrar. |
| `LiveData` | PIDs soportados y lectura en bucle de RPM, velocidad, temperaturas, etc. |
| `LiveBoard` | Base del tablero con pantalla: lee por turnos, calcula consumo, marcha y viaje, y los entrega a una función que dibuja. Hecho para una D-Max; ver `docs/ARDUINO-PANTALLA.md` en el repositorio. |
| `VehicleInfo` | VIN, monitores de readiness, freeze frame y voltaje. |
| `LedMatrixStatus` | Muestra en la matriz LED el número de códigos; la barra parpadea si la MIL está encendida. |
| `Terminal` | Pasa comandos del Monitor Serie al adaptador (ATI, 0100, …). |
| `ProtocolScan` | **Búsqueda profunda** para vehículos que no conectan (p. ej. Suzuki con K-line). Muestra lo que responde el adaptador e indica qué variante usar. |

## API principal (`obd::ObdClient`)

| Método | Devuelve |
|---|---|
| `begin(protocolo = 0, progreso = nullptr, ctx = nullptr, deepSearch = false)` | `true` si conectó; detecta el protocolo (con `deepSearch` prueba además las 25 variantes) |
| `beginWithVariant("kwp-fast-8110f1")` / `activeVariant()` | conecta directo con una variante / la que encontró la búsqueda profunda |
| `readDtcs(Dtc* out, max)` | cantidad de códigos (03 + 07 + 0A) o -1 |
| `clearDtcs()` | `true` si la ECU confirmó |
| `readSupportedPids(PidBitmap&)` / `readPid(pid, PidReading&)` | datos en vivo |
| `readVin(char*, cap)` | VIN |
| `readMonitorStatus(MonitorStatus&)` | MIL, número de códigos, monitores |
| `readFreezeFrame(FreezeFrame&)` | código y valores guardados |
| `readBatteryVoltage(char*, cap)` | texto de ATRV |
| `dieselLitersPerHour()`, `kmPerGallon()`, `Trip`, `Gearbox` | consumo de un diésel, viaje y marcha, estimados a partir de lo leído (spec §10) |
| `elm().setReadOnly(true)` | solo deja pasar lecturas: `clearDtcs()` y lo que no sea leer se rechaza sin enviarse (spec §2b) |
| `lastError()` / `lastErrorText()` | detalle del último error |

Utilidades: `dtcDescribe(code, out, cap)`, `protocolName(n)`, `monitorStatusSummary(...)`.

## Memoria

| | Valor |
|---|---|
| RAM del núcleo | ~2.3 KB (`OBD_RX_BUFFER_SIZE` 1024 + 12 mensajes de 74 B) |
| Ejemplos con BLE | ~40 % de RAM y ~40 % de flash |
| Ejemplos con WiFi | ~30 % de RAM y ~30 % de flash |

Los tamaños se ajustan definiendo `OBD_RX_BUFFER_SIZE`, `OBD_MAX_MESSAGES`, etc. antes de incluir la librería
(ver `src/obd/ObdConfig.h`).

## Pruebas

- **En la placa:** carga el ejemplo `SelfTest`.
- **En la PC:** `pwsh -File tests/host/run-tests.ps1`. Compila el núcleo con g++/clang++ y corre los
  vectores de `spec/test-vectors` más la autoprueba.
- **Compilación de todos los ejemplos para el UNO R4 WiFi:** `pwsh -File ../build.ps1`.

## Licencia

[GPL-3.0](LICENSE), sin garantía. No incluye código de otros; al compilar se enlaza con:

| Librería | Licencia | Cuándo |
|---|---|---|
| Core `arduino:renesas_uno` | MIT, con partes LGPL-2.1 (API de Arduino, WiFiS3, EEPROM) | Siempre |
| Renesas FSP, dentro de ese core | Propia de Renesas: solo para sus chips | Siempre |
| ArduinoBLE | LGPL-2.1 | Con un adaptador Bluetooth LE |

Puedes compilarla y cargarla en tu placa sin más. Si vas a repartir un programa ya compilado, revisa antes la licencia de Renesas: su restricción no viene de este proyecto.
