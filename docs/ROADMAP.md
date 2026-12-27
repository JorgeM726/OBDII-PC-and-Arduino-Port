# Roadmap: ObdReader (PC + Android + Arduino)

> **Fecha:** 2026-12-01, con decisiones hasta el 2026-12-25 (§12). Lo que ya se publicó está en la tabla [Versiones](../README.md#versiones) del README.
> **Alcance:** lo que falta para tener lo que un lector OBD completo ofrece, más funciones nuevas.
> Cada función incluye cómo construirla en las dos implementaciones, con el modelo de paridad del repo
> (spec → vectores → C# + C++ → pruebas en ambas).

---

## Índice

1. [Estado actual](#1-estado-actual)
2. [Principios que aplican a todo el roadmap](#2-principios-que-aplican-a-todo-el-roadmap)
3. [Matriz de brechas](#3-matriz-de-brechas)
4. [Fase A: rendimiento y diagnóstico de conexión](#fase-a-rendimiento-y-diagnóstico-de-conexión-v02)
5. [Fase B: diagnóstico de todos los módulos](#fase-b-diagnóstico-de-todos-los-módulos-v03)
6. [Fase C: datos en vivo avanzados](#fase-c-datos-en-vivo-avanzados-v04)
7. [Fase D: grabación, viajes y GPS](#fase-d-grabación-viajes-y-gps-v05)
8. [Fase E: plataformas y conectividad del Arduino](#fase-e-plataformas-y-conectividad-del-arduino-v06)
9. [Fase F: funciones de servicio y codificación](#fase-f-funciones-de-servicio-y-codificación-v10-alto-riesgo)
10. [Fase G: calidad, distribución y operación](#fase-g-calidad-distribución-y-operación-continua)
11. [Lo que no vamos a replicar](#11-lo-que-no-vamos-a-replicar)
12. [Orden sugerido y estimaciones](#12-orden-sugerido-y-estimaciones)
13. [Apéndice: referencias técnicas](#13-apéndice-referencias-técnicas)

---

## 1. Estado actual

| Área | PC (C#) | Arduino (C++) |
|---|---|---|
| Transportes | Bluetooth clásico/USB (COM), BLE, WiFi, simulador | BLE, WiFi, UART, simulador |
| Conexión | ATZ/ATE0/ATI, ATL0/ATS1/ATH1/ATAT1, ATSP0 + búsqueda manual, **búsqueda profunda (25 variantes)**, variante forzada | Igual |
| Códigos | 03/07/0A/04 (solo OBD genérico, broadcast) | Igual |
| Datos en vivo | Modo 01, 69 PIDs, un PID por petición | Igual |
| Vehículo | VIN (09 02), monitores (01 01), freeze frame (02) | Igual |
| Herramientas | Terminal, registro de tráfico | Terminal (ejemplo) |
| Calidad | Pruebas en C# y C++ con los mismos vectores, 22 compilaciones R4, prueba de UI | — |

**Android** usa el núcleo C# de la PC. Tiene las mismas funciones (M1) y conecta por Bluetooth clásico, en solo lectura (M2,
probado en la D-Max). El M5 está hecho: recuerda y reconecta, con diseño nuevo y con consumo, marcha y viaje estimados, que
la camioneta empezó a confirmar. El M6 (dashboard en Android Auto) funciona en el radio de la D-Max. BLE y WiFi (M3 y M4) están en pausa porque no hay adaptadores. Ver
[`ANDROID.md`](ANDROID.md) §10.

**Vehículo prioritario: Isuzu D-Max 2015** (decisión del 2026-12-24). Lo que este documento marca como importante para el
Ciaz sigue siendo válido, pero va después.

---

## 2. Principios que aplican a todo el roadmap

1. **Spec primero.** Toda función nueva empieza en `spec/PROTOCOL.md` (comportamiento), `spec/*.csv` (datos) y
   `spec/test-vectors/` (casos), y termina cuando pasa en ambas suites. La interfaz (WPF, Monitor Serie, web)
   queda fuera del contrato; la lógica no.
2. **Bases de datos propias.** Las de las apps comerciales (perfiles, codificaciones, descripciones por marca) tienen dueño y **no se copian.** Las fuentes
   válidas son:
   - estándares públicos (SAE J1979, ISO 15031, ISO 14229/UDS, ISO 14230/KWP);
   - lo que se observa en nuestros propios vehículos (escáner de PIDs, capturas de tráfico);
   - datos comunitarios con licencia compatible con la GPLv3, verificando la de cada fuente.
3. **Seguridad del vehículo.** Todo lo que **escribe** en una ECU (borrar, servicio, codificación, actuadores) requiere:
   - confirmación explícita;
   - precondiciones verificadas (motor apagado, voltaje > 12 V);
   - respaldo previo si aplica;
   - simulador que lo cubra;
   - registro del procedimiento.

   Leer nunca es peligroso; escribir sí.
4. **Límites del hardware primero.** Una función que no puede funcionar en una plataforma se marca así en la
   matriz, con la alternativa. Ejemplo: el UNO R4 WiFi no tiene Bluetooth clásico ni puede usar WiFi y BLE a la vez.
5. **Dependencias permitidas** (decisión del 2026-12-02): en la PC se pueden usar paquetes NuGet con licencia permisiva
   (MIT, Apache-2.0, BSD). En Arduino, solo librerías del Library Manager o del core. El núcleo portable (`src/obd`)
   sigue **sin dependencias** para no romper la paridad ni las pruebas en el host.
6. **Medir con datos reales.** Cada fase que toque comunicación agrega al menos una **captura real** (ver A5)
   convertida en vectores.

Estimación de esfuerzo:

| Talla | Duración aproximada |
|---|---|
| S | ½ día |
| M | 1–2 días |
| L | 3–5 días |
| XL | más de 1 semana |

Las tallas suponen el ritmo de trabajo de este proyecto, con pruebas incluidas.

---

## 3. Matriz de brechas

Leyenda:

- ✅ aplica · ⚠️ parcial o con limitaciones · ❌ no aplica en esa plataforma. No dice si ya está hecho: eso está en cada sección.

| ID | Función | PC | Arduino | Prioridad | Talla |
|---|---|---|---|---|---|
| A1 | Peticiones multi-PID (hasta 6 PIDs por petición) | ✅ | ✅ | Alta | M |
| A2 | Sufijo de cantidad de respuestas (`010C1`) y ajuste de `ATST` | ✅ | ✅ | Alta | M |
| A3 | Huella del adaptador y detección de clones defectuosos | ✅ | ✅ | Alta | M |
| A4 | Comandos extendidos STN (OBDLink) y VT (vLinker) | ✅ | ✅ | Media | M |
| A5 | Captura de sesión → reproducción → vectores | ✅ | ⚠️ (vía Serial) | **Muy alta** | M |
| A6 | Recordar la conexión por vehículo (VIN → variante/protocolo) | ✅ | ✅ (EEPROM) | Alta | S |
| A7 | Reconexión rápida y recuperación | ✅ | ✅ | Media | M |
| B1 | Escaneo de todos los módulos (UDS `19 02` / KWP `18`) | ✅ | ✅ | **Muy alta** | XL |
| B2 | Estado de DTC UDS (8 bits) y tipo de falla (FTB) | ✅ | ✅ | Alta | S |
| B3 | Información de ECU (modo 09, UDS `22 F1xx`, KWP `1A 9x`) | ✅ | ✅ | Alta | M |
| B4 | Modo 06 (resultados de pruebas de monitores) | ✅ | ✅ | Media | L |
| B5 | Freeze frame por código y por número de frame | ✅ | ✅ | Media | S |
| B6 | Reporte de diagnóstico (HTML/PDF) | ✅ | ⚠️ (texto) | Media | M |
| B7 | Base de descripciones ampliada y por marca | ✅ | ⚠️ (flash) | Media | L (datos) |
| B8 | Decodificador de VIN (fabricante, país, año) | ✅ | ✅ | Media | S |
| B9 | Borrado selectivo por módulo (UDS `14`) | ✅ | ✅ | Media | S |
| C1 | Gráficas en tiempo real (una o varias series) | ✅ | ❌ (→ web, E3) | Alta | M |
| C2 | Tableros configurables (gauges, barras, indicadores, páginas, temas) | ✅ | ⚠️ (matriz LED / web) | Media | XL |
| C3 | PIDs calculados (consumo, costo, potencia, boost, autonomía, aceleración) | ✅ | ✅ | Alta | L |
| C4 | PIDs personalizados con fórmula (`22xxxx`, cabecera propia) | ✅ | ✅ | Alta | L |
| C5 | Escáner de PIDs (descubrir PIDs del fabricante) | ✅ | ✅ | Alta (Ciaz) | M |
| C6 | Perfiles de vehículo (marca, modelo, año → PIDs, init, módulos) | ✅ | ⚠️ (subconjunto) | Media | XL |
| C7 | Unidades (métrico/imperial) e idioma inglés | ✅ | ✅ | Baja | M |
| C8 | Lista "todos los sensores" con filtro y orden | ✅ | ❌ | Baja | S |
| D1 | Grabador de datos + exportar CSV + reproducción | ✅ | ⚠️ (stream) | Alta | L |
| D2 | GPS y mapa del recorrido | ✅ | ⚠️ (módulo GPS) | Media | L |
| D3 | Viajes y ciclos de manejo (estadísticas por día/semana) | ✅ | ⚠️ | Media | L |
| D4 | Pruebas de desempeño (0–100, 402 m, frenado) | ✅ | ✅ | Baja | M |
| D5 | Garaje (varios vehículos) y respaldo de ajustes | ✅ | ⚠️ | Media | M |
| D6 | Grabación en segundo plano en Android | Solo Android | ❌ | Alta | M |
| D9 | Mantenimiento: qué toca, por km o por tiempo, con avisos | ✅ | ⚠️ (el cálculo) | Alta | M |
| D7 | Historial y análisis estadístico, sin ML | ✅ | ❌ | Alta | L |
| E1 | ~~CAN directo en el UNO R4 (sin ELM327)~~ | ❌ | ✅ | **Descartado por ahora** (seguridad del cableado) | XL |
| E2 | Puerto a **ESP32** (Bluetooth clásico: tu adaptador actual) | ❌ | ✅ | **En espera** de la prueba BLE del R4 | M |
| E3 | Tablero web servido por el Arduino | ❌ | ⚠️ (solo con adaptador WiFi, o con ESP32) | Baja | L |
| E4 | Envío a MQTT / n8n / Home Assistant | ✅ | ⚠️ | Media | M |
| E5 | Telemetría ABRP (vehículos eléctricos) | ✅ | ⚠️ | Baja | M |
| E6 | PC como emulador ELM327 (TCP 35000) para probar apps | ✅ | ❌ | Baja | S |
| E7 | Pantalla externa (OLED/TFT) en el Arduino | ❌ | ✅ | Baja | M |
| F1 | Restablecimientos de servicio (aceite, CVT, acelerador) | ✅ | ⚠️ | Baja | L c/u |
| F2 | Pruebas de actuadores (UDS `2F`) | ✅ | ⚠️ | Baja | L |
| F3 | Codificación y adaptaciones (VAG MQB, Hyundai/Kia) | ⚠️ | ❌ | Muy baja | XL+ |
| F4 | Protocolo VW TP 2.0 (VAG CAN antes de 2010) | ✅ | ✅ | Baja | L |
| F5 | Nissan Consult II/III | ✅ | ⚠️ | Baja | L |
| G1 | CI en GitHub Actions (verify completo) | ✅ | ✅ | **Muy alta** | S |
| G2 | Ejecutable autocontenido + instalador | ✅ | — | Alta | S |
| G3 | Persistencia de ajustes | ✅ | ✅ | Alta | S |
| G4 | Publicar la librería en el Library Manager de Arduino | — | ✅ | Media. Mientras tanto, ZIP en Releases | S |
| G5 | Base de compatibilidad de adaptadores y vehículos | ✅ | ✅ | Media | M (continuo) |
| G6 | Universalizar lo hecho a la medida de la D-Max | ✅ | ⚠️ | Baja (muy a futuro) | XL |

---

## Fase A: rendimiento y diagnóstico de conexión (v0.2)

> Objetivo: conexiones más rápidas y confiables, y la **herramienta para entender vehículos difíciles** como el Ciaz.

### A1. Peticiones multi-PID

**Qué es.** En CAN, una sola petición del modo 01 puede pedir hasta **6 PIDs**:
`01 0C 0D 05 04 11 0F` → `41 0C xx xx 0D xx 05 xx 04 xx 11 xx 0F xx`. Con 6 PIDs, cada petición cuesta lo que
cuesta una, así que el rendimiento de datos en vivo sube 3–5×.

**Diseño.**

- **Spec (§5b):**
  - Solo en familias CAN, nunca en K-line (ahí la ECU acepta un PID por petición).
  - Máximo 6 PIDs por petición.
  - La respuesta es una secuencia `PID + datos`. Para saber dónde termina cada dato se necesita la **longitud de
    cada PID**: agregar la columna `bytes` a `spec/pids.csv`. Ya existe como `requiredBytes` en C++; se mueve a
    la tabla compartida.
  - Si la ECU responde parcialmente (algunas ECU solo contestan los PIDs que soportan), se decodifica lo que llegue
    y se marca "sin respuesta" el resto.
  - Si un PID no está en la tabla, se aborta el lote y ese PID se pide solo (no sabemos su longitud).
- **Núcleo (C# y C++):**
  - `ReadPids(IReadOnlyList<int> pids)`: agrupa en lotes de 6 los PIDs soportados y conocidos, envía,
    parsea con ISO-TP (ya existe) y separa por ECU.
  - Nuevo decodificador puro `ObdDecoders.SplitMultiPid(payload) → (pid, bytes)[]`, cubierto por vectores
    `multi_pid.txt`.
- **Respuestas largas:** con 6 PIDs y varias ECU la respuesta llega en varias tramas ISO-TP. El ELM las reensambla
  si las cabeceras están activas (ya lo manejamos), pero algunos clones fallan. En ese caso: reintentar con lotes
  de 3 y, después, de 1. La degradación queda en el log y en la huella del adaptador (A3).
- **PC:** el bucle de "Datos en vivo" usa `ReadPids` por lotes. Se muestra la tasa (PIDs/s).
- **Arduino:** `client.readPids(const uint8_t* pids, n, PidReading* out)`. Ejemplo `LiveData` actualizado.

**Pruebas.**

- Vectores: respuestas multi-PID de 1, 2 y 3 ECU, respuesta parcial y PID de longitud desconocida.
- Simulador: soportar peticiones multi-PID (hoy solo atiende un PID).
- Prueba de rendimiento en el simulador: 6 PIDs por ciclo ≤ 1 petición.

**Riesgos.**

- Algunos vehículos con CAN rechazan multi-PID: hay que detectarlo y recordarlo por VIN (A6).
- El simulador debe tener una opción para rechazar multi-PID.

### A2. Sufijo de cantidad de respuestas y ajuste de `ATST`

**Qué es.** Por defecto, el ELM espera a que venza el timeout por si contesta otra ECU. Ese timeout es `ATST`, por
defecto ~200 ms. Agregar un dígito al final de la petición (`010C1`) le dice "espera solo 1 respuesta", y devuelve
el control al instante. Junto con `ATAT2` (timing adaptativo agresivo), la latencia baja de ~200 ms a ~30–50 ms
por petición.

**Diseño.**

- **Spec:**
  - Después de conectar y saber cuántas ECU contestan a `0100` (n), las peticiones de datos en vivo se envían
    con sufijo `n`. Solo en ELM ≥ 1.3 (ver A3).
  - Si alguna petición con sufijo pierde respuestas, se desactiva el sufijo para esa sesión.
- **Autoajuste (`ConnectionTuner`):** prueba `ATST` = 96, 64, 32, 16 con 10 peticiones `010C` cada uno y elige
  el menor sin pérdidas. El resultado se guarda por adaptador y vehículo (A6).
- **PC:** casilla "Optimizar velocidad" y botón "Probar ajustes" que muestra la tabla de resultados.
- **Arduino:** `client.tune()` opcional en `setup()`.

**Pruebas.**

- El simulador debe modelar la latencia: responder después de N ms y "perder" respuestas si `ATST` es menor que
  la latencia simulada.
- Vectores del parser para el sufijo: la respuesta no cambia; lo que cambia es el comando enviado.

### A3. Huella del adaptador y detección de clones

**Qué es.** Identificar qué adaptador hay realmente detrás: chip ELM genuino, clon PIC18F25K80 ("v1.5" bueno),
clon v2.1 defectuoso, STN (OBDLink), vLinker o ICAR. Con eso se adapta el comportamiento: multi-PID sí/no,
`ATIB`/`ATIIA` sí/no, K-line sí/no.

**Diseño.**

- Secuencia de huella (spec §3c): `ATI`, `AT@1`, `AT@2`, `STI`, `VTI`, `ATPPS` (lista de parámetros
  programables; los clones malos no la tienen), `ATRV`, y comandos de prueba: `ATIB10`, `ATIIA33`, `ATCAF0`,
  `ATFCSM0`, `ATSH7E0`, `ATCRA7E8`, `ATKW`, `ATMA` (abortado).
- Resultado: estructura `AdapterFingerprint` con:
  - versión declarada;
  - chip probable;
  - lista de capacidades (multi-PID, K-line, `ATIB`, control de flujo, ST, VT);
  - comandos no soportados;
  - **veredicto en lenguaje claro**, por ejemplo: "Clon v2.1 limitado: probablemente sin K-line; no sirve para
    vehículos con ISO 9141/KWP".
- Tabla `spec/adapter-signatures.csv`: patrones de respuesta → chip probable.
- **PC:** panel "Adaptador" con la huella y botón "Copiar diagnóstico".
- **Arduino:** `client.fingerprint(AdapterFingerprint&)` y ejemplo `AdapterCheck`.

**Valor para el Ciaz.** Confirma en 10 segundos si el adaptador soporta K-line antes de perder 3 minutos en la
búsqueda profunda.

### A4. Comandos extendidos STN / vLinker

**Qué es.**

- Los chips **STN** (OBDLink) tienen `STPX` (petición con longitud y cantidad de respuestas explícitas), `STFAC`
  (filtros), `STCSEGT` (segmentación CAN) y velocidades de búfer mucho mayores.
- **vLinker** tiene comandos `VT*` equivalentes.

**Diseño.**

- Si A3 detecta STN, usar `STPX h:7E0, d:010C, r:1` en lugar de `ATSH` + petición: menos comandos por ciclo.
- Activar la segmentación CAN del STN (`STCSEGR`) para respuestas largas.
- Requiere un adaptador STN para probar. El simulador debe aprender `STI` y `STPX`.

### A5. Captura de sesión → reproducción → vectores ⭐

**Qué es.** Grabar una sesión real con el vehículo (cada comando enviado y la respuesta cruda con tiempos) en un
archivo. Ese archivo después sirve para:

1. **Reproducirla** sin el vehículo: un `ReplayTransport` responde lo grabado.
2. **Convertirla en vectores** de prueba automáticamente.
3. Enviarla para diagnóstico. Es exactamente lo que necesitamos del Ciaz.

**Diseño.**

- **Formato `*.obdtrace`** (JSON Lines, legible y fácil de comparar en git):

  ```json
  {"v":1,"adapter":"ELM327 v1.5","transport":"COM5","vehicle":{"vin":"…","note":"Suzuki Ciaz 2016"}}
  {"t":0,"tx":"ATZ"}
  {"t":812,"rx":"\r\rELM327 v1.5\r\r>"}
  {"t":905,"tx":"0100"}
  {"t":1180,"rx":"SEARCHING...\r48 6B 10 41 00 BE 3F A8 13 C4\r\r>"}
  ```

- **Grabación:** un decorador `RecordingTransport` envuelve cualquier transporte. Escribe en PC; en Arduino envía
  las líneas por `Serial` para guardarlas desde el Monitor Serie.
- **Reproducción:** `ReplayTransport` busca el siguiente `tx` que coincida y entrega su `rx`. Modo estricto
  (falla si el comando difiere) y modo tolerante (busca el comando en toda la traza).
- **Herramienta:** `tools/trace2vectors.ps1` extrae de la traza:
  - casos `clean`: respuesta cruda → líneas;
  - casos `parse`: líneas → mensajes;
  - casos `dtc_response`, `vin_response`, etc.

  Las líneas generadas se agregan a `spec/test-vectors/` tras revisarlas a mano.
- **Privacidad:** la herramienta enmascara el VIN (salvo WMI y año) antes de guardar vectores en el repo.
- **PC:** botón "Grabar sesión" en la pestaña Registro y menú "Abrir traza en modo reproducción".

**Pruebas.** Una traza de ejemplo del simulador en `spec/traces/`. La suite C# la reproduce completa y compara
resultados; la suite C++ hace lo mismo en el host.

### A6. Recordar la conexión por vehículo

**Qué es.** Guardar por VIN, o por "último vehículo" si no hay VIN, lo que funcionó:

- protocolo o variante (búsqueda profunda);
- `ATST` óptimo;
- multi-PID sí/no;
- PIDs soportados.

La próxima vez se conecta directo.

**Diseño.**

- `VehicleMemory` con la clave `VIN` (o `adaptador + "ultimo"`):

  ```json
  {"variant":"kwp-fast-8110f1","atst":"32","multiPid":false,"pids":"…bitmap…","lastSeen":"…"}
  ```

- Al conectar:
  1. Si hay memoria para el adaptador actual, se intenta primero esa configuración (≈2 s).
  2. Si falla, se hace la búsqueda normal.
  3. Después de conectar se lee el VIN y se actualiza la memoria.
- **PC:** `%APPDATA%\ObdReader\vehicles.json`.
- **Arduino:** EEPROM con la librería `EEPROM` del core Renesas (8 KB de flash de datos). Se guarda la última
  configuración (≈32 bytes): `{magic, versión, variantIndex, protocolo, atst, flags, CRC}`.

### A7. Reconexión rápida y recuperación

**Qué es.** Si se cae el enlace (BLE fuera de rango, ECU que se duerme, `STOPPED` repetido), reconectar sin
repetir todo el proceso.

**Diseño.**

- Máquina de estados del cliente: `Desconectado → Abriendo → AdaptadorListo → BuscandoProtocolo → Conectado → Degradado`.
- En `Degradado`:
  1. Reintento con `ATPC` + la misma configuración + `0100`.
  2. Si falla, se reabre el transporte y se vuelve a aplicar la configuración memorizada (A6).
  3. Tras 3 fallos, se notifica.
- El bucle de datos en vivo se pausa y se reanuda solo.

---

## Fase B: diagnóstico de todos los módulos (v0.3)

> Objetivo: leer códigos de **ABS, airbag, transmisión, carrocería, etc.**, no solo los del motor por OBD genérico.
> Es lo que más valor da.

### B1. Escaneo de todos los módulos (UDS / KWP)

**Qué es.**

- El OBD genérico (modo 03) solo cubre lo relacionado con emisiones.
- Cada módulo (ABS, SRS, TCM, BCM…) tiene su propia dirección y habla **UDS** (ISO 14229, servicio `19`) en CAN
  moderno, o **KWP2000** (ISO 14230, servicio `18`) en vehículos antiguos y K-line.

**Diseño.**

1. **Catálogo de módulos `spec/ecu-catalog.csv`**, propio, construido con fuentes públicas y pruebas:

   ```csv
   brand;family;name;request;response;session;read;clear;notes
   *;can11;Motor (ECM);7E0;7E8;;1902FF;14FFFFFF;estándar ISO 15765-4
   *;can11;Transmisión (TCM);7E1;7E9;;1902FF;14FFFFFF;estándar
   Hyundai/Kia;can11;ABS/ESC;7D1;7D9;1003;1902FF;14FFFFFF;…
   ```

   - La fila `*` aplica a todas las marcas: las direcciones `7E0–7E7` son estándar ISO 15765-4.
   - Las direcciones por marca se agregan solo cuando se verifican con un vehículo real (capturas A5) o con
     documentación pública.
   - Cada fila lleva en `notes` cómo se verificó.

2. **Barrido genérico** (cuando no hay catálogo para la marca), en tres niveles:
   - **Rápido:** `7E0–7E7` (estándar).
   - **Normal:** más los rangos típicos `700–7FF` en pasos de 8, preguntando `3E00` (tester present). Una
     respuesta `7E` o `7F 3E` indica que hay una ECU.
   - **Completo:** las 256 direcciones `7xx` (lento: ~2–4 min).

   Las ECU encontradas se memorizan por VIN (A6).

3. **Secuencia por módulo** (spec §5c):

   ```
   ATSH<req>  ATCRA<resp>  [ATFCSH<req> ATFCSD300000 ATFCSM1]   ← control de flujo para respuestas largas
   [10 03]                                                      ← sesión extendida, si el catálogo lo pide
   19 02 FF  (UDS: DTC por máscara de estado)   ó   18 00 FF 00  (KWP)
   [10 01]                                                      ← volver a la sesión por defecto
   ```

   Al final se restaura el estado normal: `ATSH7DF` (o la variante activa), `ATCRA` vacío y `ATFCSM0`.

4. **Respuestas:**
   - **UDS** `59 02 <máscara> [DTC_H DTC_M DTC_L STATUS]…`: cada código son **3 bytes + 1 de estado**.
     Los 2 primeros bytes forman el código SAE (`P0301`) y el tercero es el **FTB** (tipo de falla), mostrado como
     `P0301-00`.
   - **KWP** `58 <n> [DTC_H DTC_L STATUS]…`.
   - Negativas `7F <svc> <NRC>`:
     - `78` = respuesta pendiente: reintentar esperando, con `ATAT0` y `ATST` alto;
     - `11` / `12` = servicio no soportado: probar la siguiente petición;
     - `22` = condiciones no correctas: abrir sesión `10 03` y reintentar.
5. **Resultado:**
   `ModuleScanResult { name, request, response, protocolo, códigos[{código, ftb, estado}], error }`.
6. **PC:** pestaña "Módulos" con:
   - árbol de módulos encontrados, con número de códigos y estado (OK / con fallas / sin respuesta);
   - "Escanear todo" con progreso;
   - detalle por módulo;
   - "Borrar este módulo".
7. **Arduino:** `client.scanModules(ModuleScanResult* out, n, ScanLevel)` y ejemplo `ScanAllModules`. La memoria
   está acotada: máx. 16 módulos × 16 códigos.

**Pruebas.**

- Vectores `uds_dtc.txt` y `kwp_dtc.txt` con respuestas `59 02` y `58` de varios tamaños, más negativas.
- El simulador agrega 4 módulos (ABS `7D1/7D9`, SRS `7D2/7DA`, TCM, BCM) con códigos UDS, sesión requerida y una
  ECU que contesta `7F 19 78` antes de responder.

**En la D-Max.** A la pregunta general (`7DF`) solo contesta el motor, porque OBD solo obliga a lo que afecta emisiones. ABS y airbag tendrían su propia
dirección y su propio idioma, y no hay fuente pública de cuáles son en este modelo. Antes de intentarlo:

1. Ampliar el candado (spec §2b) con vectores: solo pedir códigos (`19 02`, `18 00`), con direcciones de una lista fija. **Nunca** `14` (borrar), `2E`,
   `2F`, `31` ni `10 02`. El cambio lo aprueba el usuario.
2. Empezar por `7E1`–`7E7`, que son estándar, sin abrir sesión (`10 03` cambia el modo del módulo por un momento). Llave en ON, motor apagado.
3. El airbag, al final y solo si lo demás salió limpio.

Con el adaptador actual quizá no se alcance: algunos módulos pueden estar en otros pines del conector.

**Riesgos.**

- Abrir sesiones extendidas en algunos módulos con el motor encendido puede activar testigos. Se recomienda
  hacerlo con el motor apagado y la llave en ON, y la interfaz lo indica.
- El barrido completo puede despertar módulos y gastar batería: limitarlo a < 5 min.

### B2. Estado de DTC UDS y FTB

**Qué es.** El byte de estado UDS tiene 8 bits:

| Bit | Significado |
|---|---|
| 0 | testFailed |
| 1 | testFailedThisOperationCycle |
| 2 | pendingDTC |
| 3 | confirmedDTC |
| 4 | testNotCompletedSinceLastClear |
| 5 | testFailedSinceLastClear |
| 6 | testNotCompletedThisOperationCycle |
| 7 | warningIndicatorRequested (MIL) |

**Diseño.**

- Tabla `spec/uds-status-bits.csv` con el nombre en español de cada bit.
- Función `DescribeStatus(byte)` → "Confirmado · Pide MIL · Falló desde el último borrado".
- Tabla `spec/ftb.csv` con los tipos de falla más comunes (SAE J2012-DA, categorías públicas):
  `0x11` corto a masa, `0x12` corto a batería, `0x13` circuito abierto, etc.
- Vectores de estado y FTB.

### B3. Información de ECU

**Qué es.** Identificar cada módulo (número de parte, calibración, software). Sirve para buscar actualizaciones y
boletines y para documentar el vehículo.

**Dónde está** (SAE J1979 para el modo 09; ISO 14229 e ISO 14230 para lo demás):

- Modo 09: `0904` (Calibration ID), `0906` (CVN), `090A` (nombre de la ECU), `0908` y `090B` (contadores IUPR).
- UDS: `22F180…22F18F`, `22F190` (VIN), `22F191`… (hardware y software).
- KWP: `1A90…1A9x`.

**Diseño.**

- Tabla `spec/ecu-identifiers.csv`: `servicio;id;nombre;formato(ascii|hex|bcd|counters)`.
  Ejemplo: `22;F187;Número de parte del fabricante;ascii`.
- `ReadEcuInfo(module)` recorre la tabla y tolera `7F 22 31` (no existe).
- El modo 09 multi-trama (CALID puede traer varias de 16 bytes) se cubre con vectores.
- **IUPR** (`0908`/`090B`): pares de contadores numerador/denominador por monitor. Se muestran como "Catalizador
  B1: 45/120 (37 %)".
- **PC:** sección "Identificación" por módulo. **Arduino:** ejemplo `EcuInfo`.
- **Android** (pedido del usuario, 2026-12-25; con los viajes): "Información del vehículo" en la sección Vehículo.
  - Desde que se borraron los códigos: arranques en frío (`30`) y distancia (`31`). Con la luz de falla encendida: distancia (`21`) y tiempo (`4D`).
    Norma OBD (`1C`). ✅ En el M7. Falta lo que conteste el modo 09 (`0904`, `090A`), que va con el resto de B3.
  - `FF` en `30` y `FFFF` en `31` son el **tope** del contador. Se muestran como "255 o más" y "65,535 km o más", o "no lo reporta" si el tablero marca
    menos que eso.

### B4. Modo 06 (resultados de pruebas de monitores)

**Qué es.** Valores medidos y límites de cada autoprueba de la ECU, por ejemplo la eficiencia del catalizador
contra su umbral. Permite ver que algo está por fallar **antes** de que aparezca el código.

**Diseño.**

- En CAN:
  - `0600` → MIDs soportados (bitmap, como el modo 01).
  - `06<MID>` → registros de 9 bytes `[MID TID UASID valor(2) min(2) max(2)]`.
- **UASID** (unit and scaling ID) define la unidad y la escala, según la tabla pública de SAE J1979 / ISO 15031-5.
  Va en `spec/mode06-uasid.csv` (`id;unidad;factor;offset;signed`).
- Nombres de MID y TID: tabla `spec/mode06-mid.csv` con los MID estándar (`01` = sensor O2 B1S1, `21` =
  catalizador B1, `31` = EGR, `39` = EVAP…).
- K-line y J1850 usan otro formato (`46`, TID + valor + límite en un byte): segunda etapa.
- **PC:** tabla con barras valor/mín/máx, en verde o rojo. **Arduino:** ejemplo `Mode06`.
- Vectores: respuestas `46` con varios registros, UASID con y sin signo.

### B5. Freeze frame por código y por frame

**Qué es.** Hoy se lee el frame 00. Algunas ECU guardan varios frames (01, 02…), uno por código.

**Diseño.** `ReadFreezeFrame(frame)`, que itera frames mientras `02 02 <frame>` devuelva un código distinto de
`00 00`. La interfaz muestra un selector de frame. Cambio pequeño en ambos núcleos y vectores.

### B6. Reporte de diagnóstico

**Qué es.** Un documento con fecha, vehículo (VIN decodificado, B8), adaptador, protocolo, códigos por módulo,
monitores, freeze frame e info de ECU. Para el cliente, el taller o el archivo.

**Diseño.**

- **PC:** plantilla HTML autocontenida (CSS en línea) y exportación a PDF con la impresión de WebView2, o
  "Guardar como HTML" sin dependencias.
- Opción "Ocultar VIN".
- **Arduino:** `printReport(Stream&)` en texto plano.
- ✅ **Android (0.13.0):** Códigos → Informe para el mecánico. PDF hecho con lo que trae Android, sin dependencias. VIN oculto si no se pide, lo que el usuario le nota, y el mantenimiento que
  toca (D9). Faltan los demás módulos (B1), la información de la ECU (B3) y compararlo con uno anterior.

### B7. Base de descripciones ampliada

**Qué es.** Hoy hay 73 descripciones propias. Los códigos genéricos son miles, y cada marca suma los suyos.

**Diseño y fuentes.**

1. Completar el rango genérico P0xxx/P2xxx/U0xxx con redacción propia en español, basada en los títulos genéricos
   que publican fabricantes y agencias. Se hace por lotes revisados de 100 códigos.
2. Por marca: solo de fuentes con licencia clara (documentación pública del fabricante, bases comunitarias con
   licencia abierta) o verificadas en vehículos.
3. Formato: `spec/dtc-descriptions/*.csv` por familia y marca. El generador produce tablas por marca.
4. **Arduino:** las descripciones viven en flash. Con ~3,000 códigos (~150 KB) no caben junto a BLE: compilarlas
   como opcionales (`OBD_DTC_DESCRIPTIONS=FULL|COMMON|NONE`) o dejarlas solo en la PC.

### B8. Decodificador de VIN

**Qué es.** Del VIN se obtienen:

- **WMI** (caracteres 1–3): fabricante y país;
- **año modelo** (carácter 10);
- **planta** (carácter 11);
- **dígito verificador** (carácter 9, obligatorio en Norteamérica).

**Diseño.**

- Tabla `spec/wmi.csv` (WMI → fabricante y país), de fuentes públicas.
- Tabla de años con el ciclo de 30 años: letras A–Y sin I, O, Q, U, Z, más dígitos 1–9. Para distinguir 1986 de
  2016 se usa el carácter 7 (en vehículos de Norteamérica, letra = 2010+).
- Validación del dígito verificador (transliteración + pesos 8-7-6-5-4-3-2-10-0-9-8-7-6-5-4-3-2, mod 11).
- Vectores con VINs válidos e inválidos.
- Uso: marca → catálogo de módulos (B1), perfil (C6) y memoria (A6).

### B9. Borrado selectivo por módulo

UDS `14 FF FF FF` (todos los grupos) o `14 <grupo>` en el módulo elegido; KWP `14 FF 00`.

- Precondición: motor apagado, llave en ON.
- Doble confirmación.
- Después se vuelven a leer los códigos para confirmar.

---

## Fase C: datos en vivo avanzados (v0.4)

### C1. Gráficas en tiempo real

**Diseño PC.**

- **ScottPlot 5** (`ScottPlot.WPF`, MIT), aprobado como dependencia. Tiene buen rendimiento con series que se
  actualizan en tiempo real (`DataStreamer`).
- Búfer circular por PID (`RingBuffer<(t, valor)>`, 10 min a 10 Hz = 6,000 puntos).
- Modos:
  - una gráfica por PID;
  - **combinada**, con varios PIDs y ejes normalizados;
  - XY, por ejemplo RPM contra MAF.
- Pausar, hacer zoom y exportar la vista a PNG o CSV.

**Android.** ✅ En el M7: consumo en barras por tramo recorrido, velocidad, RPM y refrigerante de cada viaje; en el que está en curso se actualizan cada
15 segundos. En vivo, la tarjeta del consumo lleva la de los últimos 3 minutos. Se dibujan en un `GraphicsView`, sin dependencia nueva. ScottPlot queda
para la PC.

**Arduino.** No hay pantalla. Se cubre con el tablero web (E3) o con salida en formato **Serial Plotter**
(`rpm:850 velocidad:40\n`), que el IDE de Arduino grafica directamente. Agregar `printPlotterLine()` a la
librería.

### C2. Tableros configurables

**Qué es.** Páginas con widgets (aguja, barra, número grande, indicador, mini-gráfica), configurables y con temas.

**Diseño PC.**

- Modelo JSON `dashboards.json`: páginas → widgets
  `{tipo, pid | pidCalculado, min, max, umbralAlerta, decimales, posición}`.
- Widgets como `UserControl` WPF con render vectorial.
- Editor simple:
  - cuadrícula de 3×4;
  - arrastrar PIDs a celdas;
  - propiedades en un panel.
- Modo pantalla completa ("modo auto").
- Rendimiento: los widgets se suscriben a un `LiveDataBus` que publica cada lectura, y el bus pide al núcleo solo
  los PIDs visibles (usa A1).

**Android.** Lo primero son las tarjetas de Android Auto (M6): en el teléfono se elige cuáles van y en qué orden, entre los PIDs útiles y lo
calculado (consumo, marcha, viaje). Las que el vehículo no da se omiten. La misma selección puede servir después para Manejo y Motor.

**Mini gráfica en las tarjetas** (pedido del usuario, 2026-12-25): una línea con los últimos minutos, detrás o debajo del número, en el teléfono y en
Android Auto. Va con el M6, porque las dos pantallas comparten el dibujo.

- Solo donde la tendencia dice algo: consumo, refrigerante, carga, riel, flujo de aire, aire de admisión y voltaje. Sin ella: marcha, distancia, tiempo y
  máximos.
- El historial se guarda en memoria, con la hora de cada lectura: los huecos se ven como huecos, no como una línea recta. Al conectar otro vehículo se
  borra.
- La escala de cada una tiene un mínimo de rango, para que un cambio de 0.1 V no parezca una caída.
- Gris al detener la lectura, igual que el número.

**Android Auto, segunda vuelta** (pedido del usuario, 2026-12-25, después de usarlo en la D-Max). En la 0.9.0; la marcha recomendada, en la 0.10.0.

- ✅ **Tema (S).** En Más → Auto se elige *Según el radio*, *Claro* u *Oscuro*; en el radio, un botón cambia entre claro y oscuro. La elección se recuerda.
- ✅ **Pestañas (M).** Las mismas vistas de En vivo (Manejo, Motor, Viaje y Todos) más **Mi tablero**, el que se arma en Más → Auto y con el que abre.
  - Hay que dibujarlas nosotros: las pestañas de Android Auto no se combinan con un dibujo propio. El toque sobre el dibujo sí llega a la app
    (`ISurfaceCallback.OnClick`, nivel de API 5): se vio en el registro del radio simulado. Falta comprobarlo en el radio de la D-Max; si no llega, se
    cambia de vista con un botón.
  - "Todos" no es la lista completa del teléfono: en el auto muestra solo lo marcado, en tarjetas grandes y por páginas de seis. Con el simulador
    muestra lo que trae de fábrica, porque lo que se marca ahí no se guarda. Viaje también tiene dos páginas.
  - Van en la franja que Android Auto aparta para su botón, así que no le quitan espacio al tablero. Miden entre 50 y 97 dp de alto, según el radio.
  - Al cambiar de vista solo se lee lo que esa vista muestra, y lo que siempre necesita el viaje.
- ✅ **Gasto del viaje (S).** Dos tarjetas más para elegir, con lo que la vista Viaje ya calcula: *Gasto estimado* ("Q5.20") y *Promedio del viaje*. Sin precio
  guardado, el gasto muestra una raya.
- ✅ **Marcha recomendada (M).** La tarjeta de la marcha se pinta de verde y muestra una flecha hacia arriba cuando conviene subir; de azul y hacia abajo cuando va
  ahogado. En el teléfono, la misma tarjeta lo dice con letras. Diseño en C3.
- ✅ **Medidor de combustible (S)** (pedido del usuario, 2026-12-25). Fuera de las seis tarjetas y en todas las pestañas: una barra, los galones y los km que alcanza,
  siempre como un rango. Sale del historial de llenados. Con otro vehículo o el simulador no se muestra el de la camioneta.

**Arduino.**

- Matriz LED: ampliar `LedMatrixStatus` con modos (RPM como barra, temperatura, MIL).
- OLED/TFT: E7.
- Web: E3.

### C3. PIDs calculados

**Qué es.** Valores que el vehículo no reporta y se calculan a partir de otros.

| PID calculado | Fórmula | Entradas |
|---|---|---|
| Consumo instantáneo, **gasolina** (L/h) | `MAF[g/s] × 3600 / (14.7 × 745)` | 0x10 (MAF), 0x51 (tipo de combustible). Si no hay MAF: MAP + IAT + RPM + cilindrada (speed-density) |
| ✅ Consumo instantáneo, **diésel** (L/h) | `C × 1.2e-4 × RPM × carga × Qref × s(RPM)`, con 4 cilindros. Ver "Consumo en diésel" | 0x04 (carga), 0x0C |
| ✅ Marcha estimada (caja manual) | RPM ÷ velocidad, comparado con la relación de cada marcha | 0x0C, 0x0D |
| ✅ RPM de salida de la caja | velocidad × (RPM por km/h aprendidas en la marcha directa) | 0x0D |
| Consumo directo | PID 0x5E (L/h), si existe | 0x5E |
| Consumo (L/100 km) | `L/h × 100 / velocidad[km/h]` (si la velocidad > 3 km/h) | anterior + 0x0D |
| Promedios | integración por tiempo: viaje, 10 s, hoy, semana, total | anterior |
| Combustible usado y costo | ∫ L/h dt × precio por litro (ajuste) | anterior |
| Litros en el tanque y autonomía | `nivel% × capacidad` (ajuste del vehículo); autonomía = litros / consumo promedio. Sin 0x2F, ver "Nivel estimado" | 0x2F |
| Boost (turbo) | `MAP − barométrica` (kPa → bar/psi) | 0x0B, 0x33 |
| Potencia por aire (aprox.) | `MAF × factor` (≈ MAF[g/s] × 1.25 hp en gasolina) | 0x10 |
| Potencia por torque | `torque[N·m] × RPM / 9549` (kW) | 0x62 × 0x63, 0x0C |
| Aceleración | derivada de la velocidad (filtro de 3 muestras) | 0x0D |
| ✅ Distancia | ∫ velocidad dt | 0x0D |

**Diseño.** Lo marcado con ✅ ya está en los dos núcleos, con vectores (spec §10), y en la app Android. Falta en la app de PC y en los
ejemplos de Arduino.

**Consumo en diésel** (investigado el 2026-12-25; sin probar en el vehículo). El MAF no sirve: un diésel aspira casi siempre lo
mismo y regula el combustible. En el ralentí de la D-Max daría 4.6 L/h, de 4 a 8 veces lo real.

- La norma (SAE J1979) define la carga del modo 01 en un diésel con **flujo de combustible**, relativo al máximo de esas RPM.
  Falta comprobar que esta ECU lo haga así.
- `Qref` = mm³ por inyección a plena carga. Punto de partida: **74 en el 2.5 L** y 88 en el 3.0 L, calculado con el torque y el
  consumo específico publicados.
- `s(RPM)` = cuánto baja ese máximo a pocas RPM: 700→0.50, 1000→0.65, 1400→0.90, 1800→1.00, 2800→1.00, 3600→0.95. La forma es
  supuesta; solo el ralentí se apoya en el manual (7–12 mm³ por inyección).
- `C` = calibración, empieza en 1. Sale del historial de llenados, de tanque lleno a tanque lleno (spec §10.5). Sin calibrar puede fallar un 30 % o más, y la app
  debe decirlo.
- **Antes de fijarlo:** motor caliente, en neutral, carga y RPM en ralentí y a 2000 rpm sostenidas. En ambos puntos debe dar de 7 a
  12 mm³ por inyección.
- El promedio es Σ litros ÷ Σ km, nunca el promedio de los instantáneos.

**Nivel estimado y autonomía sin 0x2F** (pedido del usuario, 2026-12-25; con los viajes). La D-Max no reporta el nivel. Se cuenta hacia atrás
desde un tanque lleno, con lo que ya existe para calibrar:

- `quedan = capacidad − litros gastados desde el último lleno`, con el consumo calibrado. `autonomía = (quedan − reserva) × km/galón`,
  mezclando lo de este tanque con lo del anterior, que pesa como 200 km: una bajada larga no debe duplicarla.
- **Lo manejado sin la app no se ve.** Se corrige con los km del tablero (km faltantes ÷ rendimiento promedio), o ajustando a mano con la aguja
  ("medio tanque").
- **Capacidad:** hay dos cifras para la TFS86 de 2.5 L. El [manual de Isuzu del Reino Unido 2012–2017](https://www.isuzu.co.uk/wp-content/uploads/2024/05/isuzu-d-max-owners-manual-combined-12-17my.pdf)
  dice **69 L (18.2 gal)**, para la de 6 marchas; una [ficha de Malasia](https://paultan.org/research/isuzu/d-max/mk2/double-cab-2.5l-4x4-mt-2014/) de la 4x4 de 5 marchas dice
  **76 L (20.1 gal)**. La del usuario es de **76 L**, confirmado por él el 2026-12-25 y con la aguja del tablero en su primer llenado.
- ✅ En el M7 (spec §10.5), con corrección por los km del tablero y capacidad editable; de fábrica, 76 L (69 hasta la 0.10.0). En la 0.10.0, el medidor en Android Auto. Falta ajustarlo a
  mano con la aguja.
- Se muestra como estimación, en un rango y redondeada. Desde el primer tanque lleno, con un margen del 30 %; con el siguiente, 15 %, y sigue bajando
  con cada tanque que coincide con los demás, hasta 5 % (pedido del usuario: "mientras más datos, mejor"). **Nunca reemplaza la aguja ni la luz de
  reserva**: quedarse sin diésel obliga a purgar el aire del sistema.
- Con la lectura de otros módulos (B1) quizá se pueda leer el nivel real del tablero de instrumentos.

**Historial de llenados** (pedido del usuario, 2026-12-25, después de su primer llenado: la versión anterior no pedía los galones del primero y parecía que no se había
guardado).

- ✅ Cada llenado, completo o parcial, con fecha, km del tablero, galones y costo. Se corrige o se borra, y todo lo demás se vuelve a calcular: la calibración, el
  rendimiento y lo que queda no se guardan, salen del historial.
- ✅ **Uno olvidado** se agrega con su fecha. La app separa lo que se manejó antes y después con los viajes guardados.
- ✅ Lo que se pagó pasa a ser el precio del galón, y con él el costo de cada viaje.
- ✅ **Foto de la factura.** Registrar llenado → Tomar foto o Elegir foto: llena galones, costo, fecha y, si la trae, la hora. El usuario revisa, escribe los km y guarda.
  - Se lee en el teléfono, sin internet: la factura trae nombre y NIT. La foto se borra al terminar. La toma la app de cámara, así que no hay permiso nuevo.
  - El motor es ONNX Runtime, de Microsoft (MIT). **Trae encendido un envío de datos de uso**; aquí va apagado por dos vías y `verify.ps1` revisa que siga así.
  - **Un número se acepta solo si galones por precio da el total.** Si no cuadra, ese dato queda como estaba y la app lo dice. A la fecha no la protege ninguna cuenta: una
    que no existe o que no ha llegado se descarta.
  - Lee RapidOCR (modelos PP-OCRv5 de PaddleOCR, Apache-2.0). Se comparó con Tesseract en la PC, con cinco facturas de Shell, UNO y Puma (2026-12-26): RapidOCR leyó
    completas las cinco, y Tesseract una. Torcidas, oscuras, borrosas o reducidas, 19 de 30 contra 3 de 30. ML Kit de Google no es libre y no cabe en la GPLv3.
  - Falta: probarla con más facturas y otras gasolineras. Los km no vienen en la factura; una foto del tablero queda como idea.

**Marcha y salida de la caja** (caja manual). El auto no las reporta. Con las relaciones de la caja, falta un solo número que cambia de una
camioneta a otra: las RPM por km/h en la marcha directa (diferencial, llanta y velocímetro). La app lo aprende sola, en cualquier marcha, tras
unos segundos a más de 40 km/h.

- **Caja de 5 del 2.5 L (MUA):** 4.008, 2.301, 1.427, 1.000 y 0.745; reversa 3.651. Coinciden el
  [folleto de Isuzu Sudáfrica 2018](https://autocatalogarchive.com/wp-content/uploads/2021/11/Isuzu-D-Max-2018-ZA.pdf) y fichas de Tailandia
  de 2014 y 2017. No se encontró ninguna de Latinoamérica.
- **Diferencial:** 4.100 en las altas y 4x4; 3.583 en las bajas. Con las llantas de fábrica, de 28.0 a 30.2 RPM por km/h en directa. En dos
  pruebas de manejo el tablero daba un 6 % menos. Por eso el rango creíble es de 26 a 33.
- No distingue la reversa de la 1ª (8 % de diferencia) ni la reductora (4L). El 3.0 y el 2.5 europeo de 6 marchas tienen otras relaciones.
- **Confirmado en la camioneta** (2026-12-25, 2.4 km): aprendió 30.1 RPM por km/h. Medido: 4ª en 30, 3ª en 43–44 y 2ª en 69–72; el cálculo da 30.1, 43.0 y
  69.3. La 5ª, confirmada ese mismo día en 34.9 km más: 22 a 23, y el cálculo da 22.5.

**Marcha recomendada** (pedido del usuario, 2026-12-25). ✅ En la 0.10.0, con la regla de spec §10.8 y sin comandos nuevos: con las relaciones se sabe a cuántas RPM
quedaría el motor en la marcha de al lado.

- Los umbrales salieron de dos recorridos reales (34.9 km, con 5ª). La primera idea avisaba subir 32 veces, casi siempre con carga 0: bajando con el motor frenando. Con
  un mínimo de 10 % de carga quedan 10 avisos, de 2 a 12 segundos.
- El usuario cambia a unas 2000 RPM (mediana de 1700 a 2250 según la marcha, sin contar la 1ª). Falta probarla en carretera larga y con carga: puede necesitar otros números.
- Es una sugerencia para gastar menos: no sabe si viene una cuesta, un rebase o si la camioneta remolca, y nunca usa rojo ni sonido.

**Precio del combustible (Guatemala).** El Ministerio de Energía y Minas publica precios semanales en su
[página](https://mem.gob.gt/que-hacemos/hidrocarburos/comercializacion-downstream/precios-combustible-nacionales/), sin API.
[Living in Guatemala](https://livinginguatemala.com/es/datos-abiertos/) los republica en JSON, gratis y sin clave; pide que se le dé
crédito. No tiene garantía: el usuario siempre puede escribir su precio.

- Tabla `spec/calculated-pids.csv`: `id;nombre;unidad;entradas;tipo(instant|integral|derivada|promedio)`.
- Fórmulas en ambos núcleos, verificadas con vectores de series temporales:
  `calc_series.txt: id | (t,pid=val)… | resultado`.
- Ajustes requeridos por vehículo (capacidad del tanque, cilindrada, precio): en el garaje (D5).
- Las integrales usan `dt` real entre lecturas; si no hay lecturas por más de 5 s, se cortan (con 2 s, un solo timeout del adaptador ya
  perdía distancia).

### C4. PIDs personalizados

**Qué es.** El usuario define un PID del fabricante, por ejemplo la temperatura de la transmisión de su vehículo:

```
nombre: Temp. ATF   cabecera: 7E1   petición: 2101   respuesta: 6101
fórmula: (B19 - 40)   unidad: °C   min: -40   max: 150
```

**Diseño.**

- **Evaluador de expresiones propio y compartido.** Gramática pequeña:
  - números;
  - variables de byte `A`…`Z`, `AA`…, `B0`…`B255`;
  - operadores `+ - * / % ( )`;
  - funciones `min`, `max`, `abs`, `signed8(x)`, `signed16(x,y)`;
  - bits `bit(x,n)`.

  Implementación con un parser recursivo descendente, ~250 líneas en cada lenguaje, sin dependencias.
  **Vectores** `expressions.txt` (expresión · bytes · resultado) garantizan que C# y C++ evalúen igual.
- Formato de intercambio `custom-pids.csv`, para poder importar listas de la comunidad que tengan licencia
  compatible.
- Petición: se reutiliza `RequestAsync` con `ATSH` y `ATCRA` del PID, y se vuelve al estado normal.
- Se integran a datos en vivo, gráficas, tableros y grabación como cualquier PID.

### C5. Escáner de PIDs ⭐ (Ciaz)

**Qué es.** Recorrer un rango de identificadores en un módulo para descubrir qué datos expone:

- UDS `22 0000–FFFF` (en la práctica, rangos como `22 1000–1FFF` o `22 F400–F4FF`);
- KWP `21 00–FF`.

Así se descubren PIDs del fabricante que luego se convierten en PIDs personalizados (C4).

**Diseño.**

- Parámetros: módulo (cabecera), servicio (`21`/`22`), rango, pausa entre peticiones y sesión previa opcional.
- Clasificación de respuestas:
  - positiva (`61`/`62`): se guardan los bytes;
  - `7F xx 31` (fuera de rango): se descarta;
  - `7F xx 78`: se espera;
  - `7F xx 33` (acceso de seguridad): se anota como "protegido".
- **Muestreo diferencial:** cada identificador positivo se lee 3 veces separadas por 1 s, con el motor en dos
  estados (ralentí y 2,000 rpm). Se marcan los bytes que cambian: son candidatos a sensores.
- Salida: CSV `id;bytes;cambia;notas` y una traza `.obdtrace` (A5).
- **PC:** pestaña "Explorador" con tabla y botón "Crear PID personalizado" desde la fila.
- **Arduino:** ejemplo `PidScanner` que imprime CSV por `Serial`.
- **Seguridad:** solo servicios de lectura (`21`, `22`). Nunca `2E`, `2F`, `31` ni `3B`.

### C6. Perfiles de vehículo

**Qué es.** Un perfil reúne, para marca + modelo + años:

- protocolo o variante preferida;
- catálogo de módulos (B1);
- PIDs personalizados (C4);
- secuencia de diagnóstico;
- datos del vehículo (tanque, cilindrada, combustible).

**Diseño.**

- Formato abierto `spec/profiles/<marca>/<modelo>.json`, validado con un JSON Schema
  (`spec/profiles/schema.json`). Ejemplo **ilustrativo**: la variante y los datos del Ciaz están por confirmar
  con la captura real.

  ```json
  {"id":"suzuki-ciaz-2015-2019","brand":"Suzuki","models":["Ciaz"],"years":[2015,2019],
   "match":{"wmi":["MA3"],"vinYear":["F","G","H","J","K"]},
   "connection":{"variant":"kwp-fast-8110f1"},
   "modules":[{"name":"Motor","request":"8110F1","family":"kwp"}],
   "customPids":[{"name":"…","request":"21xx","formula":"…"}],
   "vehicle":{"tankLiters":43,"displacementCc":1373,"fuel":"gasolina"}}
  ```

- Selección automática por VIN (WMI + año, B8). El usuario puede elegir otro perfil.
- **Arduino:** perfiles compilados (subconjunto) o enviados desde la PC. No hay sistema de archivos práctico.
- Fuente de los perfiles: nuestros vehículos, a partir de capturas y del escáner. Se aceptan contribuciones vía PR.

### C7. Unidades e idioma

- Conversión de unidades centralizada en el núcleo, con su tabla `spec/units.csv`: °C/°F, km/h/mph, kPa/psi/bar,
  L/100 km, km/L y mpg.
- Los textos de la interfaz de la PC pasan a recursos `.resx` (es, en).
- En Arduino, los textos del núcleo (nombres de PID y descripciones) se generan en el idioma elegido en tiempo de
  compilación (`OBD_LANG_EN`).

### C8. Lista de todos los sensores

Vista plana de todos los PIDs soportados, con búsqueda, orden (por nombre, PID o valor) y favoritos. Es una vista de la PC sobre la infraestructura de A1 y C1.

---

## Fase D: grabación, viajes y GPS (v0.5)

### D1. Grabador de datos

**Qué es.** Grabar los PIDs elegidos con su hora (y GPS si hay), reproducir la grabación con gráficas y exportarla
a CSV.

**Diseño.**

- **PC:** SQLite (`Microsoft.Data.Sqlite`, MIT, aprobado como dependencia) con tablas:
  - `sessions(id, inicio, vin, notas)`;
  - `samples(session, t_ms, pid_key, valor)`;
  - `events(session, t_ms, tipo, dato)`, para códigos aparecidos o desconexiones.
- Exportación CSV "ancha": una columna por PID, interpolada a la rejilla de tiempo elegida (100 ms, 1 s).
- Reproducción: un `LiveDataBus` alimentado desde la base, así que los mismos tableros y gráficas funcionan en
  reproducción.
- **Arduino:**
  - CSV por `Serial` (`t,pid,valor`), que la PC puede capturar;
  - o tarjeta microSD por SPI (módulo externo) con la librería `SD`;
  - o envío por WiFi (E4) cuando el transporte sea BLE, si el hardware lo permite (ver E2).
- Formato de intercambio documentado en `spec/recording-format.md`.

### D2. GPS y mapa

- **PC:** `Windows.Devices.Geolocation`, que usa la ubicación de Windows (WiFi o GPS interno si lo hay). Los
  vehículos no reportan GPS por OBD.
  - Mapa: exportar GPX o KML (sin dependencias) o ver con Leaflet + OpenStreetMap en WebView2.
  - Atención a los términos de uso de los mosaicos de OSM: con mucho uso conviene un proveedor propio.
- **Arduino:** módulo GPS UART (NEO-6M/M8N) en `Serial1`, librería TinyGPS++. Ojo: `Serial1` choca con el
  transporte UART (usar SoftwareSerial o elegir uno).
- **Android** (pedido del usuario, 2026-12-25; después de los viajes). ✅ En el M8, salvo lo que se indica:
  - La ubicación es **opcional**: sin permiso, los viajes se graban igual. Se guarda solo en el teléfono y no sale en el registro compartido
    ni en las exportaciones, salvo que el usuario lo pida.
  - La ruta se dibuja **sobre una cuadrícula, sin mapa de fondo**: descargar mosaicos le diría a un servidor por dónde anda el usuario. Un mapa
    de fondo sería una opción aparte, apagada.
  - Colores por velocidad, y marcas de **frenazo** y **acelerón** con su hora. Se detectan con el cambio de velocidad del auto entre lecturas,
    descartando los huecos (spec §10.6). Los límites, 3.0 y 2.0 m/s², quedan por encima de un recorrido normal medido en la D-Max; se ajustan con más viajes. Las curvas fuertes necesitarían el acelerómetro del teléfono.
  - **Velocímetro contra GPS:** la diferencia a velocidad estable se muestra en Viajes (spec §10.7). Falta usarla para corregir la distancia y el consumo.
  - La ruta va en un archivo aparte que no entra en el respaldo de Google. Falta acercar y mover el dibujo.
  - Permiso adicional para el servicio: `FOREGROUND_SERVICE_LOCATION`.
- Velocidad GPS contra velocidad OBD: sirve para calibrar el velocímetro.

### D3. Viajes y ciclos de manejo

**Qué es.** Detectar automáticamente los viajes y guardar estadísticas: distancia, duración, consumo, costo,
velocidad promedio y máxima, tiempo en ralentí.

**Diseño.**

- Inicio del viaje: RPM > 400 o velocidad > 0. Fin: RPM = 0 durante 60 s o desconexión.
- Agregados en la base (D1) por viaje, día, semana y mes, con gráficas por período.
- **Android** (pedido del usuario, 2026-12-25): ✅ en el M7. Cada viaje se guarda solo mientras se maneja, con una muestra por segundo, el costo con
  el precio de ese día, la lista por semana y mes, y el detalle con gráficas. Se comparte como CSV. Un corte de Bluetooth o una parada de menos de 30
  minutos no lo parten en dos. Los del simulador y los de menos de 100 metros no se guardan.
- **Arduino:** solo acumula el viaje actual (RAM) y lo imprime al terminar.

### D4. Pruebas de desempeño

**Qué es.** 0–100 km/h, 0–60 mph, 402 m (¼ de milla), distancia y tiempo de frenado 100–0.

**Diseño.**

- Muestreo de la velocidad lo más rápido posible: solo el PID 0x0D, con A1 y A2 (≥ 10 Hz). Interpolación lineal
  para el instante en que se cruza cada umbral.
- La resolución de la velocidad OBD es 1 km/h y la latencia ~50 ms: precisión de ±0.1 s en 0–100. Se muestra
  junto al resultado.
- Distancia: integración trapezoidal. Con GPS se puede fusionar para mejorar.
- Detección de arranque: velocidad 0 estable durante 1 s → la primera muestra > 0 inicia el cronómetro.
- **Seguridad:** advertir que se haga solo en un lugar cerrado y seguro.

### D5. Garaje y respaldo

- Varios vehículos, cada uno con:
  - VIN, nombre y foto opcional;
  - perfil (C6);
  - memoria de conexión (A6);
  - datos (tanque, cilindrada, precio del combustible);
  - historial de diagnósticos (B6) y viajes (D3).
- ✅ Respaldo y restauración en un `.zip` con los ajustes y las bases (Android, Más → Respaldo). Falta lo mismo por vehículo.
- **Arduino:** un solo vehículo (EEPROM).

### D6. Grabación en segundo plano (Android)

**Qué es.** Grabar mientras se maneja, con la pantalla apagada o con otra app (mapas, música) al frente.

**Diseño.**

- **Servicio en primer plano** de tipo `connectedDevice`. "Primer plano" es el nombre que le da Android: la app no tiene que
  estar a la vista, pero sí hay una **notificación fija** con el estado y el botón Detener.
  - Permisos: `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_CONNECTED_DEVICE` y `POST_NOTIFICATIONS` (Android 13+).
  - Es el mismo servicio que necesita el M6 (Android Auto): se hace una sola vez.
- **Una sola lectura en vivo** para pantalla, grabador y Android Auto: hecho en el M6 (`LiveReader`), con el servicio en primer plano y su notificación.
- **Primera versión:** se inicia al tocar Conectar, con la app visible, y luego se puede salir de ella.
- **Después, inicio automático** al detectar el adaptador, para no abrir la app. Android limita arrancar servicios desde
  segundo plano; la vía a investigar es `CompanionDeviceManager`. No está comprobado que sirva con este clon.
- Si se pierde el adaptador, reintenta con esperas crecientes. Si el adaptador se reinicia, vuelve a conectar desde el `ATZ`.
- **Fin del viaje** (D3): cierra la grabación, suelta el Bluetooth y termina el servicio. No debe consultar a la ECU
  indefinidamente con el auto apagado. Hay que medir si las consultas la mantienen despierta y cuánta batería gastan.
- **Samsung** puede suspender apps en segundo plano: guiar al usuario para excluirla del ahorro de batería.
- Solo lectura (spec §2b), como el resto de la app.

**Terminado cuando:** en el S23, un viaje real de 30 min con la pantalla apagada y otra app al frente queda grabado sin
huecos, salvo reconexiones anotadas, y el servicio termina solo al apagar el auto.

### D7. Historial y análisis estadístico (sin ML)

**Qué es.** Aprender qué es normal en este vehículo y avisar cuando algo cambia. **Solo estadística clásica**: con un
vehículo hay pocos datos y casi ninguna falla de la cual aprender. Todo corre en el teléfono, sin internet, y cada aviso se
puede explicar con números. Depende de D1 y D3, y en Android de D6.

**Principio: comparar en condiciones iguales.** Cada lectura se clasifica por RPM, carga y temperatura, y solo se compara
con su grupo. Los datos de un mismo ciclo no son simultáneos (unas 5 consultas por segundo): se descartan los transitorios.

| Pregunta | Método |
|---|---|
| ¿Qué es normal? | Mediana y percentiles por grupo |
| ¿Esta lectura es rara? | Distancia a la mediana en unidades de MAD |
| ¿Se degrada poco a poco? | EWMA y pendiente de Theil-Sen |
| ¿Cambió de golpe? | CUSUM |
| ¿Dos señales dejaron de cuadrar? | Regresión simple y sus residuos |

**Primeras métricas:**

- ✅ **Lo que hace falta se guarda desde la 0.10.0:** cada viaje lleva además voltaje, riel, flujo de aire y aire de admisión, uno cada 5 segundos por turnos (cada dato,
  cada 20 s), para no atrasar los relojes. Solo con el motor en marcha: el voltaje en reposo todavía no se guarda.
- **Batería y alternador:** voltaje en reposo, caída al dar marcha y carga. La caída exige leer solo el voltaje.
- **Termostato:** minutos hasta calentar según la temperatura inicial, y estabilidad después.
- **Riel de combustible:** desviación por zona de RPM y carga.
- **Aire (MAF):** desviación por zona. Es una tendencia, no un diagnóstico.
- **Turbo:** cuando se confirme la escala de la D-Max (§12).

**Datos.** Muestras crudas unas semanas (configurable) y resúmenes por viaje y grupo sin límite, en la base de D1.
Exportables. El historial se guarda por vehículo, solo en el teléfono, y no se comparte sin que el usuario lo pida.

**Avisos.**

- Dicen la métrica, el valor, lo normal, la condición y desde cuándo. Por ejemplo: "Riel 8 % debajo de lo normal a
  1500–2000 rpm en los últimos 5 viajes".
- Exigen un mínimo de muestras y que el cambio se repita en varios viajes, para evitar falsas alarmas.
- Dicen que algo cambió, **no qué pieza falló**.

**Límites conocidos.** Necesita una línea base, estimada en 2 a 4 semanas de uso normal. Si algo ya está mal, lo aprende como
normal: se suman límites fijos con fuente (manual o norma). Después de un servicio, el usuario puede reiniciar la línea base.

**Implementación.** Las fórmulas van en `ObdReader.Core`, con casos en `spec/test-vectors/`. El Arduino queda fuera por memoria:
al hacerlo hay que anotar esa excepción a la paridad en `spec/PROTOCOL.md`.

**Terminado cuando:** con series sintéticas detecta una deriva y un salto conocidos y no avisa en una serie estable; y con
viajes reales de la D-Max muestra la línea base y la tendencia de batería, termostato y riel.

### D8. Estadísticas de manejo del conductor (a futuro)

**Qué es.** Cómo maneja el usuario y cómo cambia con el tiempo (pedido del usuario, 2026-12-25). D7 mira a la camioneta; esto, a quien la maneja. Sale de lo
que ya se guarda en cada viaje: no hacen falta consultas nuevas.

- **Por semana y por mes:** frenazos y acelerones por cada 100 km (spec §10.6), parte del tiempo en ralentí, RPM a las que sube cada marcha, tiempo con el
  motor ahogado o muy revolucionado, velocidad en carretera, y rendimiento.
- **Compararse consigo mismo**, no con otros: "este mes, 12 % menos ralentí que el anterior". Con viajes parecidos: ciudad con ciudad y carretera con carretera,
  que se distinguen por la velocidad promedio y las paradas.
- **Qué cuesta cada hábito**, cuando se pueda calcular: "el ralentí de esta semana gastó 0.6 gal, Q20".
- Con pocos viajes no se dice nada: hace falta un mínimo de km. Sin calificación única ni regaños: datos y tendencia.
- Son datos personales: solo en el teléfono, sin compartir ni subir nada.
- Depende de D2 (eventos), de la marcha recomendada (C3) y de tener viajes acumulados.

### D9. ✅ Mantenimiento

**Qué es.** Qué revisión o cambio toca y qué está vencido, con el programa del manual (pedido del usuario, 2026-12-26). En la app Android, en Vehículo → Mantenimiento.

- **Los datos** salen del manual de la D-Max del usuario (TFR/TFS 85 y 86, noviembre de 2014, páginas 6-123 a 6-127): intervalos y páginas, que son hechos. Las explicaciones son propias; no
  se copia el texto del manual. Otras ediciones traen otros intervalos: la del Reino Unido, el doble en varias.
- **El cálculo** está en los dos núcleos (spec §10.9), con vectores. No se le pregunta nada al vehículo.
- **El kilometraje** se estima con el último llenado y lo medido. La D-Max no reporta el del tablero.
- **Avisos:** uno solo, que se actualiza; cada cosa suena una vez en el teléfono y una en Android Auto.
- **Falta:** intervalos propios (por ejemplo, el del taller), costo de cada servicio, el programa de otros vehículos (C6, G6), y la pantalla en la PC.

---

## Fase E: plataformas y conectividad del Arduino (v0.6)

### E1. CAN directo en el UNO R4 (sin ELM327)

> **Estado: descartado por ahora (decisión del 2026-12-02).** No se quiere cablear un transceptor al bus CAN dentro de la cabina.
> El diseño queda documentado por si se retoma. El refactor `ObdLink` de abajo **sí** conviene hacerlo en algún momento,
> porque también facilitaría E2, F4 y una interfaz CAN-USB en la PC.

**Qué es.** El microcontrolador del UNO R4 (Renesas RA4M1) tiene un **controlador CAN integrado**. Con un
transceptor CAN de ~US$3 (SN65HVD230 o MCP2551) conectado a los pines 6 y 14 del conector OBD, se habla CAN
directamente:

- sin ELM327;
- sin las limitaciones de los clones;
- mucho más rápido (sin la conversión ASCII).

Solo sirve para vehículos con CAN (≈2008+), pero esa es la mayoría.

**Diseño.**

- **Refactor del núcleo:** separar "qué pedir" de "cómo se transporta".
  - Hoy `ObdClient` habla ELM: texto, `ATSH`, líneas.
  - Nueva interfaz `IObdLink` / `ObdLink`:
    `Request(header, payload, expectedResponses) → messages`, más `SetFilter` y `SetFlowControl`.
  - Implementaciones:
    1. `ElmLink`: lo de hoy (genera `ATSH`, texto, parseo);
    2. `CanLink`: tramas CAN nativas + **ISO-TP propio**.
  - Las funciones de alto nivel (códigos, PIDs, VIN, módulos) se escriben contra `ObdLink`.
- **ISO-TP propio (ISO 15765-2):**
  - segmentación del envío (First Frame, Consecutive Frames);
  - envío del **Flow Control** (`30 00 00`) al recibir un First Frame;
  - tiempos N_As, N_Bs, N_Cr;
  - relleno con `0x55` o `0xAA`.

  Va en el núcleo portable y se prueba con vectores de tramas en el host.
- **Detección de bus:** probar 500 kbps y luego 250 kbps, enviando `7DF 02 01 00` y esperando `7E8–7EF`, y 11 bits
  antes que 29 bits.
- **Hardware:** `Arduino_CAN` del core Renesas (`CAN.begin(CanBitRate::BR_500k)`), pines CANTX/CANRX del R4.
  Documentar el diagrama de conexión y la **advertencia de aislamiento** (alimentación desde el pin 16 con
  regulador; masa común en el pin 4/5).
- **PC:** no aplica directamente. Una interfaz CAN-USB (candleLight/gs_usb, PCAN) sería otro transporte
  `CanLink` en la PC: opcional, a futuro.
- **Pruebas:** simulador a nivel de trama CAN (`CanSimulator`) con las mismas ECU que el simulador ELM. Los
  vectores de alto nivel deben dar el mismo resultado por `ElmLink` y por `CanLink`.

**Riesgo.** Conectar mal al bus CAN del vehículo puede causar errores de bus. Por eso el transceptor debe quedar
en modo solo-escucha hasta confirmar la velocidad.

### E2. Puerto a ESP32 (Bluetooth clásico)

> **Estado: en espera.** Se decide después de probar el UNO R4 WiFi con un adaptador BLE. Se hace si el BLE no funciona
> o no es fiable, o si se quiere usar el adaptador Bluetooth clásico actual en un microcontrolador.

**Qué es.** El ESP32 "clásico" (no el S3) **sí tiene Bluetooth clásico**. Con `BluetoothSerial` en el core
Arduino-ESP32 puede conectarse a tu adaptador actual (SPP) igual que la PC. Además puede usar WiFi para internet
mientras usa BT para el adaptador (coexistencia).

**Diseño.**

- El núcleo ya es portable. Faltan:
  1. `ObdPlatformEsp32` (`millis`, `yield`, que ya existen en el core ESP32);
  2. `ObdBtClassicTransport` sobre `BluetoothSerial`: `SerialBT.connect("OBDII")` o por MAC, con PIN `1234`;
  3. `library.properties`: `architectures=renesas_uno,esp32`, con transportes condicionados por
     `#if defined(ARDUINO_ARCH_ESP32)`.
- `build.ps1`: agregar la placa `esp32:esp32:esp32` a la matriz de compilación. Requiere descargar el core ESP32
  (~500 MB), con tu aprobación.
- El ESP32-S3 (el mismo radio del UNO R4) **no** tiene BT clásico: documentarlo en la tabla de compatibilidad.

### E3. Tablero web servido por el Arduino

**Qué es.** El Arduino sirve una página que muestra códigos y datos en vivo en el teléfono, sin app.

**Diseño.**

- Página HTML+JS mínima, comprimida en flash (`PROGMEM`, gzip ~10 KB).
- Endpoint `/api/live` (JSON) y `/api/dtc`. En ESP32, WebSocket para empujar datos.
- **Limitaciones del UNO R4 WiFi:**
  - Con **adaptador WiFi**, el R4 está conectado a la red del adaptador. Puede servir la página en esa misma red:
    el teléfono se une a "WiFi_OBDII" y abre `http://<ip-del-R4>`. Funciona, pero el teléfono pierde internet.
  - Con **adaptador BLE**, el R4 **no puede usar WiFi al mismo tiempo**: no hay tablero web.
  - Con **E1 (CAN directo)** o **UART**, el R4 crea su propio punto de acceso y sirve la página. Es la combinación
    ideal.
- En ESP32 (E2): BT clásico al adaptador + WiFi AP para la página, al mismo tiempo.

### E4. MQTT / n8n / Home Assistant

**Qué es.** Publicar lecturas y códigos en un servidor, para alertas ("el auto tiene un código nuevo") o históricos.

**Diseño.**

- **PC:** publicador MQTT (`MQTTnet`, MIT, aprobado como dependencia) o webhook HTTP con:
  - lecturas cada N s;
  - evento al aparecer o borrarse un código;
  - descubrimiento automático de Home Assistant (`homeassistant/sensor/.../config`).
- **Arduino:** `ArduinoMqttClient` en ESP32 o en el R4 con transporte CAN o UART (no con WiFi/BLE de adaptador,
  por la limitación del radio).
- n8n: webhook simple con JSON `{vin, timestamp, dtcs:[…], pids:{…}}`.
- **Privacidad:** el VIN y la ubicación son datos personales. Opción para enmascararlos.

### E5. Telemetría ABRP (vehículos eléctricos)

Enviar datos a A Better Route Planner con su API pública: estado de carga, potencia y velocidad.
Requiere:

- PIDs de batería de cada vehículo eléctrico (C4 y C6), porque no son estándar;
- API key del usuario.

Prioridad baja salvo que haya un vehículo eléctrico que soportar.

### E6. PC como emulador ELM327

Exponer el `Elm327Simulator` por TCP en el puerto 35000 (y opcionalmente como puerto COM virtual). Sirve para:

- probar otras apps OBD contra nuestro vehículo simulado;
- **reproducir capturas reales (A5)** ante cualquier app.

Es pequeño: un `TcpListener` y el simulador o `ReplayTransport` detrás.

### E7. Pantalla externa en el Arduino

> **Estado: con las bases listas (2026-12-25), en otra sesión.** La guía, con decisiones, compras e hitos, está en [`ARDUINO-PANTALLA.md`](ARDUINO-PANTALLA.md). Lo de abajo es la idea original.

OLED SSD1306 por I2C (librería Adafruit, licencia BSD) o TFT ST7789 por SPI. Modos:

- RPM y temperatura grandes;
- lista de códigos;
- estado de la conexión.

Con un botón para cambiar de página. Ejemplo independiente para no cargar la librería base.

---

## Fase F: funciones de servicio y codificación (v1.0+, alto riesgo)

> ⚠️ Estas funciones **escriben** en las ECU. Un error puede dejar un módulo inutilizable ("brickeado") o crear
> condiciones inseguras (frenos de estacionamiento, airbag). Se recomienda abordarlas **solo** con:
> documentación del fabricante, un vehículo de prueba propio y respaldos.

### F1. Restablecimientos de servicio

Ejemplos:

- aviso de cambio de aceite (Dacia/Renault, GM);
- degradación del aceite de la CVT (Nissan, Mitsubishi);
- reaprendizaje del acelerador (Sirius D42);
- modo de servicio del freno de estacionamiento eléctrico (Kia Optima).

**Diseño del framework (`IServiceProcedure`):**

- Pasos declarativos en `spec/service-procedures/*.json`:
  - precondiciones (motor apagado, voltaje ≥ 12.2 V, velocidad 0);
  - comandos (`10 03`, `31 01 xxxx` RoutineControl, `2E xxxx` WriteDataByIdentifier);
  - respuesta esperada;
  - lectura de verificación.
- Ejecución:
  - **modo ensayo** (muestra los comandos sin enviarlos);
  - confirmación explícita con el texto del riesgo;
  - registro firmado con fecha en la traza (A5).
- Solo procedimientos **documentados públicamente o verificados** en un vehículo propio. Cada uno lleva su fuente.

### F2. Pruebas de actuadores

UDS `2F <DID> 03 <valor>` (InputOutputControlByIdentifier): encender el ventilador, la bomba de combustible o un
inyector.

- Requiere catálogo de DIDs por modelo.
- Tiempo máximo de activación y `2F <DID> 00` (devolver el control a la ECU) **siempre**, incluso si falla la
  conexión: se envía en el `finally` y se reintenta.

### F3. Codificación y adaptaciones

- Codificación larga VAG MQB: `22 0600` / `2E 0600` con acceso de seguridad `27`.
- Adaptaciones.
- Codificación de inyectores (Delphi).

Es la función más compleja y riesgosa:

- requiere respaldo previo obligatorio;
- requiere validación de longitud y checksum;
- requiere manejo de acceso de seguridad (seed/key, que suele ser propietario).

**Recomendación:** no implementarla salvo un caso de uso concreto. Si se hace, empezar por **lectura y respaldo**
de la codificación, sin escribir.

### F4. VW TP 2.0

Protocolo de VAG en CAN anterior a UDS (≈2004–2010), usado para módulos que no hablan ISO 15765.

- Establecimiento de canal: `200` → `2xx` con la dirección del módulo.
- Parámetros de temporización.
- Mantener vivo (`A3`).
- Mensajes KWP dentro del canal.

Con ELM requiere `ATCAF0`, `ATSH` y manejo manual
de secuencia. Con E1 (CAN directo) es más limpio. Prioridad: solo si hay un VAG de esa época.

### F5. Nissan Consult II / III

Protocolos propietarios de Nissan. Mismo
criterio: solo con un vehículo Nissan para validar.

---

## Fase G: calidad, distribución y operación (continua)

### G1. ✅ CI en GitHub Actions ⭐

[`.github/workflows/verify.yml`](../.github/workflows/verify.yml) corre con cada pull request y con cada cambio que llega a `main`, en dos trabajos a la vez:

1. **Windows:** `verify.ps1 -Strict -SkipArduinoBuild`: tablas generadas al día, pruebas C# y de la app, WPF, APK de depuración y pruebas C++ con el g++ que ya
   trae el equipo de GitHub. Con `-Strict`, un paso sin su herramienta es una falla.
2. **Linux:** `arduino/build.ps1`, los ejemplos para el UNO R4, con arduino-cli, la placa y ArduinoBLE en caché.

- Las versiones son fijas, las mismas de `C:\Tools`: al actualizar una herramienta, se cambia en los dos lados. Las acciones van por su commit y arduino-cli se revisa con
  su SHA-256.
- Solo lee el repo: sin secretos, sin firma y sin publicar nada. El APK que compila no se guarda.
- En un repo público, los equipos estándar de GitHub son gratuitos.

### G2. Ejecutable autocontenido e instalador

- `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true`:
  un `ObdReader.exe` que no necesita .NET instalado. Pesa ~70 MB comprimido y ~150 MB sin comprimir, porque WPF
  pesa. Descarga los runtime packs, ~100 MB, con tu aprobación.
- Opcional: MSIX o Inno Setup para un instalador con acceso directo.
- Firma de código: opcional; sin ella, Windows SmartScreen advierte al abrir.
- Publicación como *GitHub Release* desde la CI cuando se crea un tag `v*`.

### G3. Persistencia de ajustes

- **PC:** `%APPDATA%\ObdReader\settings.json` con:
  - último transporte, puerto y dispositivo BLE;
  - protocolo o variante;
  - unidades e idioma;
  - PIDs favoritos.
- **Arduino:** EEPROM (ver A6). Se agrega a la par de A6.

### G4. Library Manager de Arduino

Requisitos:

- un repo público **solo para la librería**: el registro pide que `library.properties` esté en la raíz;
- `library.properties` válido;
- `keywords.txt`;
- tags `x.y.z`;
- PR al registro `arduino/library-registry`.

Alternativa sin publicar: instalar desde ZIP (`Sketch → Include Library → Add .ZIP`).

### G5. Base de compatibilidad

`docs/compatibility.md`, alimentada por las capturas (A5) y las huellas (A3):

| Vehículo | Año | Protocolo/variante | Adaptador | Funciona | Notas |
|---|---|---|---|---|---|
| Isuzu D-Max | 2015 | CAN 11/500 (estimado) | clon BT clásico | ✅ | |
| Suzuki Ciaz | 2016 | ? | clon BT clásico | ❌ | pendiente: búsqueda profunda y captura |

### G6. Universalizar lo hecho a la medida de la D-Max (muy a futuro)

**Decisión del usuario (2026-12-25):** está bien que la app quede hecha a la medida de su camioneta. Hacerla universal es una idea a
muy largo plazo y no debe frenar ni complicar nada de lo de ahora.

| Lo que es de la D-Max | Cómo sería para cualquier vehículo |
|---|---|
| Vistas y relojes de En vivo, elegidos entre sus 28 parámetros | Vistas configurables (C2), propuestas según lo que el vehículo soporta |
| La lista de los 11 que "siempre dan el mismo valor" | Detectarlos solos después de unos minutos de lectura |
| Consumo: diésel 2.5 L, `Qref` 74 y su curva | Motor, cilindrada y combustible por vehículo (D5); en gasolina, por MAF |
| Marcha: caja manual de 5 | Número de marchas por vehículo; en automáticas, leer la caja si lo permite |
| Escala de la presión del turbo (por confirmar) | Perfil del vehículo (C6) |
| Precio de Guatemala, quetzales y km por galón | País, moneda y unidades (C7) |
| Un dato por consulta, en turnos | **Autocalibración de la lectura**: la app prueba y elige lo más rápido (abajo) |

**Autocalibración de la lectura** (idea del usuario, 2026-12-25; junto con la compatibilidad universal, no antes). Al conectar por primera vez
con un vehículo y un adaptador, la app mide sola cuál es la forma más rápida de leer que no pierde respuestas, y la recuerda para esa pareja.
Reúne A1 (varios datos por consulta), A2 (no esperar a otras computadoras, tiempos) y A6 (recordarlo).

- Prueba, de lo seguro a lo rápido: un dato por consulta (lo de hoy), grupos de 2 a 6, sufijo de respuestas y, al final, tiempos de espera
  más cortos. Se queda con lo último que no perdió nada en varias repeticiones, comparando los valores con los de un dato por consulta.
- Si más adelante empieza a perder respuestas, vuelve un paso atrás sola. El usuario puede repetir la prueba.
- Sigue siendo solo lectura. Los grupos ya pasan el candado (spec §2b). El sufijo y los otros tiempos necesitan antes sus casos en
  `spec/test-vectors/read_only.txt`.

| En la D-Max | Hoy (medido) | Con grupos (estimado) | Con grupos y sufijo (estimado) |
|---|---|---|---|
| Una consulta | 0.18 s | 0.2 s | 0.1 s |
| Relojes, consumo y marcha | cada 0.7 s | 5 veces por segundo | hasta 10 veces por segundo |
| Tarjetas de Motor | cada 3.7 s | 5 veces por segundo | hasta 10 veces por segundo |
| Lista Todos (12 datos, dos grupos) | cada 6 a 7 s | cada 0.4 s | cada 0.2 s |

**Mientras tanto, para no cerrar la puerta:** lo propio de la D-Max va en un solo lugar, como datos (el perfil del vehículo), y no
repartido en las pantallas. Así, universalizar será agregar perfiles y no reescribir.

### G7. ✅ Logo nuevo de la app

Pedido del usuario (2026-12-25). Eligió entre seis propuestas: el contorno del conector OBD en naranja con un pulso blanco adentro, sobre negro. Está en la app
Android desde la 0.9.0; la de Windows todavía no tiene ícono propio.

- Dibujo propio, sin marcas de Isuzu ni parecido con otras apps. Son `appicon.svg`, `appiconfg.svg`, `splash.svg` e `ic_reading.xml`; el mismo
  sirve para la app de Windows.
- La app de pruebas lleva un mapache (2026-12-26, pedido del usuario): el mismo conector con orejas y antifaz, y el pulso como nariz y bigotes. Son
  `appiconfgdev.svg` y `splashdev.svg`.
- Talla S.

---

## 11. Lo que no vamos a replicar

| Función | Motivo |
|---|---|
| Anuncios, compras dentro de la app, cuentas de usuario | No aplica a una herramienta libre |
| Bases de datos de otras apps (perfiles, codificaciones, descripciones por marca) | Derechos del autor. Se construyen las nuestras (B7, C6) |
| CarPlay | Solo existe en iPhone. **Android Auto sí está**: hito M6 de [`ANDROID.md`](ANDROID.md) §10.1 |

---

## 12. Orden sugerido y estimaciones

Orden pensado para dar valor pronto. Desde el 2026-12-24 va primero la **D-Max** y después el Ciaz; antes de la v0.2 van los
hitos M2, M5 y M6 de la app Android.

**Pendiente para la D-Max, según lo que muestre su primer registro** (cada punto con vectores y en ambos lenguajes):

- **Escala del turbo.** La D-Max da 33 en `0B` cuando la presión real es de unos 85 kPa, y no soporta `4F`, que es donde la
  norma indica otra escala. La hipótesis es ×2.56 (ver [`compatibility.md`](compatibility.md)). Falta un registro con carga,
  con un acompañante. Si se confirma, la corrección va en un perfil de vehículo (C6), no en la fórmula general.
- PIDs de diésel sin definición: la D-Max no soporta ninguno. Todos los que soporta tienen nombre desde el M5.

**Android Auto, viajes y después el historial de la D-Max** (decisiones del 2026-12-24 y 2026-12-25). M2 y M5 ya están. Sigue:

1. ✅ **M6:** relojes propios en Android Auto, con tarjetas que se eligen en el teléfono (C2). Funcionando en el radio de la D-Max desde el
   2026-12-25. Dejó hechos el servicio en primer plano y la lectura única compartida que también necesita D6.
2. **Viajes** (M7, con un recorrido real de la D-Max): D1 mínimo en Android con D6, D3 (cada viaje se guarda solo, con lista y totales) y la gráfica de consumo (C1). También la
   información del vehículo (B3) y el nivel de combustible estimado con su autonomía (C3).
3. **Mapa y eventos** (M8, con un recorrido real de la D-Max): D2, con frenazos y acelerones, y la comparación del velocímetro con el GPS.
4. ✅ **Segunda vuelta de Android Auto** (C2): tema claro u oscuro, pestañas, gasto del viaje y marcha recomendada (C3). Con ella, el logo nuevo (G7).
   En la 0.10.0, además: historial de llenados y medidor de combustible (C3), y más datos en cada viaje para D7. ✅ La foto de la factura (C3). ✅ En la 0.13.0, el informe (B6) y el mantenimiento (D9).
5. **D7** (historial de la camioneta) y **D8** (estadísticas del conductor) al final, con datos ya acumulados.

| Versión | Contenido | Talla total | Por qué en este orden |
|---|---|---|---|
| **v0.2** | G1 (CI), **A5 (capturas)**, A3 (huella), A6 + G3 (memoria y ajustes), B8 (VIN) | ~1.5 semanas | Base para todo lo demás. Diagnostica el Ciaz con datos reales |
| **v0.3** | A1 (multi-PID), A2 (timing), **B1 + B2 (todos los módulos)**, B9, B3 (info de ECU) | ~3 semanas | Lo que más valor agrega al diagnóstico |
| **v0.4** | C5 (escáner de PIDs), C4 (PIDs personalizados), C3 (calculados), C1 (gráficas), B5, B6 (reporte) | ~3 semanas | Convierte lo descubierto en datos útiles |
| **v0.5** | D1 (grabador), D6 (segundo plano), D3 (viajes), D7 (historial y estadística), D2 (GPS), D5 (garaje), C2 (tableros) | por estimar con D6 y D7 (antes ~3–4 semanas) | Uso diario |
| **v0.6** | E4 (MQTT en la PC), E7 (pantalla), E3 solo con adaptador WiFi; **E2 (ESP32) si la prueba BLE del R4 no convence** | ~2–3 semanas | Arduino más útil en el auto, sin cableado al bus CAN |
| **v0.7** | B4 (modo 06), B7 (descripciones), C6 (perfiles), C7 (unidades e idioma), A4 (STN), G2, G4 | ~3 semanas | Profundidad y distribución |
| **v1.0+** | F1–F5 caso por caso | — | Solo con vehículo de prueba y documentación |

### Decisiones tomadas (2026-12-02)

| # | Decisión | Efecto en el roadmap |
|---|---|---|
| 1 | **Se permiten dependencias.** | C1 usa **ScottPlot** (MIT), D1 **Microsoft.Data.Sqlite** (MIT) y E4 **MQTTnet** (MIT). Cada paquete nuevo se anota en `pc/README.md` con versión y licencia, y su descarga se confirma al agregarlo. |
| 2 | **Sin CAN directo (E1)**, por seguridad del cableado en la cabina. **E2 (ESP32) queda en espera** hasta probar el UNO R4 WiFi con un adaptador BLE. | E1 pasa a **descartado por ahora**. La ruta del Arduino es **BLE** (y WiFi como alternativa). Si la prueba con BLE falla o resulta poco fiable, se reevalúa E2. |
| 3 | ~~El repo sigue privado.~~ Reemplazada por la 17. | — |
| 4 | **(2026-12-24) Se agrega una app Android con .NET MAUI** que reutiliza `ObdReader.Core`. | Android hereda todo lo que se construya en el núcleo C#: cada función de este roadmap marcada ✅ en la PC aplica también a Android, salvo lo que dependa de hardware de PC. Su v1 está en [`ANDROID.md`](ANDROID.md). `SerialPortTransport` sale del núcleo (no existe en Android). |

**Decisiones del 2026-12-24 (después del M1 de Android):**

| # | Decisión | Efecto en el roadmap |
|---|---|---|
| 5 | **La app Android es de solo lectura con un vehículo real.** Nada que borre, escriba, codifique o active algo. | Candado en el núcleo (spec §2b). En Android no aplican B9 (borrado por módulo), la Fase F ni el modo 04, salvo con el simulador. |
| 6 | **La D-Max va antes que el Ciaz.** | Las pruebas y los arreglos se deciden con el registro de la D-Max. |
| 7 | **BLE y WiFi en pausa en Android** (no hay adaptadores). | M3 y M4 de `ANDROID.md` §10 no se hacen por ahora. |
| 8 | **Se agrega un dashboard en Android Auto.** | M6, después del M5. Ver la decisión 12. |
| 9 | **Historial del vehículo con análisis solo estadístico, sin ML, y grabación en segundo plano.** | Se agregan D6 y D7, después del M6: el dashboard en Android Auto va primero. |
| 10 | **(2026-12-25) La app puede quedar a la medida de la D-Max** (2.5 L diésel, caja manual de 5). Universalizarla es muy a futuro. | Se anota en G6. Lo propio del vehículo va en un solo lugar, como datos. |
| 11 | **(2026-12-25) Acelerar la lectura en vivo queda para después**, como un modo de autocalibración junto con la compatibilidad universal. | A1 y A2 no se adelantan para Android. Diseño y mediciones en G6. |
| 12 | **(2026-12-25) En Android Auto, relojes y tarjetas propios, no plantillas de texto.** El radio de la D-Max solo tiene Android Auto, no es Android por dentro. | El M6 se registra como app de navegación, la única vía para dibujar. No se podrá publicar en la tienda. Primero se intenta sin cuenta de Google Play. |
| 13 | **(2026-12-25) Viajes guardados, gráfica de consumo y mapa con eventos.** | Van después del M6, en ese orden: D1, D3 y D6, luego C1 y luego D2. |
| 14 | **(2026-12-25) Tema, pestañas, gasto del viaje y marcha recomendada en Android Auto, y logo nuevo.** | Van después de las funciones principales (viajes, y mapa con eventos). Diseño en C2, C3 y G7. |
| 15 | **(2026-12-25) Estadísticas de manejo del conductor, a futuro.** | D8, junto con D7, cuando haya viajes acumulados. Se compara consigo mismo y todo se queda en el teléfono. |
| 16 | **(2026-12-25) Tablero con Arduino UNO R4 WiFi y pantalla externa**, con un adaptador ELM327 por WiFi que el usuario piensa comprar. | Se hace en otra sesión, con [`ARDUINO-PANTALLA.md`](ARDUINO-PANTALLA.md). Con ese adaptador también se podría retomar el WiFi en Android (M4). |
| 17 | **(2026-12-25) El repo se publica con licencia GPL-3.0.** | Quien distribuya una versión debe entregar su código con la misma licencia. Las dependencias y los datos deben ser compatibles. El Library Manager (G4) ya se puede, con un repo aparte para la librería. Las descargas pasan a firmarse con una llave propia, no con la de desarrollo. |

**Hito pendiente que define la Fase E:** probar el UNO R4 WiFi con un adaptador ELM327 BLE, cargando primero
`SelfTest` y luego `ProtocolScan` o `ReadCodes` con `OBD_TRANSPORT 1`. Se registra el resultado en
`docs/compatibility.md` (G5).

---

## 13. Apéndice: referencias técnicas

| Tema | Referencia pública |
|---|---|
| Servicios OBD (01–0A), PIDs, modo 06, IUPR | SAE J1979 / ISO 15031-5 |
| Formato de DTC, FTB | SAE J2012 / ISO 15031-6 |
| CAN para diagnóstico, direcciones 7DF/7E0–7EF | ISO 15765-4 |
| ISO-TP (segmentación) | ISO 15765-2 |
| UDS (servicios 10, 14, 19, 22, 27, 2E, 2F, 31, 3E) | ISO 14229-1 |
| KWP2000 (servicios 10, 14, 18, 1A, 21, 3B) | ISO 14230-3 |
| K-line física e inicialización | ISO 9141-2, ISO 14230-2 |
| Comandos AT del ELM327 | Hoja de datos ELM327 (Elm Electronics) |
| Comandos ST | Manual de referencia de STN1110/STN2120 (OBD Solutions) |
| VIN y WMI | ISO 3779, ISO 3780; 49 CFR 565 (EE. UU.) |

**Nombres de NRC frecuentes** (UDS `7F <svc> <NRC>`):

| NRC | Significado |
|---|---|
| `10` | rechazo general |
| `11` | servicio no soportado |
| `12` | subfunción no soportada |
| `13` | longitud incorrecta |
| `22` | condiciones no correctas |
| `31` | fuera de rango |
| `33` | acceso de seguridad denegado |
| `35` | clave inválida |
| `78` | respuesta pendiente |
| `7E` | subfunción no soportada en la sesión |
| `7F` | servicio no soportado en la sesión |
