# Compatibilidad: vehículos, adaptadores y dispositivos

Resultados reales de pruebas. Lo alimentan las sesiones con hardware (ver `docs/ROADMAP.md` G5), las capturas de
sesión (A5) y las huellas de adaptador (A3).

**Cómo agregar una fila:** prueba en el vehículo, guarda el registro (PC: pestaña Registro → Guardar; Android:
Más → Registro → Compartir; Arduino: Monitor Serie) y anota el resultado.

> El VIN no va aquí completo. Si hace falta, solo el WMI (3 primeros caracteres) y el año.

## Vehículos

| Vehículo | Año | Protocolo / variante | Adaptador | App | Resultado | Notas |
|---|---|---|---|---|---|---|
| Isuzu D-Max | 2015 | **CAN 11 bits 500k** (`ATDPN` = `A6`), automático, en 2.3 s | Clon ELM327 v2.1, Bluetooth clásico | **App Android 0.2.0** | ✅ códigos, monitores, 28 PIDs y datos en vivo, también al dar marcha | 2026-12-24. Solo contesta el motor (`7E8`). Ver abajo |
| Isuzu D-Max | 2015 | — | Mismo clon | Otra app OBD (Android) | ✅ conecta | Falta probarlo con la app de PC |
| Suzuki Ciaz | 2016 | Desconocido (sospecha: K-line) | Mismo clon Bluetooth clásico | Otra app OBD (Android) | ❌ no conecta | Probar la **búsqueda profunda** y la huella del adaptador. El usuario recuerda que solo funcionó con un escáner de gama alta |

### Isuzu D-Max 2015

Modelo TFS86: 4x4, motor diésel 4JK1 de 2.5 L y caja manual de 5 marchas.

Medido el 2026-12-24 con la app Android, solo lectura.

- **PIDs del modo 01:** 01 02 04 05 0B 0C 0D 0E 0F 10 11 1C 1E 1F 21 23 2C 2D 30 31 33 3C 3E 42 49 4A 4C 4D. No tiene `4F` ni `50`.
- **`011C` = 05:** la ECU declara que no pretende cumplir ninguna norma OBD. Aun así contesta los modos 01, 03 y 07; `0A` da `NO DATA`.
- **Modo 09:** pide esperar (`7F 09 78`) y contesta a la segunda repetición, unos 0.6 s después.
- **El VIN está mal grabado en la ECU:** el primer carácter es `FF` (memoria sin escribir), así que llegan 16 de 17. No es un
  fallo de lectura.
- **Monitores:** ninguno (`0101` = `00 00 00 00`), así que tampoco dice que es diésel.
- **Ralentí, motor frío:** 750 rpm, riel 30–34 MPa, aire 15 g/s, 14.2 V. A 1666 rpm en vacío: riel 67 MPa, aire 38 g/s.
- **La presión del múltiple (`0B`) no usa la escala normal.** Da 33 con el motor apagado y en ralentí, cuando la barométrica
  (`33`) es 85 kPa. Hipótesis: es el byte alto de un valor en centésimas de kPa, o sea ×2.56 (33 → 84.5 kPa). Falta confirmarla
  con carga. Mientras tanto, la vista Motor avisa que falta; en Todos se puede marcar "Turbo" para ver el valor sin corregir.
- **Contestan siempre lo mismo** (estacionada, motor apagado y encendido, unas 30 lecturas de cada uno): `11`=FF, `1E`=00, `21`=0000,
  `2C`=00, `2D`=00, `30`=FF, `31`=FFFF, `3C`=0190, `3E`=0190, `4C`=DE, `4D`=0000. Falta comprobarlo en marcha.
  `30` y `31` están en el tope de su contador (255 arranques, 65,535 km). Pueden ser reales, sin borrar códigos en mucho tiempo. No está demostrado: se sabría
  si se borraran con otro escáner.
- **No reporta** el nivel de combustible (`2F`) ni el tiempo desde el último borrado (`4E`).
- El adaptador no se reinició al dar marcha.

**Primer recorrido con el tablero en Android Auto** (2026-12-25, app 0.6.0 instalada con KingInstaller, radio genérico de la camioneta): unos minutos en
ciudad, saliendo con el motor frío.

- 3,704 lecturas, 5.3 por segundo, 167 ms de mediana y 480 ms la más lenta. Sin una sola pérdida en marcha: los únicos `NO DATA` son de quitar la llave.
- La app no se cerró. Android no registró ninguna falla.
- **Marchas:** 30.1 RPM por km/h aprendidas en directa; 2ª, 3ª y 4ª caen donde dice el cálculo (ROADMAP C3).
- Máximos: 55 km/h, 2990 rpm, 98 % de carga y 131 MPa en el riel. Ralentí: 749 rpm y 27 % de carga.
- Consumo estimado, sin calibrar: unos 21 km/gal, con el motor frío y casi la mitad del tiempo en ralentí. Falta compararlo con un llenado.
- No se leyó la presión del múltiple con carga: la escala del turbo sigue sin confirmar.

**Primer recorrido con la ruta guardada** (2026-12-25, app 0.9.0): unos 27 km, sin huecos en la lectura.

- **Distancia:** 27.09 km sumando la velocidad del vehículo, 27.18 km el trazo del GPS y 27.04 km la velocidad del GPS.
- **Velocidad:** la del vehículo es un 0.5 % mayor que la del GPS, con 780 comparaciones a 40 km/h o más.
- **5ª confirmada:** de 22 a 23 RPM por km/h, y el cálculo da 22.5. Máxima de 81 km/h.
- **Tanque de 76 L (20.1 gal):** lo dice el usuario y cuadra con la aguja en su primer llenado.
- **Primer llenado registrado.** Falta el segundo para calibrar el consumo; sin calibrar da unos 37 km/gal.

## Adaptadores

| Adaptador | Conexión | `ATI` | Comandos no soportados | Notas |
|---|---|---|---|---|
| Clon ELM327 del usuario | Bluetooth clásico (servicio SPP, primer método) | `ELM327 v2.1` | Ninguno de los que usa la app | 0.18 s por consulta (5.5 por segundo; mediana de 737, de 0.12 a 0.25 s). `ATDP` contesta solo `AUTO,`. Da por terminada la respuesta cuando la ECU pide esperar (`7F xx 78`): el núcleo vuelve a preguntar (spec §4). No sirve con el UNO R4 WiFi (sin BT clásico) |

## Dispositivos de prueba

| Dispositivo | Sistema | Uso | Estado |
|---|---|---|---|
| PC de desarrollo | Windows 11 | App de PC; compila el Arduino; adb | ✅ |
| Samsung Galaxy S23 (SM-S911B) | Android 16 (API 36), One UI 8.5 | App Android; depuración por adb inalámbrico | ✅ vinculado con la PC (2026-12-24) |
| Arduino UNO R4 WiFi | — | Librería ObdReader | Pendiente: `SelfTest` y prueba con un adaptador BLE |
