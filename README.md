<p align="center">
  <img src="docs/img/logo.svg" width="112" alt="Logo: el conector OBD con un pulso">
</p>

<h1 align="center">Lector OBD2</h1>

<p align="center">
  Lo que tu auto sabe de sí mismo, en el teléfono, en el radio con Android Auto, en la PC y en un Arduino.
</p>

<p align="center">
  <a href="https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/latest"><b>⬇ Descargar para Android</b></a>
  &nbsp;·&nbsp; <a href="#versiones">Versiones</a>
  &nbsp;·&nbsp; <a href="#instalar">Instalar</a>
  &nbsp;·&nbsp; <a href="#qué-adaptador-sirve">Adaptadores</a>
  &nbsp;·&nbsp; <a href="docs/ROADMAP.md">Roadmap</a>
  &nbsp;·&nbsp; <a href="#licencia-y-avisos">Licencia</a>
</p>

<p align="center">
  <img src="docs/img/portada.png" width="900" alt="El tablero en el radio con Android Auto y la vista En vivo en el teléfono">
</p>

<p align="center"><sub>Todas las capturas usan el vehículo simulado y viajes inventados.</sub></p>

Se conecta a un adaptador ELM327 en el puerto OBD-II, lee el motor en vivo, muestra los códigos de falla y guarda tus viajes. La app Android está hecha a la
medida de una **Isuzu D-Max 2015 diésel**; los códigos y los datos en vivo sirven para otros autos con OBD-II.

