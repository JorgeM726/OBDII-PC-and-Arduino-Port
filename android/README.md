# Lector OBD2 – app Android

App Android (.NET MAUI, `net10.0-android`) con las mismas funciones que la app de PC. **Usa el mismo núcleo**,
[`pc/src/ObdReader.Core`](../pc/src/ObdReader.Core), sin duplicar lógica OBD. El alcance y los hitos están en
[`docs/ANDROID.md`](../docs/ANDROID.md).

## Estado

| Hito | Contenido | Estado |
|---|---|---|
| **M1** | Estructura, pestañas y flujo completo con los dos simuladores | Hecho |
| **M2** | Bluetooth clásico y permisos, solo lectura, compartir el registro | Hecho. Probado en una Isuzu D-Max 2015 |
| M3, M4 | Bluetooth LE y WiFi | En pausa: no hay adaptadores |
| **M5** | Recordar la última conexión, conectar al abrir, Reconectar, recordar los parámetros | Hecho. Probado en el S23 y en la D-Max |
| M5, diseño | Menú inferior de 5 secciones que se desliza, relojes, tema naranja y negro | Hecho. Probado en el S23 y en la D-Max |
| M5, cálculos | Consumo, marcha estimada, vista Viaje y precio del combustible | Hecho. La marcha coincide en la D-Max; falta un segundo llenado para calibrar el consumo |
| **M6** | Relojes y tarjetas propios en Android Auto, lectura en segundo plano, mini gráficas | Hecho. Funciona en el radio de la D-Max |
| **M7** | Viajes guardados con lista y gráficas, contadores de la computadora, diésel estimado | Hecho. Un recorrido real de 27 km quedó completo |
| **M8** | Frenazos y acelerones, ruta sobre una cuadrícula, velocidad contra el GPS | Hecho. La ruta mide lo mismo que el viaje; falta con el teléfono bloqueado |
| Combustible | Historial de llenados, medidor en Android Auto, marcha recomendada y más datos por viaje (0.10.0) | Hecho y visto en el S23. Falta verlo en la D-Max |
| Respaldo | Guardar y recuperar todo en un archivo; licencia y firma propias (0.11.0) | Hecho |
| Mantenimiento | Qué toca y qué está vencido según el manual, cómo se hace, historial y avisos en el teléfono y en Android Auto (0.13.0) | En pruebas |
| Informe | PDF para el mecánico con códigos, lecturas y mantenimiento (0.13.0) | En pruebas |
| Factura | Llenar galones, costo y fecha con una foto, leída en el teléfono (0.12.0) | Hecho. Probado con cinco facturas; faltan más |

**Con un vehículo real la app es de solo lectura.** El núcleo rechaza, antes de enviarlo, todo lo que no sea una consulta: no se
pueden borrar códigos, ni escribir a mano en la Terminal algo que cambie el auto (spec §2b). Con el simulador, borrar
funciona, para poder probarlo.

Cómo hacer la primera prueba en el auto: [`docs/ANDROID.md`](../docs/ANDROID.md) §9.5.

## Estructura

```
ObdReader.Android/                    app MAUI: páginas XAML, servicios de la plataforma, inyección de dependencias
  Views/                              una página por sección + encabezado, pie, menú inferior y reloj (GaugeView)
  Drawing/                            relojes, mini gráficas y tablero: el mismo dibujo para el teléfono y el auto
  Platforms/Android/Car/              Android Auto: la superficie donde se dibuja y su botón
  Platforms/Android/Navigation/       pone el menú abajo y deja deslizar entre secciones: Shell solo no hace las dos cosas
  Resources/Styles/                   colores (claro y oscuro), textos e íconos
ObdReader.Mobile.Presentation/        net10.0 sin MAUI
  ObdSession.cs                       la conexión y el estado que comparten las secciones
  AppSettings.cs                      lo que la app recuerda (última conexión, vista, parámetros marcados, viaje, caja, precios, llenados y mantenimientos)
  TrafficLog.cs, LogExport.cs         registro del tráfico (últimas 20 000 líneas) y archivo para compartir
  Transports/SppTransport.cs          Bluetooth clásico sin lo que depende de Android: métodos, tiempos, lectura, desconexión
  ViewModels/                         uno por sección, terminal y registro + ProtocolOptions
  Vehicles/DMax2015.cs                lo hecho a la medida de la D-Max 2015: relojes, tarjetas, nombres, parámetros sin información, motor y caja
  Driving/                            la lectura en vivo que comparten teléfono y auto (LiveReader), el tablero del auto (CarDashboard), el
                                      computador de viaje (fórmulas del núcleo, spec §10) y el precio del combustible
  Trips/                              los viajes guardados: base SQLite (TripStore), quién los va guardando (TripRecorder), semanas y gráficas; la ruta
                                      (RouteStore, RouteRecorder) y su dibujo (TripRoute)
  Vehicles/DMaxUpkeep.cs              el programa de mantenimiento del manual, como datos, con explicaciones propias
  Upkeep/                             lo que se ha hecho y lo que toca (UpkeepBook), cuándo se avisa (UpkeepReminder) y cómo se dice
  Report/                             el informe para el mecánico: qué se lee (ReportReader) y cómo se cuenta (ReportBuilder)
  Receipts/                           la foto de la factura: de los trozos de texto a renglones, y de ahí a galones, costo y fecha
  Services/                           interfaces de la plataforma + SimulatorTransportFactory
ObdReader.Mobile.Presentation.Tests/  xUnit: los ViewModels contra el simulador, sin emulador (Windows y Linux)
Directory.Build.props                 en Windows, encuentra las herramientas de C:\Tools
```

