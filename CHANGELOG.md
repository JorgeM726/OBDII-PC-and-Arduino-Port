# Historial de cambios de la app Android

Lo que trae cada versión de **Lector OBD2**, de la más nueva a la más vieja. Las públicas se descargan desde [Releases](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases),
donde cada una repite sus cambios y su huella SHA-256.

- **Para actualizar,** instala la nueva encima: conserva tus viajes, llenados y ajustes.
- **Para volver a una anterior** hay que desinstalar, y eso borra tus datos. Antes, **Más → Respaldo → Guardar un respaldo**. Un respaldo hecho con una versión más nueva puede no
  abrir en una más vieja.

## 0.13.0 — 2026-12-26

[Descargar](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.13.0) · 52 MB

**Mantenimiento e informe para el mecánico**

- En Vehículo → **Mantenimiento**, cada revisión del manual de la D-Max lleva una barra: cuánto falta, por kilómetros o por tiempo, y qué está vencido.
- Al tocar una dice qué es y, si el manual lo explica, cómo hacerla. Se marca como hecha y queda en su historial. **Registrar un servicio** marca varias de una vez.
- Avisa cuando algo toca: en el teléfono, aunque la app esté cerrada, y en Android Auto.
- Se ajusta a cómo manejas: con polvo o en caminos malos el manual pide revisar más seguido.
- En Códigos → **Informe para el mecánico**, un PDF con los códigos, las lecturas del momento y lo que toca de mantenimiento. El VIN va solo si lo pides.
- El respaldo incluye los mantenimientos.
- Arreglado: con la app recién abierta, tocar una sección del menú a veces llevaba a la de al lado.
- Arreglado: si faltaba anotar algún llenado, Combustible podía decir que el tanque estaba casi lleno o vacío. Ahora dice que no se sabe.
- Un permiso nuevo, que Android da solo: volver a programar el recordatorio cuando se reinicia el teléfono.

## 0.12.0 — 2026-12-26

[Descargar](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.12.0) · 52 MB

**Foto de la factura**

- En Combustible → Registrar llenado, una foto de la factura llena galones, costo, fecha y, si la trae, la hora. Los kilómetros se escriben.
- Se lee en el teléfono, sin internet, y la foto se borra al terminar. No pide permisos nuevos.
- Un número se acepta solo si galones por precio da el total. Si no, la app lo dice y se escribe a mano.
- Pesa 30 MB más: lleva adentro el lector de texto.

## 0.11.0 — 2026-12-26

[Descargar](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.11.0) · 22 MB

**Primera versión pública**

- Más → Respaldo guarda viajes, rutas, llenados y ajustes en un archivo, y los recupera en otro teléfono o después de reinstalar.
- Licencia GPL-3.0. En Más → Respaldo están la licencia, los avisos y el enlace al código.
- Llave de firma propia: desde esta versión, las que siguen se instalan encima.
- El tanque de la D-Max viene en 20.1 galones, y se puede cambiar.
- Pesa menos de la mitad que la anterior.

---

Las que siguen fueron de prueba, antes de que el proyecto fuera público. Llevaban otra firma y no se pueden descargar.

## 0.10.0 — 2026-12-25

**Llenados, combustible y marcha recomendada**

- Historial de llenados, completos o parciales, con fecha, kilómetros, galones y costo. Se corrigen, se borran, y se puede agregar uno olvidado.
- Medidor de combustible en Android Auto, en todas las pestañas: galones y para cuántos kilómetros alcanza.
- El cálculo empieza con un margen del 30 % y se afina con cada llenado completo.
- La tarjeta de la marcha avisa cuándo conviene subir o bajar.
- Cada viaje guarda también voltaje, presión del riel y aire.

## 0.9.0 — 2026-12-25

**Android Auto, segunda vuelta, y logo nuevo**

- Pestañas en el radio: Mi tablero, Manejo, Motor, Viaje y Todos.
- Modo claro, oscuro o según el radio.
- Tarjetas nuevas: Gasto estimado y Promedio del viaje.
- Si el tablero se congela, lo dice y ofrece Salir.

## 0.8.0 — 2026-12-25

**Ruta y eventos**

- Guarda por dónde fue cada viaje, si se enciende en Viajes → Guardar la ruta. Todo queda en el teléfono.
- Marca frenazos y acelerones, con su hora.
- Compara la velocidad de la camioneta con la del GPS.

## 0.7.1 — 2026-12-25

**Viajes guardados**

- Cada viaje se guarda solo, con gráficas de consumo, velocidad, RPM y temperatura.
- Lista por semana y por mes, que se comparte como hoja de cálculo.
- Contadores de la computadora y estimado del diésel que queda.

## 0.6.0 — 2026-12-25

**Tablero en Android Auto**

- Relojes y hasta seis tarjetas en el radio, elegidas en el teléfono.
- Sigue leyendo con el teléfono bloqueado.
- Mini gráficas en las tarjetas.