> **Es un proyecto personal, probado en un solo vehículo: esa D-Max.** Es software libre y viene sin garantía: úsalo bajo tu propio riesgo. Lee antes los [avisos](#licencia-y-avisos).

## Qué hace

| Sección | Qué encuentras |
|---|---|
| **En vivo** | Relojes de RPM y velocidad, consumo, marcha, temperatura, carga y más, con mini gráficas. Con la D-Max sigue leyendo con el teléfono bloqueado. |
| **Android Auto** | Un tablero propio en el radio, con pestañas, modo claro u oscuro y hasta seis tarjetas que tú eliges. |
| **Viajes** | Con la D-Max, cada viaje se guarda solo mientras En vivo está leyendo: distancia, consumo, costo en quetzales y gráficas. Se ven por semana o por mes y se comparten como hoja de cálculo. |
| **Combustible** | Tus llenados, lo que queda en el tanque y para cuántos kilómetros alcanza. Una foto de la factura llena galones, costo y fecha. |
| **Ruta y eventos** | Si lo enciendes, dibuja por dónde fuiste, con la velocidad en colores y los frenazos y acelerones marcados. |
| **Códigos de falla** | Confirmados, pendientes y permanentes. Los más comunes traen su explicación en español; de los demás se muestra la categoría. Un informe en PDF para el mecánico junta los códigos, las lecturas y lo que toca de mantenimiento. |
| **Mantenimiento** | Qué revisión o cambio toca según el manual de la D-Max, por kilómetros o por tiempo, y qué está vencido. Explica cómo se hacen las que puedes hacer tú, guarda el historial y avisa en el teléfono y en Android Auto. |
| **Respaldo** | Todo lo tuyo en un archivo, para cambiar de teléfono o volver a instalar. |
| **Vehículo** | VIN, monitores de emisiones, contadores de la computadora y los datos del momento de la falla. |

El consumo, la marcha y el costo son **estimaciones**, y la app lo dice. El consumo se calibra con tus llenados de tanque.

## Cómo se ve

<table>
  <tr>
    <td align="center"><img src="docs/img/manejo.png" width="200" alt="Vista Manejo"><br><sub><b>En vivo</b></sub></td>
    <td align="center"><img src="docs/img/viajes.png" width="200" alt="Lista de viajes por semana"><br><sub><b>Viajes</b></sub></td>
    <td align="center"><img src="docs/img/ruta.png" width="200" alt="Ruta de un viaje sobre una cuadrícula"><br><sub><b>Ruta y eventos</b></sub></td>
    <td align="center"><img src="docs/img/codigos.png" width="200" alt="Códigos de falla con su explicación"><br><sub><b>Códigos</b></sub></td>
  </tr>
</table>

En el radio, con Android Auto:

<table>
  <tr>
    <td align="center"><img src="docs/img/radio-viaje.png" width="420" alt="Pestaña Viaje en el radio, modo oscuro"><br><sub><b>El viaje en curso</b></sub></td>
    <td align="center"><img src="docs/img/radio-claro.png" width="420" alt="Pestaña Manejo en el radio, modo claro"><br><sub><b>Manejo, en modo claro</b></sub></td>
  </tr>
</table>

## Instalar

Necesitas Android 8 o más nuevo (64 bits) y un adaptador ELM327 **Bluetooth clásico**.

1. En el teléfono, abre la [última versión](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/latest) y descarga el archivo `.apk`.
2. Ábrelo y permite instalar apps de esa fuente. Instalar encima otra versión descargada de aquí conserva tus viajes y ajustes. Una compilada por ti para
   probar se instala aparte, como **Lector OBD2 (dev)**, con un mapache de logo y sus propios datos.
3. Conecta el adaptador al auto con la llave en ON y vincúlalo en los ajustes de Bluetooth del teléfono (el PIN suele ser `1234` o `0000`).
4. En la app: **Conexión → Bluetooth clásico**, toca **Emparejados** y acepta el permiso. Elige el adaptador y toca **Conectar**.
5. En **En vivo**, toca **Iniciar**. En Android Auto empieza solo.

**¿Sin adaptador?** En Conexión puedes elegir un vehículo simulado y probar todo.

**Para Android Auto** hay un paso más. Un radio de verdad solo abre apps que el teléfono registre como instaladas desde Google Play, así que este APK se instala con
[KingInstaller](https://github.com/fcaronte/KingInstaller), una herramienta ajena y no oficial. Los detalles están en [`docs/ANDROID.md`](docs/ANDROID.md#101-m6-dashboard-en-android-auto).

## Versiones

| Versión | Fecha | Lo nuevo | Descarga |
|---|---|---|---|
| **0.13.0** | 2026-12-26 | Mantenimiento según el manual, con avisos en el teléfono y en Android Auto. Informe en PDF para el mecánico. | [APK](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.13.0) |
| 0.12.0 | 2026-12-26 | Foto de la factura: llena galones, costo y fecha del llenado. Se lee en el teléfono, sin internet. | [APK](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.12.0) |
| 0.11.0 | 2026-12-26 | Respaldo de tus datos en un archivo. Primera versión pública, con licencia GPL-3.0 y llave propia. | [APK](https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port/releases/tag/android-v0.11.0) |
| 0.10.0 | 2026-12-25 | Historial de llenados, medidor de combustible en el radio y aviso de cuándo cambiar de marcha. | — |
| 0.9.0 | 2026-12-25 | Pestañas, colores y gasto del viaje en Android Auto. Logo nuevo. Avisa si el tablero se congela. | — |
| 0.8.0 | 2026-12-25 | Ruta de cada viaje, frenazos y acelerones, y la velocidad comparada con el GPS. | — |
| 0.7.1 | 2026-12-25 | Viajes guardados con gráficas, contadores de la computadora y diésel que queda. | — |
| 0.6.0 | 2026-12-25 | Tablero propio en Android Auto, lectura en segundo plano y mini gráficas. | — |

Qué trae cada una, en detalle: [`CHANGELOG.md`](CHANGELOG.md). Las anteriores a la 0.11.0 fueron de prueba, con otra firma, y no se descargan.

## Seguro para el auto y para ti

- **Con un vehículo real, la app Android solo lee.** Un candado en el núcleo rechaza, antes de enviarlo, todo lo que no sea una consulta. No borra códigos ni cambia
  nada en el auto, y no hay ajuste para apagarlo.
- **Tus datos se quedan en el teléfono.** Sin cuentas, anuncios ni estadísticas de uso. Lo único que la app busca en internet es el precio del combustible en Guatemala, y
  se puede apagar. La foto de una factura se lee en el teléfono y se borra al terminar. El respaldo de Google de tu teléfono puede incluir los viajes, pero no las rutas.
- **La ruta está apagada** hasta que la enciendas. Se dibuja sobre una cuadrícula, sin mapa de fondo, para que ningún servidor sepa por dónde andas.

## Qué adaptador sirve

| Adaptador ELM327 | Android | Windows | Arduino UNO R4 WiFi |
|---|---|---|---|
| Bluetooth clásico (se vincula con PIN) | ✅ | ✅ | ❌ la placa no tiene ese Bluetooth |
| Bluetooth LE | ⏸ en pausa | ✅ | ✅ |
| WiFi | ⏸ en pausa | ✅ | ✅ |
| USB | ❌ | ✅ | ❌ |
| Cable serie a los pines TX y RX | ❌ | ✅ con un conversor USB | ✅ por `Serial1` |

Los vehículos y adaptadores probados de verdad están en [`docs/compatibility.md`](docs/compatibility.md).

## Un mismo lector, tres plataformas

| Carpeta | Plataforma | Tecnología | Estado |
|---|---|---|---|
| [`android/`](android/README.md) | Android y Android Auto | .NET MAUI, usa el núcleo C# de `pc/` | Se usa en la D-Max. Lo más nuevo falta probarlo manejando |
| [`pc/`](pc/README.md) | Windows | C# / .NET 10 / WPF | Funciona con el simulador. Falta probarla con un vehículo |
| [`arduino/ObdReader/`](arduino/ObdReader/README.md) | Arduino UNO R4 WiFi | Librería C++17 | Compila y pasa las pruebas en la PC. Falta probarla en la placa. Sigue: [tablero con pantalla](docs/ARDUINO-PANTALLA.md) |
| [`spec/`](spec/PROTOCOL.md) | — | Contrato, tablas y vectores de prueba compartidos | — |

Las tres deben comportarse igual. [`spec/PROTOCOL.md`](spec/PROTOCOL.md) describe qué hacer antes de programarlo, y los mismos casos de prueba corren en C# y en C++. Una función
está terminada cuando está en el contrato, tiene casos y pasa en las dos suites.

<details>
<summary><b>Matriz de funciones</b></summary>

<br>

| Función | PC | Android | Arduino |
|---|---|---|---|
| Detección automática de protocolo, con búsqueda manual si `ATSP0` falla | ✅ | ✅ | ✅ |
| **Búsqueda profunda**: 25 variantes K-line/CAN para vehículos difíciles (spec §3b) | ✅ | ✅ | ✅ |
| Códigos confirmados, pendientes y permanentes (03 / 07 / 0A) | ✅ | ✅ | ✅ |
| Borrar códigos (04) | ✅ | 🔒 solo con el simulador | ✅ |
| Solo lectura: bloquea todo lo que no sea leer (spec §2b) | en el núcleo, sin interruptor | ✅ siempre con un vehículo real | `elm().setReadOnly(true)` |
| Datos en vivo (modo 01, 69 PIDs) | ✅ | ✅ | ✅ |
| VIN, monitores, luz de falla y freeze frame | ✅ | ✅ | ✅ |
| Consumo de un diésel, marcha y viaje, estimados (spec §10) | en el núcleo, sin pantalla | ✅ hecho para la D-Max | en la librería |
| Frenazos y acelerones, velocidad contra GPS, diésel que queda | en el núcleo, sin pantalla | ✅ | en la librería |
| Viajes guardados y ruta | ❌ | ✅ | ❌ |
| Mantenimiento: cuánto falta por km o por tiempo (spec §10.9) | en el núcleo, sin pantalla | ✅ con el programa de la D-Max | en la librería |
| Android Auto | — | ✅ | — |
| Voltaje y terminal de comandos | ✅ | ✅ | ✅ |
| Simulador sin hardware | ✅ | ✅ y una D-Max manejando | ✅ |
| Interfaz | Ventana WPF | App con 5 secciones | Monitor Serie y matriz LED |

</details>

<details>
<summary><b>Para desarrollar</b></summary>

<br>

```powershell
# Todo de una vez (Windows o Linux): tablas, C#, WPF, Android, C++ y UNO R4.
# Omite los pasos sin herramienta; en Linux, primero:  bash tools/setup-linux.sh
pwsh -File verify.ps1

# Tablas compartidas, después de editar spec/*.csv
pwsh -File spec/generate.ps1

# PC: abrir la app
pwsh -File pc/run.ps1

# Android: compilar, instalar y abrir en el teléfono (docs/ANDROID-DEBUG.md)
pwsh -File tools/android-debug.ps1 run -Build -Seconds 60

# Arduino: compilar los ejemplos, y probar la librería en la PC
pwsh -File arduino/build.ps1
pwsh -File arduino/ObdReader/tests/host/run-tests.ps1
```

| Documento | Para qué |
|---|---|
| [`AGENTS.md`](AGENTS.md) y [`CLAUDE.md`](CLAUDE.md) | Reglas, estructura y herramientas. Empieza aquí si eres un agente de código |
| [`docs/ROADMAP.md`](docs/ROADMAP.md) | Lo que falta y las decisiones tomadas |
| [`docs/ANDROID.md`](docs/ANDROID.md) | Alcance e hitos de la app Android |
| [`docs/ANDROID-DEBUG.md`](docs/ANDROID-DEBUG.md) | Depurar en el teléfono y en el radio simulado |
| [`docs/ARDUINO-PANTALLA.md`](docs/ARDUINO-PANTALLA.md) | El tablero con Arduino y pantalla: decisiones, compras e hitos |
| [`docs/compatibility.md`](docs/compatibility.md) | Vehículos y adaptadores probados |

</details>

## Licencia y avisos

Copyright (C) 2026 Jorge Muñiz. Licencia [GNU GPL, versión 3](LICENSE).

Puedes usarlo, estudiarlo, cambiarlo y compartirlo. Si distribuyes una versión, tuya o modificada, tienes que entregar también su código con la misma licencia. Las librerías y
fuentes de otros conservan la suya: están en [`android/README.md`](android/README.md#dependencias), [`pc/README.md`](pc/README.md) y
[`arduino/ObdReader/README.md`](arduino/ObdReader/README.md).

- **Sin garantía.** Se conecta a la computadora de un auto. Está probado en un solo vehículo y con un solo adaptador; en otro puede fallar o mostrar números equivocados.
- **No la uses mientras manejas.** Prepárala antes de salir y deja que otra persona la toque.
- **No reemplaza** al tablero, sus luces ni la aguja del combustible, y tampoco a un mecánico.
- **En Android, con un vehículo real solo lee.** Las versiones de PC y Arduino también pueden borrar códigos de falla: eso apaga la luz y reinicia los monitores, no arregla la falla.
- **Proyecto independiente.** No tiene relación con Isuzu, Google, Arduino, Elm Electronics ni ninguna otra marca que se menciona; sus nombres son de sus dueños y solo dicen
  con qué funciona.