- Las propiedades enlazadas cambian **solo en el hilo de la interfaz**. Las llamadas al núcleo van en segundo plano
  con `ObdSession.UseAsync`. Las pruebas usan un hilo de interfaz simulado y fallan si algo se notifica desde otro.
- **Conecta al abrir** con el último adaptador Bluetooth que funcionó, si sigue emparejado y ya hay permiso. Lo intenta una sola
  vez por apertura (volver a la app después de 5 minutos también cuenta) y se puede apagar en Conexión. El simulador nunca se conecta solo.
- **Reconectar** aparece al pie de cualquier sección si se pierde el adaptador, o si se reinicia (suele pasar al dar marcha).
- **En vivo lee solo lo que está en pantalla**: los relojes en cada vuelta y, de las tarjetas, una por vuelta. Al detener,
  los números quedan en gris. Un dato sin respuesta, o recién vuelto a la pantalla, muestra una raya y nunca el número anterior.
- **Una sola lectura en vivo** (`LiveReader`) para el teléfono y el auto: cada pantalla dice qué necesita y solo se lee eso. Con el teléfono
  bloqueado sigue sumando el viaje (solo con la D-Max), con una notificación fija y su botón Detener. Si nadie mira, se detiene a los 3 minutos de apagar
  el motor; con otro vehículo, a los 3 minutos de dejar de mirar.
- **Android Auto** abre un tablero dibujado por la app, con pestañas: Mi tablero y las vistas de En vivo, en páginas de seis tarjetas. En Más → Auto se elige
  qué tarjetas lleva Mi tablero, con una vista previa hecha con el mismo código, y los colores: según el radio, claro u oscuro.
  Cómo verlo en la PC: [`docs/ANDROID-DEBUG.md`](../docs/ANDROID-DEBUG.md) §7.
- **Consumo, marcha y viaje son estimaciones** y la app lo dice. En cada vuelta se leen RPM, velocidad y carga. Un viaje sigue después de una
  parada corta y empieza otro tras 30 minutos sin leer. Lo del simulador se olvida al desconectar: no se mezcla con lo de la camioneta.
- **Los viajes de la D-Max se guardan solos** en `viajes.db`, dentro de la app: el que está en curso, cada 15 segundos, con una muestra por
  segundo (unos 100 KB por hora). Si Android cierra la app no se pierde nada. No llevan ubicación ni VIN; el respaldo de Android los incluye. Los
  litros van sin calibrar, así que un llenado también corrige los viajes de antes, y el costo usa el precio de ese día.
- **La ruta está apagada hasta que el usuario la enciende** (Viajes → Guardar la ruta). Usa el GPS de Android directamente, sin los servicios de Google, y
  solo mientras se lee la camioneta. Va en un archivo aparte, `rutas.db`, que **no entra en el respaldo de Google** (`Resources/xml`). Las posiciones no salen
  en el registro ni en el CSV. Se dibuja sobre una cuadrícula: un mapa de fondo le diría a un servidor por dónde anda el usuario.
- **Frenazos y acelerones** salen de la velocidad de la camioneta (spec §10.6), así que no necesitan el GPS.
- **Respaldo** (Más → Respaldo): un `.zip` en Descargas con viajes, rutas, llenados y ajustes. Al recuperarlo se comprueba, se deja preparado y se pone en su lugar al volver a
  abrir la app, antes de que nadie abra las bases; si se corta a medias, termina la próxima vez. Un ajuste nuevo de `AppSettings` va también en su lista `All`: hay una prueba.
