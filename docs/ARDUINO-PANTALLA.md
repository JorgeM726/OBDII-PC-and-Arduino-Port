# Tablero con Arduino y pantalla: guía para empezar

> **Para quién es:** la sesión de Claude Code que haga este proyecto, y el usuario antes de comprar.
> **Estado (2026-12-25):** están las bases (librería, lectura y un ejemplo listo para conectar una pantalla). Falta la pantalla, el adaptador y el diseño.
> Reglas del repo: [`AGENTS.md`](../AGENTS.md). Contrato: [`spec/PROTOCOL.md`](../spec/PROTOCOL.md). En el roadmap es la función E7.

## 1. Qué se quiere

Un tablero pequeño y fijo en la cabina de la Isuzu D-Max 2015, sin teléfono: RPM, velocidad, consumo, marcha, temperatura y voltaje, en una pantalla externa
manejada por un **Arduino UNO R4 WiFi**. Solo lee: nunca borra códigos ni cambia nada en el auto.

## 2. Decisiones

| | Decisión | Por qué |
|---|---|---|
| ✅ | **Placa: Arduino UNO R4 WiFi** | La librería ya la soporta y se compila en cada `verify.ps1` |
| ✅ | **Adaptador: ELM327 por WiFi.** El usuario piensa comprar el [Steren SCAN-030](https://www.steren.com.gt/escaner-automotriz-obd2-wi-fi-para-android-ios-y-windows.html) | El adaptador actual es Bluetooth clásico y el R4 no lo tiene. La librería ya trae `ObdWifiTransport` |
| ✅ | **Sin cablear el Arduino al bus CAN** | Decisión 2 del roadmap: todo pasa por el adaptador |
| ✅ | **Solo lectura**, con `client.elm().setReadOnly(true)` | Spec §2b. Con el tablero no hay razón para borrar códigos |
| ❓ | **Qué pantalla** | El usuario todavía no tiene. Recomendación en la sección 4 |
| ❓ | **Qué se ve y en cuántas páginas** | Se decide con el usuario, con un boceto, antes de programar el dibujo (hito P3) |

## 3. El adaptador

**Lo que dice la página de Steren** (leída el 2026-12-25): WiFi de 2.4 GHz, ELM327, los nueve protocolos OBD-II (la D-Max usa CAN 11 bits a 500k, que está en la lista), autos de
2006 en adelante, 12 V, Q150. El R4 usa la misma banda.

**Lo que hay que aclarar antes de comprarlo:**

- La misma página dice "Wi-Fi" en el título y "vincula por Bluetooth" en un punto. **Confirmar en la tienda que es WiFi.** Ese día aparecía como no disponible.
- No dice el nombre de la red, la clave, la dirección ni el puerto. Lo común en estos adaptadores es una red abierta `WiFi_OBDII` y `192.168.0.10:35000`, que es lo que
  trae la librería, pero hay que comprobarlo.
- **La app Android todavía no usa adaptadores WiFi** (hito M4, en pausa). El adaptador Bluetooth sigue siendo el del teléfono: no conviene deshacerse de él.
- En el puerto OBD solo cabe uno a la vez, y estos adaptadores suelen atender una sola conexión: el teléfono y el Arduino no lo comparten.

**Al recibirlo, antes de usar el Arduino:** conectarlo al auto con la llave en ON, unir la PC a su red, ver la puerta de enlace con `ipconfig` y probar con la app de Windows
(Conexión → WiFi). Anotar red, dirección, puerto y lo que contesta `ATI` en [`compatibility.md`](compatibility.md).

## 4. La pantalla

| Opción | A favor | En contra |
|---|---|---|
| **TFT ILI9341 de 2.8", 320 × 240, SPI, sin táctil** (recomendada) | A color y con tamaño para dos relojes. Muy común, con librerías libres | Trabaja a 3.3 V y los pines del R4 a **5 V**: necesita un conversor de niveles |
| OLED SSD1306 o SH1106 de 0.96" a 1.3", I2C | Cuatro cables, barata, ideal para empezar | Muy pequeña para leerla manejando. Un solo color |
| Nextion, por puerto serie | Dibuja sola: casi no usa memoria del Arduino | Se diseña en un programa propio y cerrado, solo para Windows |
| Shield TFT de Adafruit con ILI9341 | Se monta encima, sin cables | Su guía habla del UNO R3 y no menciona el R4: confirmar antes de comprar |

- **Sin táctil a propósito.** En el foro de Arduino hay un caso de ILI9341 con táctil que [falla en el R4 WiFi y funciona en el
  R3](https://forum.arduino.cc/t/arduino-uno-wifi-r4-hardware-spi-issue-ili9341-tft-xpt2046-touch-works-on-standard-arduino-uno/1385753). Para cambiar de página basta un botón, que
  además se encuentra sin mirar.
- **Conversor de niveles:** uno unidireccional rápido, como el 74HC4050 alimentado a 3.3 V. Los de transistores para I2C se quedan cortos en SPI.
- **Empezar a 8 MHz** con cables cortos, y subir solo si se ve estable.
- Que la luz de fondo se pueda regular (pin `LED` o `BL` aparte): de noche, al máximo, deslumbra.

**Conexión propuesta** (por confirmar con la pantalla en la mano; todo pasa por el conversor menos la alimentación):

| Pantalla | UNO R4 | Nota |
|---|---|---|
| SCK / MOSI | D13 / D11 | SPI por hardware |
| CS / DC / RST | D10 / D9 / D8 | |
| LED | D6 | PWM, con transistor si pide más corriente de la que da un pin |
| VCC / GND | 3.3 V o 5 V según el módulo / GND | Ver si el módulo trae regulador |
| Botón | D2 a GND | `INPUT_PULLUP` |

**Alimentación en el auto:** por USB-C, con un cargador de encendedor de buena calidad. La placa acepta de 6 a 24 V por VIN, pero la línea de 12 V de un auto trae picos mayores al dar marcha:
no conectarla directo.

## 5. Lo que ya está hecho

- **La librería** [`arduino/ObdReader`](../arduino/ObdReader/README.md): conexión, protocolo, PIDs, códigos, solo lectura, consumo, marcha y viaje. Pasa los mismos casos que la versión C#.
- **El ejemplo [`LiveBoard`](../arduino/ObdReader/examples/LiveBoard/LiveBoard.ino)**: conecta e insiste si no puede, lee por turnos (RPM, velocidad y carga en cada vuelta; lo demás, un dato por
  vuelta), calcula consumo, marcha y viaje, y vuelve a conectar si el adaptador se reinicia o deja de contestar. Entrega todo en `Board` a **`draw()`, la única función que cambia al poner la pantalla**.
  Compila para los tres transportes; su lógica se corrió en la PC con el simulador, también desenchufando el adaptador a media lectura. **No se ha probado en la placa.**

| Medido al compilar `LiveBoard` | Flash | RAM | RAM libre |
|---|---|---|---|
| Con WiFi | 32 % | 30 % | 22.7 KB |
| Con el simulador | 34 % | 31 % | 22.2 KB |

## 6. Lo que condiciona el diseño

- **La pantalla completa no cabe en memoria.** 320 × 240 a 16 bits son 150 KB y la placa tiene 32. Se redibuja **solo lo que cambió**, borrando lo anterior con el color de fondo o con
  un lienzo pequeño para cada número.
- **Llenar toda la pantalla tarda.** Son 1.2 millones de bits: unos 150 ms a 8 MHz. Un número de 100 × 40 píxeles, unos 8 ms.
- **Cada consulta detiene el programa** hasta que contesta. Con el adaptador Bluetooth actual tarda 0.18 s, unos 0.7 s por vuelta; con el de WiFi hay que medirlo (`LiveBoard` lo muestra).
  Para que la aguja no salte, dibujar entre una consulta y otra. Si no alcanza, pedir varios datos por consulta (A1 en el roadmap).
- **WiFi y Bluetooth LE no funcionan a la vez** en el R4.
- **Un dato que falta se ve como una raya**, nunca como el número anterior. Sin conexión, se dice.
- Lo que se mide de verdad en la D-Max (qué PIDs da y con qué escala) está en [`compatibility.md`](compatibility.md). No reporta el nivel de combustible, y la escala del turbo no está
  confirmada: no mostrarlo.

## 7. Cómo organizarlo

```
arduino/ObdReader/
  examples/LiveBoard/     la base, sin pantalla: se queda como está para probar adaptadores
  examples/Dashboard/     nuevo: el tablero, con la librería de la pantalla
  src/obd/                lo que no depende de la pantalla y se puede probar en la PC
```

- **Va al núcleo, con pruebas en `tests/host`:** ángulo de la aguja, qué cambió desde el último cuadro, textos y redondeo. Sin `Arduino.h`, sin `new` y con memoria fija.
- **Va en el ejemplo:** pines, la librería de la pantalla, colores y posiciones.
- **Librerías sugeridas:** Adafruit GFX y Adafruit ILI9341. Antes de descargarlas, decirle al usuario qué son, cuánto pesan y su licencia, y esperar su OK. Van en `C:\Tools\arduino`.
- **Cuidado con `arduino/build.ps1`:** compila todos los ejemplos. Si `Dashboard` pide una librería nueva, `verify.ps1` falla en cualquier equipo que tenga `arduino-cli` y no la librería: instalarla ahí y
  anotarla en el README de la librería, u omitir ese ejemplo cuando no esté. En Linux no afecta: `tools/setup-linux.sh` no instala `arduino-cli`.
- El aspecto puede seguir al de la app: fondo negro `#0B0B0C`, naranja `#FF7A1A`, relojes de 270 grados (`GaugeDrawing.cs`). Es dibujo propio y se puede reutilizar.

## 8. Hitos

| | Qué | Terminado cuando |
|---|---|---|
| **P0** | La placa sola, sin comprar nada: `SelfTest` y `LiveBoard` con el simulador | Los números salen en el Monitor Serie durante 10 minutos sin reiniciarse |
| **P1** | `LiveBoard` en la D-Max con el adaptador WiFi, estacionado | RPM igual al tablero del auto, vuelta medida, y se recupera al dar marcha y al quitar y poner el adaptador |
| **P2** | La pantalla en la mesa, con el simulador: números grandes | Sin parpadeo, y se lee a 70 cm |
| **P3** | El tablero: boceto aprobado por el usuario, relojes, páginas con el botón, avisos | Se ve cada estado: conectando, leyendo, dato que falta, sin conexión |
| **P4** | En la D-Max, todo junto | Un recorrido de 30 minutos con un acompañante, sin cortes. De noche no deslumbra |
| **P5** | Mejoras: caja y soporte, guardar en EEPROM lo aprendido de la marcha, códigos de falla | — |

Falta también que el simulador de C++ tenga una D-Max manejando, como el de C#. Hoy es un auto de gasolina, y por eso en `LiveBoard` la marcha sale como una raya. Conviene hacerlo en P2 para diseñar
con números realistas.

## 9. Para empezar la otra sesión

Abre una sesión nueva en este repo y pega esto:

> Vamos a hacer el tablero con Arduino y pantalla. Lee `docs/ARDUINO-PANTALLA.md` y `AGENTS.md`. Dime en qué hito estamos según lo que ya tengo, pregúntame qué me falta comprar o conectar, y
> empieza por ahí. Antes de cada descarga dime qué es, de dónde viene y cuánto pesa, y espera mi OK. No hagas push sin preguntarme.

## 10. Fuentes

- [Arduino UNO R4 WiFi](https://docs.arduino.cc/hardware/uno-r4-wifi) y su [hoja de datos](https://docs.arduino.cc/resources/datasheets/ABX00087-datasheet.pdf): 5 V en los pines, 32 KB de RAM, 256 KB de flash,
  Bluetooth 5 LE, WiFi de 2.4 GHz, 6 a 24 V por VIN.
- [Steren SCAN-030](https://www.steren.com.gt/escaner-automotriz-obd2-wi-fi-para-android-ios-y-windows.html): datos del adaptador.
- [Guía del shield TFT de Adafruit](https://learn.adafruit.com/adafruit-2-8-tft-touch-shield-v2): librerías y pines, para el UNO R3.
- [Foro de Arduino](https://forum.arduino.cc/t/arduino-uno-wifi-r4-hardware-spi-issue-ili9341-tft-xpt2046-touch-works-on-standard-arduino-uno/1385753): el caso de ILI9341 con táctil en el R4 WiFi. Es un reporte de un usuario, no
  una prueba nuestra.
