# Brief: app Android (.NET MAUI)

> **Para:** la sesión de **Claude Code** que construya la app (en la nube o en la PC del usuario). Lee primero [`CLAUDE.md`](../CLAUDE.md), que importa [`AGENTS.md`](../AGENTS.md).
> **Decisión tomada (2026-12-24):** .NET MAUI, reutilizando el núcleo C# `pc/src/ObdReader.Core` **sin duplicar
> lógica**.

---

## 1. Objetivo

Una app Android, **"Lector OBD2"**, con las mismas funciones que la app de PC (`pc/src/ObdReader.Desktop`), usando el
mismo núcleo. Así, todo lo que ya está probado (pruebas C# y vectores compartidos con el Arduino) aplica sin
cambios.

**Ventaja clave en Android:** a diferencia del UNO R4 WiFi, los teléfonos **sí tienen Bluetooth clásico (SPP)**. El
adaptador ELM327 barato que ya tiene el usuario debe funcionar desde la v1.

## 2. Alcance v1 (paridad con la app de PC)

| Función | Origen en el núcleo | Notas Android |
|---|---|---|
| Conectar por **Bluetooth clásico** (SPP) | nuevo transporte Android (§4.1) | Lista de dispositivos emparejados + búsqueda |
| Conectar por **Bluetooth LE** (en pausa, §10) | nuevo transporte Android (§4.2) | Perfiles FFF0/FFE0/18F0 + autodetección |
| Conectar por **WiFi** (TCP 192.168.0.10:35000) (en pausa, §10) | `TcpTransport` del núcleo + enlazar a la red WiFi (§4.3) | |
| **Simulador** normal y "vehículo K-line difícil" | `SimulatorTransport`, `Elm327Simulator { CarProtocol = 5, RequiredHeader = "8110F1" }` | Sirve para probar sin hardware |
| Detección automática de protocolo, protocolo forzado, **búsqueda profunda**, variante forzada, cancelar | `ObdClient.ConnectAsync(ConnectOptions, progress, ct)` | Igual que en la PC (opciones −1 y 100+i) |
| Códigos confirmados/pendientes/permanentes | `ReadDtcsAsync`, `ReadMonitorStatusAsync` | **Borrar solo funciona con el simulador**: con un vehículo real la app es de solo lectura (§2.1) |
| Datos en vivo: PIDs soportados, selección, lectura en bucle | `GetSupportedPidsAsync`, `ReadPidAsync` | La pantalla se mantiene encendida mientras lee |
| Vehículo: VIN, monitores, freeze frame, voltaje | `ReadVinAsync`, `ReadMonitorStatusAsync`, `ReadFreezeFrameAsync`, `ReadBatteryVoltageAsync` | |
| Terminal (comandos directos) | `client.Elm.SendAsync` | Teclado en mayúsculas. Con un vehículo real, solo comandos de lectura (§2.1) |
| Registro de tráfico + **compartir** el log | evento `Elm327Connection.Traffic` | Exportar `.txt` con la hoja de compartir de Android |
| Recordar la última conexión que funcionó (adaptador, método y protocolo o variante) y los parámetros marcados | — | `Preferences` de MAUI, detrás de `ISettingsStore`. **Conecta al abrir** con el último adaptador; se puede apagar |

**Fuera de la v1** (están en `docs/ROADMAP.md`):

- USB-OTG;
- gráficas;
- tableros;
- grabador;
- multi-módulo.

Se dejan las interfaces preparadas, pero no se implementan. El servicio en primer plano, las mini gráficas de las tarjetas y el tablero de Android Auto
llegaron con el M6.

### 2.1 Solo lectura con un vehículo real

Decisión del usuario (2026-12-24): la app **no envía nada que borre, escriba, codifique o active algo en el vehículo**.

- El candado está en el núcleo (spec §2b), no en la interfaz: `ObdSession` crea el cliente con `readOnly: true` si la
  conexión no es un simulador. Vale también para las formas de conexión que se agreguen después.
- El botón **Borrar códigos** no aparece con un vehículo real (y su comando queda deshabilitado), y la Terminal rechaza lo que no
  sea lectura.
- No agregues un ajuste para quitar el candado, ni lo uses como paso para otra función. Cambiarlo es una decisión del
  usuario.

## 3. Arquitectura

La estructura de carpetas, al día, está en [`android/README.md`](../android/README.md#estructura). Bluetooth LE y WiFi (§4.2 y §4.3) no están escritos: están en pausa.

Referencias entre proyectos:

- `ObdReader.Android` → `ObdReader.Mobile.Presentation` → `../pc/src/ObdReader.Core`.
- **No mover** `ObdReader.Core` de su carpeta: lo usan la PC, las pruebas y la documentación.

Razones del diseño:

- **Los ViewModels van en un proyecto `net10.0` puro.** Así se prueban en Linux sin emulador. La plataforma entra
  por interfaces: `ITransportFactory` crea el `IObdTransport` según la opción elegida y la implementación vive en
  `Platforms/Android`.
- **MVVM con `CommunityToolkit.Mvvm`** (MIT): `ObservableObject`, `[RelayCommand]` con cancelación.
- **Lógica OBD nueva → núcleo + vectores, nunca en la app** (ver `AGENTS.md`). Si al construir la app falta algo
  en el núcleo (por ejemplo, la lista de opciones de protocolo), muévelo al núcleo o a `Presentation` con pruebas.
  La PC puede adoptarlo después.

## 4. Transportes Android

Todos implementan `ObdReader.Core.Transports.IObdTransport`. Respeta su contrato:

- `ReadAsync` devuelve 0 si no llegó nada en un intervalo corto (~10–20 ms) y **nunca** bloquea indefinidamente;
- `DiscardInputAsync` vacía lo pendiente;
- `Description` sirve para mostrarlo en la interfaz.

Toma como referencia de comportamiento las implementaciones de PC:

- `pc/src/ObdReader.Desktop/Transports/SerialPortTransport.cs` (fragmentación de 20 B);
- `pc/src/ObdReader.Desktop/Transports/BleTransport.cs` (perfiles y autodetección);
- `pc/src/ObdReader.Core/Transports/TcpTransport.cs`.

Y `spec/PROTOCOL.md` §1.

### 4.1 Bluetooth clásico (SPP): prioridad 1, es el adaptador actual del usuario

- UUID SPP: `00001101-0000-1000-8000-00805F9B34FB`.
- Antes de conectar: `BluetoothAdapter.CancelDiscovery()` (la búsqueda activa rompe la conexión RFCOMM).
- **Métodos de conexión en orden** (los clones no anuncian bien el servicio SDP). Pasar del método normal al canal 1 por reflexión es el respaldo conocido;
  lo usa, por ejemplo, [android-obd-reader](https://github.com/pires/android-obd-reader) (Apache-2.0):
  1. `device.CreateRfcommSocketToServiceRecord(SPP)` (seguro);
  2. si falla: por reflexión, `createRfcommSocket(int)` con **canal 1**;
  3. si falla: por reflexión, `createInsecureRfcommSocket(int)` con **canal 1**.

  Hay un cuarto, `CreateInsecureRfcommSocketToServiceRecord`, que solo se usa si el usuario lo elige en
  "Método de conexión" (Automático / 1–4), en la pestaña Conexión.
- Todo lo que no depende de Android (orden de los métodos, tiempos, cancelación, hilo de lectura, desconexión) está en
  `SppTransport`, del proyecto de presentación, y se prueba con enlaces falsos. En `Platforms/Android` solo queda el socket.
- `socket.Connect()` es **bloqueante**: siempre en un hilo de fondo (`Task.Run`), con timeout configurable (10 s por
  defecto) y cancelación (cerrar el socket la interrumpe).
- Lectura: un **hilo bombeador** lee `socket.InputStream` y llena una `ConcurrentQueue<byte>`. `ReadAsync` saca de la
  cola (igual que `BleTransport` de PC). Si `Read` devuelve −1 o lanza una excepción, se marca desconectado y
  `ReadAsync` lanza `IOException("Bluetooth desconectado")`.
- Escritura: fragmentos de **20 bytes** (`spec/PROTOCOL.md` §1).
- Descubrimiento: la lista principal son los **dispositivos emparejados** (`BondedDevices`). Es el flujo normal: el
  usuario empareja el adaptador en Ajustes de Android con PIN 1234/0000. Botón "Buscar otros" con
  `StartDiscovery()` + `BroadcastReceiver` (`ACTION_FOUND`). Se marcan como "OBD" los nombres que contienen OBD,
  ELM, VLINK, V-LINK, VEEPEAK, VIECAR, KIWI, VGATE, ICAR.

### 4.2 Bluetooth LE

- Opción recomendada: **Plugin.BLE** (MIT; verifica la versión compatible con .NET 10), o las APIs nativas
  `BluetoothGatt` si el plugin da problemas.
- Perfiles conocidos (servicio / notify / write):
  - `FFF0`/`FFF1`/`FFF2`;
  - `FFE0`/`FFE1`/`FFE1`;
  - `18F0`/`2AF0`/`2AF1`.

  Si ninguno coincide, se hace la **autodetección**: cada par notify × write, se escribe `ATZ\r`, se espera 1 s y se
  acepta si la respuesta contiene `ELM` o `>`. Igual que `BleTransport` de PC y `ObdBleTransport.h` del Arduino.
- Escrituras de **20 bytes** (no subas el MTU: hay clones que fallan). Usa `WriteWithoutResponse` si la
  característica lo permite.
- Las notificaciones van a una cola, sin perder paquetes.

### 4.3 WiFi

- Se reutiliza `TcpTransport` del núcleo (host y puerto configurables; por defecto `192.168.0.10:35000`).
- **Problema de Android:** la red del adaptador **no tiene internet**, y Android manda el tráfico por datos móviles.
  Solución (`IWifiBinder`, en Android):
  1. `ConnectivityManager.RequestNetwork` con `NetworkRequest` de `TransportType.Wifi`, **quitando**
     `NetCapability.Internet`;
  2. en `OnAvailable(network)`, llamar a `ConnectivityManager.BindProcessToNetwork(network)` antes de abrir el
     socket;
  3. al desconectar, `BindProcessToNetwork(null)` y `UnregisterNetworkCallback`.
- Mensaje claro si el teléfono no está conectado a la red WiFi del adaptador.

### 4.4 Simulador

- `SimulatorTransport` del núcleo, con tres entradas en el selector de conexión: "Simulador (sin adaptador)", "Simulador:
  D-Max diésel manejando" (para ver el consumo, la marcha y el viaje) y "Simulador: vehículo K-line difícil (para probar la búsqueda
  profunda)".
- Debe funcionar en el emulador de Android sin Bluetooth.

## 5. Permisos (AndroidManifest + petición en tiempo de ejecución)

| Permiso | API | Para qué |
|---|---|---|
| `BLUETOOTH_CONNECT` | 31+ | conectar con Bluetooth clásico y BLE |
| `BLUETOOTH_SCAN` (con `android:usesPermissionFlags="neverForLocation"`) | 31+ | buscar dispositivos |
| `BLUETOOTH`, `BLUETOOTH_ADMIN` (`android:maxSdkVersion="30"`) | ≤30 | Bluetooth en versiones anteriores |
| `ACCESS_FINE_LOCATION` | todas | hasta Android 11, obligatorio para buscar adaptadores. En todos, para guardar la ruta de los viajes: se pide **solo si el usuario la enciende** |
| `ACCESS_COARSE_LOCATION` | 31+ | Android exige pedirla junto con la precisa |
| `FOREGROUND_SERVICE_LOCATION` | todas | seguir guardando la ruta con el teléfono bloqueado |
| `INTERNET` | todas | descargar el precio del combustible; con el M4, también el adaptador WiFi |
| `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_CONNECTED_DEVICE`, `WAKE_LOCK` | todas | seguir leyendo con el teléfono bloqueado o con Android Auto |
| `POST_NOTIFICATIONS` | 33+ | ver la notificación de esa lectura y los avisos de mantenimiento. Se pide una vez; sin él, lo demás funciona igual y Mantenimiento ofrece encenderlo |
| `RECEIVE_BOOT_COMPLETED` | todas | que el recordatorio de mantenimiento siga después de reiniciar el teléfono |
| `androidx.car.app.NAVIGATION_TEMPLATES`, `androidx.car.app.ACCESS_SURFACE` | todas | dibujar el tablero en Android Auto (§10.1) |
| `ACCESS_NETWORK_STATE`, `CHANGE_NETWORK_STATE` | todas | con el M4: enlace a la red del adaptador |

- `<uses-feature android:name="android.hardware.bluetooth" android:required="false"/>` (y `bluetooth_le`), para que
  la app se instale también en dispositivos sin BT (simulador y WiFi).
- Pedir los permisos **solo cuando se necesitan** (al elegir BT), con explicación previa. Si se niegan, ofrecer
  abrir los ajustes de la app.
- En Android ≤ 11 la búsqueda BLE requiere además la **ubicación del sistema encendida**: detectarlo y avisar.

## 6. Pantallas

Cinco secciones con el menú abajo; se cambia tocando o deslizando. Diseño aprobado por el usuario el 2026-12-25: naranja con negro o
blanco según el tema del sistema, y el rojo solo para fallas. Arriba, el nombre de la sección y el estado de la conexión (círculo
verde: conectado). Al pie, el botón principal; si algo está en curso o falló, el aviso va encima. Mientras conecta, el botón es
**Cancelar**; si se perdió el adaptador, **Reconectar**.

1. **Conexión:**
   - tipo (Bluetooth clásico / Bluetooth LE / WiFi / Simulador / Simulador D-Max / Simulador K-line difícil);
   - dispositivo (lista con "Buscar");
   - host y puerto para WiFi;
   - protocolo (Automático, 1–9, Búsqueda profunda, variantes);
   - Conectar / Cancelar / Desconectar;
   - tarjeta del adaptador (nombre, versión, protocolo detectado + variante, voltaje, comandos no soportados);
   - progreso con el texto de `IProgress<string>`.
2. **En vivo:** Iniciar/Detener y cuatro vistas. La pantalla no se apaga mientras lee.
   - **Manejo** y **Motor**: dos relojes y tarjetas. Se lee solo lo que está en pantalla y lo que necesita el viaje.
   - **Viaje**: consumo promedio y costo arriba, y los totales. Tocar el consumo abre **Combustible**: lo que queda en el tanque, el historial
     de llenados (completos o parciales, de hoy o de otro día), precio por galón (descargado, escrito o el que se pagó), calibración y motor (2.5 o 3.0).
   - **Todos**: la lista de los datos útiles. "Elegir qué ver" deja marcar cualquiera de los que da el vehículo; en la D-Max, los que
     siempre contestan lo mismo van aparte, plegados.
3. **Códigos:** Leer; "Sin códigos de falla", o la luz de falla y una tarjeta por código con sus estados. Si el auto no contestó, lo dice
   y no afirma que no hay fallas. Borrar… solo con el simulador (diálogo de confirmación con el mismo texto de la PC).
   **Informe para el mecánico**: lee de una vez códigos, freeze frame, contadores y lecturas; se revisa en la pantalla y se comparte como PDF. El VIN va solo si se pide;
   viajes, ruta, gastos y dirección del adaptador, nunca.
4. **Vehículo:** VIN (copiable), monitores que el vehículo tiene (Listo o Falta) y freeze frame. Arriba, **Mantenimiento**:
   - lo vencido, lo que toca pronto y lo demás por parte de la camioneta, cada cosa con su barra: por km o por meses, lo que ocurra primero (spec §10.9);
   - al tocar una: qué es, cómo se hace si el manual lo explica, su historial, y el botón para marcarla como hecha;
   - **Registrar un servicio** marca varias de una vez, con lo que el manual pide a los 5,000, 10,000, 20,000 o 40,000 km;
   - si es 4x4 y en qué condiciones se maneja: con polvo o en caminos malos el manual pide revisar más seguido;
   - los km del tablero se calculan con el último llenado y lo medido desde entonces, y se pueden corregir;
   - avisa cuando algo toca, también con la app cerrada (de 8 a 20 h) y en Android Auto. Una vez por cosa en cada lado.
5. **Más:**
   - Terminal: entrada en mayúsculas + historial;
   - Registro: texto monoespaciado con desplazamiento automático, Limpiar, **Compartir** (`Share.RequestAsync` con un archivo `.txt`);
   - Respaldo: guardar todo en un archivo y recuperarlo; licencia y enlace al código;
   - Auto: vista previa de Mi tablero en Android Auto, los colores (según el radio, claro u oscuro), y qué tarjetas lleva y en qué orden.

## 7. Identidad, versiones y firma

| Dato | Valor |
|---|---|
| `ApplicationId` | `io.github.jorgem726.obdreader`; en Depuración y en la versión final de prueba, `io.github.jorgem726.obdreader.dev` |
| `ApplicationTitle` | `Lector OBD2`; en las de prueba, `Lector OBD2 (dev)` |
| Logo | El conector con el pulso; en las de prueba, un mapache con esa misma forma |
| `ApplicationDisplayVersion` | `0.13.0` (mantenimiento e informe para el mecánico) |
| `ApplicationVersion` | `14` |
| `SupportedOSPlatformVersion` (minSdk) | **26** (Android 8.0) |
| targetSdk | el que fija el workload de .NET 10 |

- **Dos apps, dos firmas.** Las compilaciones de depuración usan otro ID y la llave de desarrollo de cada PC: se instalan al lado de la publicada, con sus propios
  datos, y nunca la reemplazan. La descarga pública va con una **llave propia**, que vive fuera del repo
  y solo tiene el dueño del proyecto. **Nunca** commitees llaves ni contraseñas: `.gitignore` las bloquea.
- **Crear la llave (una sola vez):** `pwsh tools/android-release.ps1 -NewKey`. `keytool` pide la contraseña en la consola; nadie más la ve. Sin la llave o sin su
  contraseña no se puede volver a publicar una actualización: guarda una copia de las dos en otro lugar.
- **Hacer la descarga:** `pwsh tools/android-release.ps1`. Pide la contraseña, compila la versión final, revisa que esté firmada con la llave propia y que no lleve rutas de
  la PC adentro, y la deja en `dist/` con su huella SHA-256.
- **Publicar:** antes de fusionar, la versión nueva va en [`CHANGELOG.md`](../CHANGELOG.md) y en la tabla del README. El Release `android-v<versión>` lleva esos mismos cambios y las huellas
  SHA-256. Las descargas anteriores se quedan.
- **Probar la versión final antes de publicarla:** `pwsh tools/android-release.ps1 -TestKey`. No pide contraseña: usa la llave de desarrollo y el ID de pruebas. Se instala
  con `pwsh tools/android-debug.ps1 install -Apk dist/LectorOBD2-<versión>-prueba.apk`, en el lugar de la de depuración y con los datos de esa.
- Android no actualiza una app con otra firma, y desinstalarla borra sus datos. La 0.11.0 es la primera descarga pública, la primera con esta llave y la primera con
  respaldo; las que siguen se instalan encima. No desinstales la publicada para probar otra versión.

## 8. Entorno de compilación (Linux: sesión de Claude Code en la nube)

`tools/setup-linux.sh` instala todo:

- .NET 10 SDK;
- PowerShell 7;
- workload `maui-android`;
- JDK 17;
- Android SDK, mediante el target `InstallAndroidDependencies`;
- `g++`.

Requiere acceso a internet a:

- `dot.net` / `builds.dotnet.microsoft.com`;
- `api.nuget.org`;
- `dl.google.com`;
- los repositorios de apt.

```bash
bash tools/setup-linux.sh
source ~/.obdreader-env                    # DOTNET_ROOT, ANDROID_HOME, JAVA_HOME, PATH
dotnet build android/ObdReader.Android -f net10.0-android
dotnet test  android/ObdReader.Mobile.Presentation.Tests
pwsh -File verify.ps1                      # todo el repo (WPF y R4 se omiten en Linux)
```

En Windows, la instalación está en [ANDROID-DEBUG.md](ANDROID-DEBUG.md) §6.

El APK de depuración queda en `android/ObdReader.Android/bin/Debug/net10.0-android/android-arm64/*-Signed.apk`.

## 9. Pruebas

1. **Núcleo:** `dotnet test pc/tests/ObdReader.Core.Tests` debe seguir en verde.
2. **Presentación (nuevo):** pruebas xUnit de los ViewModels contra `SimulatorTransport`, que corren en Linux:
   - conectar (normal y búsqueda profunda con el vehículo K-line difícil);
   - leer códigos (4 con el simulador);
   - borrar (queda solo el permanente);
   - datos en vivo (empieza y se detiene, actualiza valores);
   - VIN (`1SIMOBD2PC0000001`);
   - cancelar la conexión;
   - lista de opciones de protocolo (Automático, 1–9, −1, 100+i con las 25 variantes).
3. **App:** compila (`dotnet build -f net10.0-android`) sin warnings nuevos.
4. **Manual, la hace el usuario en un teléfono real** (Samsung Galaxy S23). Una sesión local en su PC puede instalar,
   abrir, leer logs y tomar capturas por adb inalámbrico: ver [ANDROID-DEBUG.md](ANDROID-DEBUG.md). Lista para el PR:
   - [ ] Simulador: conectar → leer códigos → datos en vivo → VIN.
   - [ ] Simulador K-line difícil + búsqueda profunda → encuentra `kwp-fast-8110f1`.
   - [x] Adaptador **Bluetooth clásico** emparejado + Isuzu D-Max 2015 → conecta y lee códigos y datos en vivo (2026-12-24).
   - [ ] Mismo adaptador + Suzuki Ciaz 2016 + búsqueda profunda → exportar y compartir el registro (resultado
         esperado desconocido; es el caso a diagnosticar).
   - [x] Negar permisos de Bluetooth → mensaje claro, sin cerrarse (2026-12-24, S23).
   - [ ] Con la D-Max conectada, el botón Borrar no aparece y la Terminal rechaza `04`.
   - [ ] WiFi (en pausa, M4) → conecta con datos móviles encendidos.

   Del M5:
   - [x] Conectar, cerrar la app por completo y abrirla → conecta sola con el mismo adaptador (2026-12-24, D-Max).
   - [ ] Abrirla sin el adaptador puesto → un solo intento, mensaje claro y sin insistir.
   - [x] Quitar el adaptador a media lectura → aparece **Reconectar**; al volver a ponerlo, un toque basta (2026-12-24, D-Max, probado por el usuario).
   - [x] Marcar otros parámetros, cerrar y abrir → siguen marcados (2026-12-24, simulador).

   Del diseño del M5 (en el S23 con el simulador, 2026-12-25):
   - [x] Las cinco secciones se cambian tocando y deslizando, y el menú marca la actual.
   - [x] Manejo, Motor y Todos: los relojes se mueven, cada vista lee lo suyo y al detener los números quedan grises.
   - [x] Códigos (4 del simulador en 3 tarjetas), Vehículo, Terminal y Registro.
   - [ ] Con la D-Max: relojes en ralentí, y en Todos los 11 parámetros que siempre dan lo mismo aparecen aparte.
   - [ ] Quitar el adaptador a media lectura → aviso rojo, relojes en gris y **Reconectar**.
   - [x] Tema claro y oscuro, en las cinco secciones.
   - [x] Con el teclado abierto en la Terminal, el campo queda a la vista.
   - [ ] Cambiar el tema del sistema con la app abierta.

   De los cálculos del M5 (en el S23 con la D-Max simulada, 2026-12-25):
   - [x] Aprende la caja, muestra la marcha, el consumo y los totales del viaje; descarga el precio del diésel.
   - [ ] Con la D-Max, motor caliente y en neutral: anotar carga y RPM en ralentí y a 2000 rpm sostenidas. En los dos casos el consumo debe
         equivaler a 7–12 mm³ por inyección (unos 0.25 gal/h en ralentí).
   - [ ] Manejando con un acompañante: la marcha que dice la app es la puesta, y la distancia se parece a la del tablero. La distancia coincide con el GPS (27.09 contra 27.18 km, 2026-12-25).
   - [ ] Combustible → **Registrar llenado** en cada carga, con los km del tablero, los galones y lo que costó. Con el segundo completo, la calibración pasa a
         "Mejorando" y el margen de lo que queda baja.

   Del M6:
   - [ ] En el radio simulado (`ANDROID-DEBUG.md` §7) con la D-Max simulada: abre, los relojes se mueven, las tarjetas y sus gráficas se actualizan 10
         minutos con el teléfono bloqueado.
   - [x] Cambiar las tarjetas en Más → Auto se ve al momento en el radio.
   - [x] Botón del radio: Conectar, Iniciar y Detener. Sin adaptador elegido, avisa que se hace en el teléfono.
   - [x] De día y de noche.
   - [ ] Quitar el adaptador → aviso rojo y relojes en gris.
   - [ ] En el teléfono: mini gráficas en las tarjetas, notificación con Detener, y la lectura sigue con la pantalla bloqueada.
   - [x] En el radio de la D-Max (2026-12-25, según el usuario).

   De la segunda vuelta de Android Auto (lo marcado, en el radio simulado con un S23, el 2026-12-25):
   - [x] Cada pestaña abre su vista y "Más datos" pasa de página, en 1280 × 720, 800 × 480 y pantalla dividida. La que se ve va en naranja.
   - [x] El círculo mitad claro y mitad oscuro cambia los colores, y la próxima vez abre igual. En Más → Auto se elige Claro, Oscuro o "Según el radio".
   - [x] Con la app cerrada a la fuerza mientras el radio la muestra: a los 3 segundos dice que está congelado, y con Salir y volver a abrir se arregla.
   - [ ] Las tarjetas Gasto estimado y Promedio del viaje se pueden agregar a Mi tablero y dicen lo mismo que el teléfono.
   - [ ] El logo nuevo: menú del teléfono, pantalla de inicio y notificación. En la barra del radio ya se vio.
   - [ ] Lo mismo en el radio de la D-Max.
   - [x] El medidor de combustible y la tarjeta de la marcha en Mi tablero (verde con flecha arriba, azul con flecha abajo), en oscuro y en claro, en el radio
         simulado (2026-12-25). Los avisos se forzaron en una copia: el simulador cambia de marcha a tiempo.
   - [ ] Lo mismo en el radio de la D-Max, de día y de noche.
   - [ ] Los consejos de marcha tienen sentido en carretera, en subida y con carga. Anotar cuándo no.

   Del M7 (viajes; lo marcado, en el S23 el 2026-12-25 con un viaje real y otros inventados):
   - [x] En vivo → Viaje → **Viajes guardados**: la lista por semana y por mes, con sus totales. Conserva su lugar al volver de un viaje.
   - [x] Abrir un viaje: números, consumo por tramo, velocidad, RPM y refrigerante, también uno de 5 horas. Tema claro y oscuro.
   - [ ] Con el viaje en curso, los números y las gráficas se actualizan solos.
   - [ ] Compartirlo como hoja de cálculo, y borrarlo.
   - [x] Un viaje real queda completo: 27.1 km y 48 minutos sin huecos (2026-12-25).
   - [ ] Con el teléfono bloqueado también; una parada de menos de media hora no lo parte.
   - [x] Vehículo → Leer la información: los contadores salen con su tope explicado (con la D-Max simulada).
   - [ ] Combustible: lo que queda en el tanque, comparado con la aguja a medio tanque y cerca de la reserva.
   - [ ] Agregar un llenado olvidado con su fecha, corregir uno y borrarlo: lo que queda y la calibración cambian con ellos.

   De la foto de la factura:
   - [x] Registrar llenado → **Elegir foto**: llena galones, costo y fecha, y dice qué revisar. No pide permisos. Tarda unos 3 s (2026-12-26, S23).
   - [x] **Tomar foto** abre la cámara. Cancelarla no cambia nada (2026-12-26, S23).
   - [x] Una foto tomada ahí mismo con la cámara (2026-12-26, S23, probado por el usuario).
   - [x] En la versión final, que el compilador recorta: lee igual, en unos 2.5 s, y tampoco sale nada a internet (2026-12-26, S23).
   - [ ] Con poca luz.
   - [ ] Una foto de otra cosa, o de una factura borrosa: lo dice y no inventa números.

   Del informe:
   - [ ] Códigos → **Informe para el mecánico** con la D-Max: el PDF abre en WhatsApp y se lee bien impreso. Sin VIN, y con él.
   - [ ] Con el motor encendido y apagado: las lecturas son las del momento.
   - [ ] Con el VIN incluido, avisa que la D-Max lo da incompleto (16 de 17 caracteres).

   Del mantenimiento:
   - [ ] Vehículo → **Mantenimiento**: registrar el último servicio con su fecha y kilómetros. Las barras y lo que falta cuadran con la factura del taller.
   - [x] Tocar una revisión, leer cómo se hace y marcarla como hecha. Registrar un servicio de 10,000 km y quitarle una cosa (2026-12-26, S23).
   - [ ] Borrar algo del historial.
   - [x] El aviso de algo que toca sale una vez, también con la app cerrada. Abrirlo lleva a Mantenimiento con la app cerrada, en otra sección o en una revisión, sin
         repetir pantallas (2026-12-26, S23).
   - [x] El mismo aviso en el radio simulado, encima del tablero. No se repite al salir y volver, ni si Android cierra la app (2026-12-26).
   - [ ] Lo mismo en el radio de la D-Max.
   - [ ] Con la app cerrada un día entero en que toca algo por fecha, avisa solo.
   - [ ] Los km que calcula contra el tablero, después de unos días de uso.
   - [x] Salir de la pantalla mientras lee: no pasa nada raro al volver, y no queda ninguna copia de la foto (2026-12-26, S23).
   - [x] No sale nada a internet: con la consulta del precio apagada, `adb shell dumpsys netstats detail` no cambia para la app (2026-12-26, S23). Repetirla al actualizar
         ONNX Runtime.
   - [ ] Con facturas propias de otras gasolineras. Anotar cuál no se leyó y qué trae distinto.

   Del respaldo:
   - [x] Más → Respaldo → Guardar: el archivo aparece en Descargas. Recuperarlo pregunta, dice qué trae, y la app se vuelve a abrir sola con todo.
   - [x] Desinstalar, instalar la versión con la llave propia y recuperar el respaldo: viajes, rutas, llenados y ajustes iguales que antes (2026-12-26, S23,
         probado por el usuario).
   - [ ] Elegir otro `.zip`: lo dice y no cambia nada.

   De la app de depuración, que convive con la publicada:
   - [x] Instalarla con la publicada puesta: quedan las dos, y la publicada conserva sus viajes, llenados y ajustes (2026-12-26, S23).
   - [x] En el radio simulado aparecen las dos, y "Lector OBD2 (dev)" abre la de depuración, con sus datos. Sin adaptador elegido, el aviso nombra la correcta.
   - [x] La lectura en segundo plano y su notificación, con el ID de pruebas y el simulador (2026-12-26, S23).

   Del M8 (mapa y eventos):
   - [x] El dibujo de la ruta y los eventos, con una ruta inventada, también en un viaje de 5 horas (2026-12-25, S23).
   - [ ] Viajes → **Guardar la ruta**: al encenderlo pide la ubicación. Negarla lo apaga y lo explica.
   - [x] Un recorrido real guarda la ruta y los eventos: 27.2 km y 7 acelerones (2026-12-25).
   - [ ] Un recorrido real con el teléfono bloqueado: la ruta sale completa, con la forma de las calles y los colores según la velocidad.
   - [ ] El mismo recorrido empezado desde el radio, sin abrir la app en el teléfono: ¿también guarda la ruta?
   - [ ] Un frenazo fuerte, en un lugar seguro y sin nadie detrás, aparece con su hora. Un recorrido normal no marca nada.
   - [x] En carretera a velocidad estable, a los pocos minutos dice cuánto se aparta la velocidad de la camioneta de la del GPS: 0.5 % (2026-12-25).
   - [ ] Borrar las rutas guardadas: los viajes se quedan.

### 9.5 Primera prueba con la D-Max

Todo es de lectura. **Estacionada y con el freno puesto.** Si algo no cuadra, comparte el registro y se revisa en la PC.

1. Cierra por completo cualquier otra app OBD: solo una puede usar el adaptador a la vez.
2. Conecta el adaptador. Llave en ON, motor **apagado**. Espera unos 10 s.
3. Conexión → Bluetooth clásico → Emparejados → tu adaptador → protocolo **Automático** → Conectar. Puede tardar hasta 2 min.
4. Anota la versión del adaptador, el protocolo, el voltaje y los comandos no soportados.
5. Códigos → Leer códigos. La app compara sola con lo que reporta la computadora del auto: si faltan códigos, dice "Lectura incompleta".
6. Vehículo → Leer la información. El VIN es la primera prueba de una respuesta larga.
7. En vivo → Iniciar.
8. Más → Terminal: `ATDPN`, `0100`, y `0120`, `0140`, `0160` si el anterior los anuncia.
9. **Más → Registro → Compartir**, con el VIN oculto. Hazlo antes de una lectura en vivo larga.
10. Con el motor apagado, en En vivo → Todos → Elegir qué ver, marca "Turbo" (0B); "Presión barométrica" (33) ya viene
    marcada. En la D-Max, Turbo da 33 y la barométrica unos 85 kPa: es lo esperado mientras no se confirme su escala.
11. En ralentí, en un lugar ventilado, 2 min de datos en vivo. Al dar marcha el adaptador puede reiniciarse: la app lo avisa
    y basta con tocar Reconectar.

**Qué se espera:** `ATDPN` = `A6` (CAN 11 bits, 500k), respuestas de `7E8` y 28 PIDs. Lo medido en la primera prueba está en
[`compatibility.md`](compatibility.md).

| Si el registro dice | Significa | Qué hacer |
|---|---|---|
| Nada después de `ATZ` y `ATI` | Falla el Bluetooth, no el auto | Revisar que otra app no lo use; probar los métodos 3 y 4 |
| `ATI` bien y `UNABLE TO CONNECT` | Ningún protocolo contestó | Llave en ON; conector bien metido |
| `CAN ERROR` con `ATSP6` | No hay CAN, o a otra velocidad | Probar los protocolos 5 y 4 |
| `LV RESET` o "se reinició solo" | Bajó el voltaje | Volver a conectar; revisar la batería |
| `BUS INIT: ...ERROR` | Falló K-line | Normal si el auto es CAN |
| `7E8 10 14 49 02 …` y nada más | El clon falla con respuestas largas | El VIN y las listas largas de códigos no son confiables |

Prueba de control: si no conecta, abre otra app OBD con el mismo adaptador y anota qué protocolo muestra.

## 10. Hitos sugeridos (un PR por hito)

**Estado (2026-12-25):** M1, M2 y del M5 al M8, hechos. El M2 y la reconexión del M5, **probados en la D-Max** (ver [`compatibility.md`](compatibility.md)); el
diseño y los cálculos del M5 y el M6, usados en la D-Max el 2026-12-25; falta calibrar el consumo con un llenado.
Ver [`android/README.md`](../android/README.md).

**Orden: M2 → M5 → M6 → M7 → M8.** El M3 y el M4 están en pausa. La **D-Max** es el vehículo prioritario; el Ciaz queda para después.

| Hito | Contenido | Terminado cuando |
|---|---|---|
| **M1** | Estructura (§3), `Presentation` + pruebas, Shell con las 6 pestañas, **simulador** completo | Pruebas de presentación en verde; APK que funciona con el simulador en el emulador |
| **M2** | **Bluetooth clásico** (§4.1) + permisos (§5) + emparejados/búsqueda, **solo lectura** (§2.1) y **compartir el registro** | El usuario conecta con su adaptador y la D-Max (§9.5) |
| **M3** ⏸ | **Bluetooth LE** (§4.2). En pausa: no hay adaptador BLE | Conecta con un adaptador BLE |
| **M4** ⏸ | **WiFi** con enlace a la red (§4.3). En pausa: no hay adaptador WiFi | Conecta con datos móviles activos |
| **M5** | Recordar la última conexión y conectar al abrir, **Reconectar** desde cualquier pestaña, recordar los parámetros marcados y ver solo esos al leer; al final, rediseño visual | Lista manual §9.4 completa, salvo lo que está en pausa |
| **M6** | **Dashboard en Android Auto** (§10.1) | Fase A: relojes y tarjetas propios en el radio simulado de la PC. Fase B: en el radio de la D-Max |
| **M7** | **Viajes** (ROADMAP D3), contadores de la computadora (B3) y diésel estimado (C3) | Un viaje real queda guardado completo y se consulta después |
| **M8** | **Mapa y eventos** (ROADMAP D2): frenazos y acelerones, ruta sobre una cuadrícula y velocidad contra el GPS | Un viaje real muestra su ruta con el teléfono bloqueado, y los eventos coinciden con lo que pasó |

Al terminar cada hito:

- `pwsh -File verify.ps1` sin fallas;
- actualizar `README.md` (matriz de funciones con la columna Android) y `docs/ROADMAP.md`;
- en el resumen del PR, decir qué se probó y qué no (hardware).

### 10.1 M6: dashboard en Android Auto

Investigado el 2026-12-24 y el 2026-12-25. Hecho: funciona en el radio de la D-Max desde el 2026-12-25.

**Qué es.** El tablero de la app en la pantalla del radio, con nuestro diseño y en pestañas: **Mi tablero** (relojes de RPM y velocidad y hasta seis tarjetas con mini
gráfica, que se eligen en el teléfono) y las vistas de En vivo: Manejo, Motor, Viaje y Todos. En el auto no hay terminal, búsqueda ni más ajuste que los colores.

**Lo que hay que saber antes de empezar:**

- **Dibujar exige registrarse como app de navegación.** Google solo le da una superficie libre a
  [navegación, lugares y clima](https://developer.android.com/training/cars/apps/library/draw-maps): categoría `NAVIGATION`, `NavigationTemplate` y los
  permisos `NAVIGATION_TEMPLATES` y `ACCESS_SURFACE`. Google pone encima una barra con unos pocos botones; el resto es nuestro.
- Consecuencias: **no se puede publicar en la tienda**, y **mientras está abierta no hay Google Maps ni Waze** en el radio, porque solo cabe una app de
  navegación a la vez.
- Es viable: [OBD Dash](https://github.com/bilalhq/OBD-Dash) también se registra así para dibujar su propia pantalla. **No tiene licencia: no se copia su
  código.**
- **"Orígenes desconocidos" [no cubre](https://developer.android.com/training/cars/testing) este tipo de apps** en un auto real: Android Auto revisa quién
  la instaló. Dos caminos, en este orden:
  1. [KingInstaller](https://github.com/fcaronte/KingInstaller) (GPL-3.0), que la instala como si viniera de Google Play. Su autor dice que sirve en Samsung
     con Android 16. No es oficial, puede dejar de funcionar y hay que usarlo en cada versión. El usuario ya lo tiene en
     el teléfono, le funcionó con OBD Dash y es la vía elegida (2026-12-25). Así se
     instaló la 0.6.0, y el teléfono la registra como de Google Play y el radio de la D-Max la abre. Cada APK que entre por adb hay que volver a
     instalarlo con él: `adb` borra ese registro.
  2. La pista de **prueba interna** de Google Play, sin revisión: cuenta de US$25 una vez, que **solo puede abrir el usuario**.
- El **Desktop Head Unit (DHU)**, el radio simulado de Google para la PC, no hace esa revisión: que funcione ahí no garantiza el auto.
- El radio de la D-Max es genérico, tiene Android Auto y duplicar pantalla, y **no** permite instalar apps.

**Fase A: en la PC, sin auto ni cuenta.** Vista el 2026-12-25 en el DHU con un Galaxy S23 y la D-Max simulada: abre sin tocar el teléfono, lee, cambia
las tarjetas al momento, de día y de noche, en 800 × 480, en 1280 × 720 y en pantalla dividida con la música. Leyó 12 minutos seguidos sin cortes, los
primeros 5 con el teléfono bloqueado; faltan los 10 completos con él bloqueado.

- `CarAppService` y una pantalla que dibuja en la superficie. El dibujo de los relojes se comparte con `GaugeView`, en horizontal y dentro del área visible
  que indica el radio; de día y de noche según el auto, o fijo si el usuario lo elige.
- Solo se redibuja si cambió un dato o la aguja sigue en camino. Letra y toques grandes: es para verlo de reojo.
- Las pestañas y el botón de los colores son parte del dibujo, porque las de Android Auto no se combinan con uno propio. El toque llega por
  `ISurfaceCallback.OnClick`. Caben seis tarjetas a la vez; si hay más, van en páginas. Solo se lee lo que se está viendo.
- Solo lectura (§2.1): los mismos PIDs que la app ya consulta, sin comandos nuevos.
- Una sola lectura en vivo, compartida con el teléfono: el bucle sale de `LiveDataViewModel` a un servicio de presentación con pruebas, porque el
  adaptador atiende un comando a la vez.
- Servicio en primer plano `connectedDevice`, que arranca al empezar la lectura en vivo, desde el teléfono o desde el auto. Si Android no lo permite, se lee
  igual.
- Con el simulador, el radio dice todo el tiempo que los números no son del vehículo.
- Sin conexión o con datos viejos se dice, nunca se deja un número congelado. La excepción no depende de la app: si Android la mata, el radio conserva el
  último cuadro. A veces avisa al tocar la pantalla; otras, la vuelve a levantar solo, y entonces la superficie se queda con el proceso muerto y no se puede
  dibujar (`BufferQueueProducer: already connected`). A los 3 segundos la app lo dice en el radio, con un botón Salir; al abrirla de nuevo vuelve.
- El texto se dibuja directo con Android (`TextDrawing`) y el fondo se guarda entre cuadros. Con el texto de MAUI, la app usaba el 92 % de un núcleo del S23; así,
  el 43 %, y la mayor parte es el simulador.
- Paquete `Xamarin.AndroidX.Car.App.App` 1.7.0.1 (MIT), que pide las mismas versiones de AndroidX que MAUI 10.0.110. La 1.8.0 de Google trae un arreglo de seguridad que aún no tiene paquete .NET: actualizar cuando salga.
- El SDK de Android a veces empaca sin `car-app-api.level`, y el radio dice que la app no responde. El proyecto empaca siempre desde cero y `verify.ps1`
  revisa que el archivo esté.
- El paquete y el DHU ya están en `C:\Tools` (aprobados y verificados el 2026-12-25).

Terminada cuando, en el DHU con la D-Max simulada, los relojes y las tarjetas elegidas se actualizan 10 minutos con el teléfono bloqueado; al
desconectar se ve el estado; una prueba confirma que solo se envían consultas permitidas; y `verify.ps1` pasa.

**Fase B: en el radio de la D-Max.** Primero estacionado y después con un acompañante, nunca el conductor. Terminada cuando el tablero muestra los datos de
la camioneta.

**Fuera del hito:** borrar códigos, Android Automotive y publicar en la tienda.

## 11. Trampas conocidas

- `System.IO.Ports` **no** existe en Android. Por eso `SerialPortTransport` vive en el proyecto de escritorio y no
  en el núcleo: no lo devuelvas al núcleo.
- No llames a `BluetoothSocket.Connect()`, a la búsqueda ni a lecturas bloqueantes en el hilo de la interfaz.
- Los clones Bluetooth clásico a veces solo conectan con el **método de canal 1** (§4.1): no lo quites.
- `ATZ` tarda hasta 1–2 s en algunos clones: el núcleo ya lo tolera; no acortes los timeouts de `ObdClient`.
- Android puede matar la app en segundo plano. Durante la lectura en vivo la mantiene el servicio en primer plano `LiveReadingService`
  (`FOREGROUND_SERVICE_CONNECTED_DEVICE`), además de la pantalla encendida.
- Android cierra la app si ese servicio se detiene antes de mostrar su notificación, y si falla `UnlockCanvasAndPost` sin que nadie lo atrape.
- La búsqueda profunda puede tardar ~3 min: muestra el progreso y deja **Cancelar** siempre visible.
- Con "ñ" o acentos en la ruta del repo, `aapt2` no puede empacar las fuentes (error `APT2265`). `android/Directory.Build.props` manda los
  archivos intermedios de la app a `C:\Tools\_build`; el APK sigue quedando en `bin/`.
- Un error de XAML puede compilar sin avisos y cerrar la app al abrir: no quites `MauiXamlInflator=SourceGen` del proyecto.
- No uses `Permissions.Bluetooth` de MAUI: con targetSdk 36 no pide nada en Android 11 o anterior.
- `Java.IO.IOException` no deriva de `System.IO.IOException`: los errores de `BluetoothSocket.Connect()` se atrapan como
  `Exception`.
- Los avisos de la búsqueda Bluetooth necesitan un receptor **exportado**: no los manda el proceso del sistema.
- No canceles una consulta a medias: el adaptador sigue contestando. El núcleo se recupera (spec §2), pero cuesta 1 s o más.
