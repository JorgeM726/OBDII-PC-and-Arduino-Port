# ObdReader – especificación compartida

Este documento es el **contrato** que cumplen las dos implementaciones:

| Implementación | Carpeta | Lenguaje |
|---|---|---|
| PC (Windows) | `pc/` | C# / .NET 10 |
| Arduino UNO R4 WiFi | `arduino/ObdReader/` | C++ (librería Arduino) |

Una función se considera terminada solo cuando:

1. está descrita aquí,
2. tiene vectores en `spec/test-vectors/`,
3. pasa esos vectores en **ambas** suites de pruebas (`pc/tests` y `arduino/ObdReader/tests/host`).

Las tablas de `spec/*.csv` son la fuente de verdad. `spec/generate.ps1` las convierte en código C# y C++.
No se editan a mano los archivos `*.g.cs` ni `SpecTables.h`.

---

## 1. Transporte

Un transporte es solo un canal de bytes. Cada plataforma tiene los suyos:

| Transporte | PC | Arduino UNO R4 WiFi |
|---|---|---|
| Bluetooth clásico (SPP) | ✅ puerto COM | ❌ el ESP32-S3 no tiene BT clásico |
| Bluetooth LE (GATT) | ✅ WinRT | ✅ ArduinoBLE |
| WiFi (TCP 192.168.0.10:35000) | ✅ | ✅ WiFiS3 |
| UART / USB-serial | ✅ puerto COM | ✅ cualquier `Stream` (p. ej. `Serial1`) |
| Simulador | ✅ | ✅ |

**BLE.** Perfiles conocidos (servicio / notify / write):

| Perfil | Servicio | Notify (entrada) | Write (salida) |
|---|---|---|---|
| Genérico FFF0 (Vgate, Veepeak, Viecar…) | `FFF0` | `FFF1` | `FFF2` |
| Genérico FFE0 (módulos HM-10) | `FFE0` | `FFE1` | `FFE1` |
| Genérico 18F0 (algunos OBDLink / vLinker) | `18F0` | `2AF0` | `2AF1` |