- **Diésel en el tanque:** la camioneta no lo reporta. Se descuenta desde el último llenado (spec §10.5), siempre como un rango: desde el
  primer tanque lleno, con un margen del 30 % que baja con cada llenado completo. Los llenados se guardan con los ajustes; la calibración no se guarda, sale de ellos.
  No reemplaza la aguja.
- **Precio del combustible:** una descarga al día, si el usuario no lo apagó, de
  [Living in Guatemala](https://livinginguatemala.com/es/datos-abiertos/), que republica el del Ministerio de Energía y Minas. Es lo único
  que la app pide a internet, y no envía ningún dato.
- **El XAML se convierte en C# al compilar** (`MauiXamlInflator=SourceGen`), también en Depuración. Con el valor de fábrica, un error de
  XAML compila sin avisos y la app se cierra al abrir.
- El registro compartido **no incluye el VIN**, salvo que el usuario lo pida. Tampoco la dirección del adaptador.
- El simulador de la app contesta con 70 ms de demora, como un clon Bluetooth típico. En las pruebas, al instante.

## Compilar y probar

```powershell
dotnet test  android/ObdReader.Mobile.Presentation.Tests            # no necesita el workload de Android
dotnet build android/ObdReader.Android -f net10.0-android           # APK en bin/Debug/net10.0-android/android-arm64/*-Signed.apk
pwsh tools/android-debug.ps1 run -Build -Seconds 60                 # compila, instala y abre en el teléfono
```

La compilación del APK tarda unos 5 minutos en el equipo del desarrollador: en Depuración, el SDK empaqueta cada
ensamblado por separado. Es solo para teléfonos (arm64); para un emulador de PC, `-p:RuntimeIdentifier=android-x64`. **No actives `AndroidUseAssemblyStore` para acelerarla**: con los símbolos
de depuración, la app se cierra al abrir (visto en un Galaxy S23 con el SDK 10.0.404).

Requisitos: .NET 10 SDK, workload `maui-android`, JDK 17 y Android SDK. Cómo instalarlos:
[`docs/ANDROID-DEBUG.md`](../docs/ANDROID-DEBUG.md) §6 (Windows) o `tools/setup-linux.sh` (Linux).

## Dependencias

| Paquete | Versión | Licencia | Dónde |
|---|---|---|---|
| Microsoft.Maui.Controls (trae AndroidX, Material y Glide) | la del workload (10.0.110) | MIT (AndroidX y Material: Apache-2.0; Glide: BSD, MIT y Apache-2.0) | App |
| Xamarin.AndroidX.Car.App.App (Android Auto; trae Guava y AndroidX Media) | 1.7.0.1 | MIT (AndroidX y Guava: Apache-2.0) | App |
| RapidOcrNet (lee la factura; trae los modelos PP-OCRv5 de PaddleOCR y Clipper2 2.0.0) | 4.2.0 | Apache-2.0 (Clipper2: BSL-1.0; PContourNet: MIT) | App |
| Microsoft.ML.OnnxRuntime (lo pide RapidOcrNet; trae System.Numerics.Tensors). **Su telemetría va apagada**: `AndroidManifest.xml` y `entorno.txt` | 1.29.0 | MIT | App |
| SkiaSharp y SkiaSharp.NativeAssets.Android (los pide RapidOcrNet) | 3.119.1 | MIT | App |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Presentación |
| Microsoft.Data.Sqlite (trae SQLitePCLRaw 2.1.14 con SQLite) | 10.0.16 | MIT (SQLitePCLRaw: Apache-2.0; SQLite: dominio público) | Presentación |
| Barlow y Barlow Semi Condensed (tipografía, 4 archivos) | la de google/fonts, 2026-12 | OFL 1.1 ([`OFL.txt`](ObdReader.Android/Resources/Fonts/OFL.txt)) | App |
| xunit, xunit.runner.visualstudio | 2.9.2, 2.8.2 | Apache-2.0 | Solo pruebas |
| Microsoft.NET.Test.Sdk | 17.12.0 | MIT | Solo pruebas |

El proyecto es [GPL-3.0](../LICENSE). El APK lleva adentro ese texto y los avisos de las librerías
([`terceros.txt`](ObdReader.Android/Resources/Avisos/terceros.txt)): al agregar o actualizar un paquete, actualiza también ese archivo.