Si ningún perfil coincide, se prueba cada par (característica con notify, característica con write)
de cada servicio: se escribe `ATZ\r`, se espera 1 s y se acepta el par si la respuesta contiene
`ELM` (sin distinguir mayúsculas) o `>`. Al reiniciarse, un ELM327 contesta su nombre y el prompt (hoja de datos, `AT Z`); el segundo de espera es el que
usa también [python-OBD](https://github.com/brendan-w/python-OBD/blob/master/obd/elm327.py).

**Tamaño de las escrituras.** En todos los transportes van en bloques de **20 bytes** como mucho. Es lo que cabe en un paquete BLE sin negociar otro tamaño
(ATT_MTU de 23 menos 3 de cabecera, Bluetooth Core Specification), y un adaptador con poca memoria no recibe más de una vez. Los comandos de lectura son
más cortos: solo se parte uno largo escrito en la Terminal.

## 2. Diálogo ELM327

- Cada comando es ASCII y termina en `\r`.
- La respuesta termina en el prompt `>`.
- Es **half-duplex**: nunca se envía un comando sin haber leído completa la respuesta anterior.
- **Si la respuesta anterior no terminó** (venció su tiempo o se canceló), el adaptador puede seguir ocupado. Un carácter
  que llega entonces lo interrumpe y se pierde: `0111` llegaría como `111`, que es el servicio 11 (reiniciar la ECU), y
  `0146` como `146`, que es el 14 (borrar códigos). Antes del siguiente comando:
  1. se espera el prompt hasta 1 s;
  2. si no llega, se interrumpe con `ATI` y se espera hasta 5 s. Aunque pierda caracteres, lo que quede no es una petición
     al vehículo. Si tampoco llega, es un timeout y no se envía nada más;
  3. se espera a que el adaptador calle 200 ms, porque puede contestar dos veces (`STOPPED>` y la respuesta);
  4. si hubo que interrumpirlo y el eco ya estaba apagado, se envía `ATRV`. Si vuelve con eco, el adaptador se reinició: el
     saludo de un reinicio y la respuesta a `ATI` son iguales, y solo el eco los distingue.
- **Si una respuesta trae `STOPPED`**, el adaptador atendía otra cosa: también se espera a que calle 200 ms. Un comando de
  configuración que contesta `STOPPED` se repite una vez.
- **Si el adaptador se reinicia solo**, perdió su configuración. Es un error "se reinició", y no se envía ninguna petición
  al vehículo hasta el siguiente `ATZ` (o el `ATD` de §3). Suele pasar al dar marcha. Se nota porque una línea empieza con
  `LV RESET` o con el saludo `ELM327`, o porque reaparece el eco, que ya estaba apagado. El saludo y el eco no cuentan en los
  comandos de configuración, porque hay clones que saludan tarde; ninguno cuenta en la respuesta a `ATZ`, `ATWS` o `ATI`.
- **Antes de cada comando se saca la entrada pendiente.** Si trae uno de esos avisos, es el mismo error y el comando no se
  envía, salvo que sea `ATZ`. Lo demás se descarta.
- **Limpieza de la respuesta** (`clean`):
  1. se eliminan los bytes `\0`;
  2. se separa por `\r` y `\n`, se recortan los espacios de cada línea y se quitan las líneas vacías;
  3. si la primera línea es igual al comando (ignorando espacios y mayúsculas), es eco y se elimina;
  4. se eliminan las líneas que empiezan con `SEARCHING`;
  5. en las líneas `BUS INIT: ...OK`, se quita el prefijo (lo que va hasta `OK`, o hasta el último `...`).
     Si no queda nada, se elimina la línea.

### 2b. Modo de solo lectura (opcional)

Es un candado: con él, ninguna función ni ningún comando escrito a mano puede borrar, escribir ni activar algo en el
vehículo.

- En C# se elige al crear la conexión y no se puede quitar; en Arduino, con `elm().setReadOnly(true)` antes de `begin()`.
  **La app Android lo usa siempre con un adaptador real.** Sin el modo, nada cambia.
- Cada comando se revisa **antes** de escribirlo en el transporte. Si no está permitido, no se envía nada, se anota en
  el registro y es un error "solo lectura". La conexión sigue sirviendo.
- Es una lista de lo **permitido**: lo que no está en ella se rechaza, aunque sea inofensivo.

Revisión de un comando:

1. Mide hasta 32 caracteres y solo tiene letras, dígitos, espacios o `@`. Así un `\r` en medio no puede meter un segundo
   comando. Los espacios se quitan y se pasa a mayúsculas.
2. Si empieza con `AT`, debe ser una consulta: `ATI`, `AT@1`, `ATDP`, `ATDPN`, `ATRV`, `ATKW`, `ATCS`, `ATIGN` o `ATPPS`.
3. Si no, debe ser hexadecimal, en pares de dígitos, con un servicio de lectura de SAE J1979 y su cantidad exacta de bytes:

   | Servicio | `01` | `02` | `03`, `07`, `0A` | `05` | `06`, `09` |
   |---|---|---|---|---|---|
   | Bytes después | 1 a 6 | 2 | 0 | 1 o 2 | 1 |

**El núcleo, por su cuenta**, puede enviar además la configuración del adaptador: `ATZ`, `ATD`, `ATPC`, `ATE0`, `ATL0`, `ATS1`,
`ATH1`, `ATAT1`, `ATCAF1`, `ATSP0`–`ATSP9`, los comandos de `spec/protocol-variants.csv` con sus valores exactos y, para
esperar una respuesta lenta (§4), `ATAT0`, `ATSTFF` y `ATST32`. Escritos a mano se rechazan: sueltos serían peligrosos. Por ejemplo, una cabecera de K-line usada en CAN saldría con un
identificador que no es de diagnóstico.

Quedan fuera, entre otros: `04` (borrar códigos), `08` (activar sistemas), todos los servicios UDS y KWP2000, `ATCAF0`
(sin formato automático, `0104` saldría al bus como la petición `04`), los parámetros que se graban en el adaptador
(`ATPP`) y los comandos `ST` y `VT`.

`read_only.txt` fija los casos. Para permitir algo más, primero se agrega ahí.

## 3. Inicialización

1. `ATZ` (timeout 5 s) y luego una pausa de 300 ms. Debe contestar algo que no sea `?` ni `STOPPED`: si otra app dejó el
   adaptador ocupado, el primer `ATZ` solo lo interrumpe, y se repite una vez. Si aun así no se confirma, o si vence (hay
   clones que no devuelven el prompt), se envía `ATD`, que debe contestar `OK` o el saludo `ELM327`. Si no, es un error: no se
   sabe qué configuración tiene, y no se consulta al vehículo.
2. `ATE0` dos veces.
3. `ATI`: versión del adaptador.
4. `ATL0`, `ATS1`, `ATH1`, `ATAT1`, `ATCAF1`. Se registra cualquier comando que responda `?`.
   `ATCAF1` va siempre: otra app pudo dejar `ATCAF0` grabado en el adaptador, y entonces `0104` saldría como la petición `04`.
5. Detección de protocolo:
   - Si se pidió un protocolo N ≠ 0: `ATSPN` + sonda. Si no responde, es un error.
   - Si es automático: `ATSP0` + sonda (timeout 20 s). Si responde, se lee `ATDPN` y se repite la sonda, ya con el protocolo
     elegido.
     Si falla, se prueban uno por uno en este orden: **6, 8, 7, 9, 5, 4, 3, 2, 1**.
   - **Sonda**: enviar `0100`. Es válida si alguna línea, sin espacios, contiene `4100`.
     Timeout: 15 s para los protocolos 3–5 y 8 s para los demás.
6. `ATDP`: descripción del protocolo.

`ATDPN`: se toma el último carácter hexadecimal (`A6` → 6). `A` o `A0` → 0.

### 3b. Búsqueda profunda (opcional)

Es para vehículos que no responden con los 9 protocolos estándar. Típicos:

- ECU que ignoran la petición CAN funcional `7DF` y solo responden si se les habla directamente (`7E0`).
- ECU de K-line (ISO 9141 / KWP2000) que necesitan otra velocidad, otra dirección de despertar o cabecera física
  (frecuente en Suzuki, Daewoo y otros vehículos para Latinoamérica, India y Rusia).

Comportamiento:

- Solo se activa si se pide (`deepSearch`), y se ejecuta **después** de que falla la búsqueda estándar.
- Recorre `spec/protocol-variants.csv` **en orden**.
- Para cada variante:
  1. Restablece el adaptador: `ATPC` (ignorar `?`), `ATD`, `ATE0`, `ATL0`, `ATS1`, `ATH1`, `ATAT1`, `ATCAF1`.
  2. Envía `ATSP<base>` y luego los comandos de la variante, en orden.
     Si alguno responde `?` (también el `ATD` del paso 1), el adaptador no lo soporta: se registra como no soportado y se pasa a la siguiente variante.
  3. Envía la sonda `0100` (15 s para las bases 3–5 y 8 s para las demás). Si responde, se conserva esa
     configuración, la variante queda como **activa** y el protocolo es `base`.
- Si ninguna responde, es un error "sin protocolo".
- También se puede **forzar** una variante por su `id`. En ese caso se hace solo el paso de esa variante, sin buscar.

`variant_sequence.txt` fija la secuencia `ATSP<base>` + comandos de cada variante.

Familias: 1–2 = J1850 · 3–5 = ISO/KWP · 6, 8 = CAN 11 bits · 7, 9 = CAN 29 bits.

## 4. Interpretación de las líneas (ATH1, ATS1)

- Solo se procesan las líneas formadas por dígitos hexadecimales y espacios.
- **CAN 11 bits**: el primer token es la cabecera, de 3 caracteres (p. ej. `7E8`). Sin espacios: los primeros 3 caracteres.
- **CAN 29 bits**: los primeros 4 bytes forman la cabecera. La ECU es la cabecera completa (`18DAF110`).
- **J1850 / ISO / KWP**: los primeros 3 bytes son la cabecera y el último byte es el checksum.
  La ECU es el tercer byte de la cabecera.
- **ISO-TP (CAN)**, según el nibble alto del primer byte de datos:
  - `0` (trama única): la longitud es el nibble bajo.
  - `1` (primera trama): la longitud total es de 12 bits.
  - `2` (trama consecutiva): se agrega a lo acumulado de esa ECU.
  - `3` (control de flujo): se ignora.
- **Respaldo**: si en CAN 11 bits una línea no tiene cabecera (todos los tokens son de 2 caracteres),
  se toma como mensaje con ECU vacía.
- **La ECU pide esperar**: `7F xx 78` (preparando la respuesta) o `7F xx 21` (ocupada). Un ELM327 genuino sigue esperando,
  pero hay clones que dan la respuesta por terminada, y la ECU no contesta nada más hasta enviar la verdadera. Entonces:
  `ATAT0`, `ATSTFF` (la espera más larga, cerca de 1 s) y se repite la petición, hasta 5 veces, mientras no llegue nada o siga
  pidiendo esperar. Al final, `ATST32` y `ATAT1`. Visto en una Isuzu D-Max 2015 con `0902`.
- Respuestas especiales:
  - `NO DATA` → lista vacía.
  - `?` → error "comando no reconocido".
  - `STOPPED` → se reintenta una vez.
  - `UNABLE TO CONNECT`, `CAN ERROR`, `BUS ERROR`, `BUS BUSY`, `FB ERROR`, `DATA ERROR`, `BUFFER FULL`, `ERR…` al principio de una línea, o `<DATA ERROR` o `<RX ERROR` en cualquier parte → error de bus.

## 5. Servicios

| Servicio | Petición | Extracción |
|---|---|---|
| PIDs soportados | `0100`, `0120`, … mientras el bit del siguiente rango esté activo | 32 bits por rango; bit i → PID base + i + 1 |
| Dato en vivo | `01PP` | ver `spec/pids.csv` y la sección 6 |
| Códigos confirmados / pendientes / permanentes | `03` / `07` / `0A` (timeout 5 s) | sección 7 |
| Borrar códigos | `04` (timeout 10 s) | éxito si alguna ECU responde `44`. Bloqueado en modo de solo lectura (§2b) |
| VIN | `0902` (timeout 5 s) | sección 8 |
| Monitores | `0101` | sección 9. Si responden varias ECU, gana la de la MIL encendida y, después, la de más códigos |
| Freeze frame | `020200` → código; `02PP00` → valores | igual que el modo 01, con los datos desde el byte 3 |
| Batería | `ATRV` | texto tal cual |

El modo `0A` puede fallar en vehículos anteriores a ~2010. En ese caso se ignora.

## 6. PIDs

Las fórmulas usan A, B, C, D = bytes de datos tras `41 PP`. Nombres, unidades y decimales: `spec/pids.csv`.
Si faltan bytes, el resultado es "sin valor" (nunca un error).
El PID `02` es el código que guardó el freeze frame: se decodifica como en §7, y `00 00` es "Ninguno".

## 7. Códigos de falla (DTC)

- Decodificación de 2 bytes `A B`:
  - letra = `PCBU`[A >> 6]
  - dígito 1 = (A >> 4) & 3
  - dígito 2 = A & 0xF (hex)
  - dígitos 3–4 = B (hex)
- En una respuesta, se toman los mensajes cuyo primer byte es servicio + 0x40, agrupados por ECU:
  - CAN (o ECU vacía): se salta `4X` y el byte de cantidad (2 bytes).
  - J1850 / KWP: se salta solo `4X` (1 byte). Cada línea aporta sus pares.
- Se omiten los pares `00 00` y se eliminan los duplicados (código + ECU).
- Descripción: `spec/dtc-descriptions.csv`. Si el código no está ahí, se arma su categoría
  (ver `DtcDescriptions.Category` / `dtcCategory`).

## 8. VIN

- Se toman los mensajes `49 02`, agrupados por ECU:
  - CAN: datos desde el byte 3.
  - J1850 / KWP: se ordenan las líneas por el byte 2 y se toman los datos desde el byte 3.
- Se filtran los caracteres imprimibles (0x20–0x7E) y se recorta.
  Si quedan 17 o más, se toman los últimos 17. Si quedan menos, se entregan esos: hay ECU con el VIN mal grabado (p. ej. con
  un `FF`), y la interfaz debe avisar que está incompleto.

## 9. Monitores (PID 01)

- Byte A: bit 7 = MIL; bits 0–6 = cantidad de códigos.
- Byte B:
  - bit 3 = encendido por compresión (diésel);
  - bits 0–2 = misfire, combustible, componentes (disponible);
  - bits 4–6 = esos mismos tres, incompleto.
- Bytes C (disponible) y D (incompleto):
  - **Chispa**: catalizador, catalizador calentado, EVAP, aire secundario, refrigerante del A/C,
    sensor O2, calentador O2, EGR/VVT.
  - **Compresión**: NMHC, NOx/SCR, —, presión de turbo, —, sensor de gases de escape, DPF, EGR/VVT.
- Los nombres exactos deben coincidir con los vectores `monitor.txt`.

## 10. Valores calculados

Lo que el vehículo no reporta y se estima a partir de lo que sí. La interfaz debe decir que es una estimación.

### 10.1 Consumo de un diésel

`L/h = C × RPM × 60 × cilindros / 2 × carga / 100 × Q × s(RPM) / 1 000 000`

- `carga`: PID `04`, en %. Más de 100 cuenta como 100. Con carga o RPM en 0, el consumo es 0 (en bajada, sin acelerar, no inyecta).
- `Q`: combustible por inyección a plena carga, en mm³. Es un dato del motor.
- `s(RPM)`: cuánto de ese máximo puede inyectar a cada RPM. Entre puntos, línea recta; fuera de ellos, el valor del extremo.

  | RPM | 700 | 1000 | 1400 | 1800 | 2800 | 3600 |
  |---|---|---|---|---|---|---|
  | s | 0.50 | 0.65 | 0.90 | 1.00 | 1.00 | 0.95 |

- `C`: calibración, 1 al empezar. Después sale de los llenados del tanque (§10.5).

No sirve para gasolina: ahí la carga se define con el aire, no con el combustible.

### 10.2 Rendimiento

- `km/galón = velocidad ÷ (L/h ÷ 3.785411784)`, con tope de 200. Con consumo 0, 200.
- A menos de 5 km/h no aplica: la interfaz muestra galones por hora.

### 10.3 Viaje

Se suma entre cada lectura y la anterior, con el promedio de las dos (km = velocidad × tiempo, L = consumo × tiempo).

- No se suma si pasaron más de 5 s sin lecturas, si el tiempo no avanzó o si en la lectura anterior el motor estaba apagado (RPM 0).
- Tiempo del viaje: con el motor encendido. En ralentí: las dos lecturas con velocidad 0.
- Velocidad promedio: km ÷ tiempo del viaje, con el ralentí incluido.
- Rendimiento promedio: todos los km ÷ todo el combustible, nunca el promedio de los instantáneos. Con menos de 0.02 L no aplica.

### 10.4 Marcha y salida de la caja (caja manual)

Datos de la caja: la relación de cada marcha (la directa es 1) y entre qué valores es creíble `D`, las RPM por km/h en la marcha directa.
Ese rango debe ser más angosto que el salto entre dos marchas seguidas.

- **Marcha:** la que menos se aparta de `RPM ÷ velocidad = D × relación`, si se aparta 10 % o menos. Se da por buena cuando dos lecturas
  seguidas coinciden. No se sabe (0, la interfaz muestra "—") a menos de 15 km/h o de 900 RPM, ni mientras no se conozca `D`.
- **Aprender `D`:** con 40 km/h o más y 900 RPM o más, `RPM ÷ velocidad ÷ relación` da un valor creíble solo para la marcha puesta. Cuando
  ese valor se repite con 3 % de diferencia en 5 lecturas o más, durante 4 s o más, su promedio es `D`. Si ya se conocía, se corrige un
  quinto de la diferencia.
- **Salida de la caja:** `D × velocidad`, en RPM.
- Más de 5 s sin lecturas, o un tiempo que retrocede, empieza de nuevo sin olvidar `D`. Una lectura con la misma hora que la anterior se
  ignora.

No distingue la reversa de la 1ª, ni la caja reductora (4L). Rodar en neutral o con el embrague pisado puede imitar una marcha.

### 10.5 Llenados: calibración y nivel del tanque

El vehículo no reporta cuánto gasta ni cuánto queda. Las dos cosas salen del historial de llenados, en orden de kilometraje. De cada uno: los km del tablero, los
litros (pueden no saberse), si quedó **lleno** o fue **parcial**, y lo que se llevaba medido en total en ese momento (km, y litros sin calibrar).

**Un tanque** va de un lleno al siguiente: `km` del tablero y `L` = todo lo cargado después del primero, incluidos los parciales. Solo vale si se saben todos los
litros y rinde de 4 a 20 km por litro. Fuera de eso, casi siempre faltó anotar un llenado.

- **Rendimiento en la bomba:** Σ km ÷ Σ L de todos los tanques que valen. No depende de lo que se haya medido.
- **Calibración** (`C` de §10.1): de cada tanque, `cobertura = km medidos ÷ km del tablero`. Sirve si va de 0.25 a 1.1 y `L × mín(1, cobertura)`, lo cargado que se gastó
  leyendo, es de 0.6 a 1.6 veces lo estimado con la calibración inicial. `C = Σ de eso ÷ Σ litros medidos sin calibrar`. Sin ninguno, la inicial (1, o la del
  motor elegido).

- **Margen** (`e`): mientras más tanques, menor, si coinciden entre sí. Con `n` tanques que sirvieron, `e = √((2 × 0.15² + Σ rᵢ²) ÷ (n + 1))`, donde `rᵢ` es cuánto se
  aparta cada uno: lo cargado que se gastó leyendo ÷ (lo estimado × `C`) − 1. Entre 0.05 y 0.30. Con uno, 0.15; con cuatro iguales, 0.095. Sin ninguno, 0.30.

Un parcial no calibra por sí solo, porque no se sabe cuánto había: cuenta al llegar el siguiente lleno.

**Lo que queda** se descuenta desde el último lleno. Sin ningún lleno no se sabe. Siempre es un rango, con el margen `e`.

- `gastado` entre dos llenados, o desde el último hasta ahora: litros medidos × `C`, más lo que se manejó sin leer (km del tablero que faltan ÷ rendimiento).
- Se llevan dos cuentas, con `gastado × (1 + e)` y con `gastado × (1 − e)`. En cada parcial se le restan los litros cargados, sin bajar de 0: el tanque no pasa de lleno.
- `quedan = capacidad − cada cuenta`, sin bajar de 0.
- Corregir con el tablero es lo mismo que un parcial de 0 litros: solo dice el kilometraje.
- `rendimiento = (km medidos con este tanque + 200) ÷ (litros medidos × C + 200 ÷ conocido)`. `conocido`: el de la bomba; si no hay, todo lo medido hasta ahora, desde
  20 km. Los 200 km de peso evitan que una bajada larga duplique la autonomía.
- `autonomía = (quedan − reserva) × rendimiento ÷ (1 ± e)`, sin bajar de 0: si gasta más de lo estimado, también rinde menos. Reserva: el 10 % de la capacidad. Sin
  rendimiento conocido es 0, y la interfaz dice que todavía no se sabe.
- La interfaz dice que es una estimación y que no reemplaza la aguja ni la luz de reserva. Si el tablero muestra más de 3000 km desde el último llenado, falta anotar alguno: no
  dice cuánto queda.

### 10.6 Frenazos y acelerones

Salen de cómo cambia la velocidad que reporta el vehículo (PID `0D`), que viene en km/h enteros.

- `aceleración = cambio de velocidad ÷ 3.6 ÷ tiempo`, entre la lectura actual y la más nueva que tenga 1 s o más. En menos tiempo, el redondeo
  parecería un tirón.
- **Frenazo:** −3.0 m/s² o menos. **Acelerón:** 2.0 m/s² o más. Empieza en la lectura con la que se comparó y sigue mientras no baje de la mitad del
  límite. Se guarda el pico y la velocidad antes y después.
- Más de 2 s sin lecturas lo termina y empieza de nuevo: no se sabe qué pasó en medio. Una lectura a menos de 0.1 s de la anterior se ignora.

Los límites quedan por encima de un recorrido normal medido en la D-Max (2.8 al frenar y 1.9 al acelerar) y pueden cambiar con más viajes.

### 10.7 Velocidad del vehículo contra el GPS

Para saber cuánto se aparta la velocidad que reporta el vehículo, si hay un GPS.

- Solo se compara a 40 km/h o más y cuando la del vehículo lleva 3 s sin moverse más de 2 km/h: el GPS llega con retraso. Más de 2 s sin lecturas
  empieza de nuevo.
- Se descarta si el GPS da menos de 0.8 o más de 1.2 veces la del vehículo (túneles, rebotes).
- `razón = Σ GPS ÷ Σ vehículo`. Con menos de 60 comparaciones no se dice nada.

### 10.8 Marcha recomendada

Cuándo conviene cambiar, en un diésel de caja manual, para gastar menos. Usa la marcha de §10.4. Es un consejo: no sabe si viene una cuesta, un rebase o si se
remolca. La interfaz no usa rojo ni sonido.

- **Subir:** en la siguiente quedarían 1250 RPM o más, con 70 % de carga o menos. `RPM después = RPM × relación siguiente ÷ relación actual`;
  `carga después = carga × RPM × s(RPM) ÷ (RPM después × s(RPM después))`, con la `s` de §10.1.
- **No subir** con menos de 10 % de carga: va frenando con el motor. Con menos de 60 °C de refrigerante se piden 250 RPM más; si no se sabe la temperatura, cuenta como
  caliente.
- **Bajar:** menos de 1350 RPM con 80 % de carga o más: va ahogado. No aplica en 1ª.
- Sale cuando la condición lleva 2 s seguidos, y dura al menos 2 s. Se quita en el acto al cambiar de marcha o si deja de reconocerse. Más de 5 s sin lecturas, o un
  tiempo que retrocede, empieza de nuevo.

Ajustada con dos recorridos reales de la D-Max (34.9 km, 65 min): 10 avisos de subir y 1 de bajar, este en una subida en 5ª a 59 km/h con 83 % de carga. Con los
umbrales de antes, 32 avisos, casi todos con carga 0 en bajadas.

### 10.9 Mantenimiento

Cuánto falta para una revisión que toca cada tantos kilómetros o cada tanto tiempo, lo que ocurra primero. No se le pregunta nada al vehículo.

- **Kilometraje de ahora:** lo último que se leyó en el tablero (un llenado, una corrección) más los km medidos desde entonces. Es lo mínimo: lo que se manejó sin leer
  aparece al volver a mirar el tablero.
- `progreso = máx(km desde la última vez ÷ cada cuántos km, días ÷ cada cuántos días)`, sin bajar de 0. Lo que no se sabe, o no aplica, no cuenta. Si no hay con qué contar, no se
  dice nada: una revisión sin registro no está vencida.
- **Toca:** faltan 0 km o menos, o 0 días o menos. **Pronto:** faltan 1000 km o 30 días, sin pasar del último 20 % del intervalo.

Los intervalos salen del manual de cada vehículo y se guardan como datos, aparte de este cálculo.
