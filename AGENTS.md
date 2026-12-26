# AGENTS.md: instrucciones para agentes de código (Claude Code, Codex, etc.)

Este repo es un **lector OBD-II con tres implementaciones que deben comportarse igual**:

| Carpeta | Plataforma | Tecnología | Estado |
|---|---|---|---|
| `pc/` | Windows | C# / .NET 10. Núcleo `ObdReader.Core` + app WPF `ObdReader.Desktop` | Funcional |
| `android/` | Android | .NET MAUI (`net10.0-android`), **reutiliza `pc/src/ObdReader.Core`** | En uso en una D-Max: Bluetooth clásico, solo lectura, Android Auto, viajes y ruta (0.9.0). Ver [`docs/ANDROID.md`](docs/ANDROID.md) §10 |
| `arduino/ObdReader/` | Arduino UNO R4 WiFi | Librería C++17 (núcleo portable en `src/obd/`) | Funcional |
| `spec/` | — | Contrato compartido: comportamiento, tablas y vectores de prueba | — |

Lee también:

- [`spec/PROTOCOL.md`](spec/PROTOCOL.md): el contrato, lo que el código debe hacer;
- [`docs/ROADMAP.md`](docs/ROADMAP.md): funciones pendientes y decisiones tomadas;
- [`docs/ARDUINO-PANTALLA.md`](docs/ARDUINO-PANTALLA.md): si la tarea es el tablero con Arduino y pantalla.

---

## Reglas que no se negocian

1. **Paridad por contrato.** La lógica OBD (protocolo ELM327, parseo, códigos, PIDs, VIN, monitores, búsqueda
   profunda) vive en un solo lugar por lenguaje:
   - C#: `pc/src/ObdReader.Core`, que **también usa Android**;
   - C++: `arduino/ObdReader/src/obd`.

   Una función nueva se considera terminada cuando:
   1. está descrita en `spec/PROTOCOL.md`;
   2. tiene casos en `spec/test-vectors/` (o en una tabla de `spec/*.csv`);
   3. pasa en **ambas** suites: C# (`pc/tests`) y C++ (`arduino/ObdReader/tests/host`).
2. **Las apps (WPF, MAUI, sketches) no contienen lógica OBD.** Solo interfaz, permisos y transportes de su
   plataforma. Si la app necesita lógica nueva, va al núcleo, con vectores.
3. **Tablas generadas.** `spec/*.csv` es la fuente de verdad. No se editan a mano estos archivos:
   - `pc/src/ObdReader.Core/Generated/SpecTables.g.cs`;
   - `arduino/ObdReader/src/obd/SpecTables.cpp`.

   Se regeneran con `pwsh -File spec/generate.ps1` y se commitean.
4. **Nada copiado de otras apps.** El proyecto estudió la app comercial *Car Scanner ELM OBD2* como referencia de
   comportamiento con adaptadores clon. No se copia el código, las bases de datos (perfiles, codificaciones,
   descripciones), los textos ni la interfaz de ninguna app, y no se documenta aquí cómo están hechas por dentro. Las
   fuentes válidas son:
   - estándares públicos (SAE J1979, ISO 15031/15765/14229/14230, hoja de datos del ELM327);
   - pruebas en vehículos propios;
   - proyectos y datos con licencia compatible con la GPLv3, citados con su enlace.
5. **Escribir en una ECU es peligroso.** El código solo **lee**. La única excepción es borrar códigos (modo 04) con
   confirmación, en la PC y el Arduino.
   - **La app Android es de solo lectura con un vehículo real**, sin excepciones (decisión del usuario, 2026-12-24). El candado
     es la lista de lo permitido de spec §2b, en el núcleo. No lo quites, no lo rodees y no agregues un ajuste para apagarlo.
     Para permitir un comando nuevo: primero su caso en `spec/test-vectors/read_only.txt`, y solo si no cambia nada en el auto.
   - No agregues servicios que escriban (UDS `2E`, `2F`, `31`, `3B`, codificación, actuadores) sin una tarea explícita y sin
     seguir la Fase F de `docs/ROADMAP.md`.
6. **Privacidad.** El repo es para todo público. El VIN, la ubicación, la dirección del adaptador, las horas de sus
   viajes, el kilometraje del tablero y los gastos del usuario son datos personales: en vectores, pruebas, capturas y
   documentos van inventados.
7. **Licencia.** Todo el repo es GPL-3.0 (`LICENSE`). Lo que se agregue debe poder distribuirse con ella.

## Convenciones

- **Idioma.** Interfaz, mensajes al usuario, comentarios y documentación en **español**. Identificadores de código
  (clases, métodos, variables) en **inglés**.
- **C#:**
  - `Nullable` y `ImplicitUsings` habilitados, 0 warnings;
  - `ConfigureAwait(false)` en el núcleo;
  - APIs `async` con `CancellationToken`.
- **C++ (Arduino):**
  - C++17 sin excepciones ni RTTI (lo exige el core Renesas);
  - sin `new` ni STL en `src/obd/` (memoria fija, ver `ObdConfig.h`);
  - el núcleo **no** incluye `Arduino.h`; los transportes son header-only en `src/`.
- **Dependencias.**
  - En PC y Android se permiten paquetes NuGet con licencia compatible con la GPLv3 (MIT, Apache-2.0, BSD). Anota cada uno en el
    README de su carpeta con versión y licencia.
  - El núcleo `ObdReader.Core` (net10.0) **no** debe depender de nada específico de una plataforma.
- **Commits:** en inglés, en modo imperativo (`Add …`, `Fix …`). Un tema por commit.

## Estructura

```
CHANGELOG.md              qué trae cada versión de la app Android; de ahí salen las notas de cada Release
LICENSE                   GPL-3.0 (copia en arduino/ObdReader/, que se distribuye aparte)
spec/                     PROTOCOL.md, *.csv (tablas), test-vectors/*.txt, generate.ps1
pc/
  ObdReader.slnx
  src/ObdReader.Core/     núcleo compartido PC + Android (net10.0, sin dependencias de plataforma)
    Elm/                  Elm327Connection (diálogo ELM327), ObdProtocols (protocolos y variantes)
    Obd/                  ObdClient, ResponseParser, ObdDecoders, PidDefinitions, Dtc, MonitorStatus
    Transports/           IObdTransport, TcpTransport, SimulatorTransport
    Simulation/           Elm327Simulator (vehículo simulado, incluye K-line difícil)
    Generated/            SpecTables.g.cs (generado)
  src/ObdReader.Desktop/  WPF; Transports/ SerialPortTransport (COM/BT clásico), BleTransport (WinRT)
  tests/ObdReader.Core.Tests/   xUnit: vectores compartidos + escenarios con simulador
  tools/ui-smoke-test.ps1       prueba de UI con UI Automation (solo Windows)
android/                  ver android/README.md y docs/ANDROID.md
  ObdReader.Android.slnx
  ObdReader.Android/                    app MAUI: páginas XAML y servicios de la plataforma, sin lógica
  ObdReader.Mobile.Presentation/        ViewModels, sesión, transporte SPP e interfaces (net10.0, sin MAUI)
  ObdReader.Mobile.Presentation.Tests/  xUnit: ViewModels contra el simulador, corre en Linux
arduino/
  build.ps1               compila todos los ejemplos para UNO R4 WiFi
  ObdReader/              librería: src/obd/ (núcleo), src/*.h (transportes), examples/, tests/host/
docs/                     ROADMAP.md, ANDROID.md (brief de la app), ANDROID-DEBUG.md (adb inalámbrico), ARDUINO-PANTALLA.md (tablero con
                          Arduino), img/ (capturas de la portada: siempre con el simulador y datos inventados)
verify.ps1                verificación completa (Windows y Linux)
.github/workflows/        la misma verificación en GitHub, con cada pull request y cada cambio en main
tools/setup-linux.sh      instalación del entorno Linux (sesiones en la nube, CI)
tools/android-debug.ps1   instalar, abrir, logs y capturas de la app en un teléfono por adb inalámbrico
tools/telemetry.ps1       comprueba que el APK no envíe datos de uso (ONNX Runtime); lo usan verify.ps1 y android-release.ps1
tools/android-release.ps1 el APK para publicar, firmado con la llave propia. La contraseña la escribe el dueño: un agente no la pide ni la maneja
```

## Cómo compilar y probar

Requisitos: **PowerShell 7** (`pwsh`) en Windows y Linux. Los scripts buscan las herramientas en variables de
entorno, luego en el `PATH` y, por último, en `C:\Tools\…` (el equipo del desarrollador).

| Variable | Para qué |
|---|---|
| `DOTNET` | ruta a `dotnet` con SDK 10 |
| `CXX` | compilador C++ para las pruebas del host (`g++`/`clang++`) |
| `ARDUINO_CLI`, `ARDUINO_CLI_CONFIG` | compilación de los ejemplos para la placa |
| `OBD_BUILD_DIR` | carpeta temporal de compilación de las pruebas C++ |

```bash
pwsh -File verify.ps1                         # todo; omite los pasos sin herramienta (-Strict los vuelve error)
pwsh -File spec/generate.ps1                  # después de editar spec/*.csv
dotnet test pc/tests/ObdReader.Core.Tests     # solo C# (funciona en Linux)
pwsh -File arduino/ObdReader/tests/host/run-tests.ps1   # solo C++ (g++ en Linux)
dotnet test android/ObdReader.Mobile.Presentation.Tests     # ViewModels de la app Android (funciona en Linux)
dotnet build android/ObdReader.Android -f net10.0-android   # app Android (necesita el workload maui-android)
```

En Linux **no** compila la app WPF (`pc/src/ObdReader.Desktop`): es normal y `verify.ps1` la omite.

## Definición de "terminado" para cualquier tarea

- [ ] `pwsh -File verify.ps1` sin fallas en tu entorno (los pasos omitidos por falta de herramienta se reportan
      en el resumen de la tarea).
- [ ] Si cambió el comportamiento: `spec/PROTOCOL.md` actualizado y vectores nuevos que pasan en C# y C++.
- [ ] Si cambió una tabla: `spec/generate.ps1` ejecutado y archivos generados commiteados.
- [ ] Documentación actualizada (README de la carpeta y, si aplica, `docs/ROADMAP.md`).
- [ ] Sin secretos ni datos personales en el commit (llaves, `local.properties`, VIN, horas, km o gastos reales).
- [ ] Lo que no se pudo probar (hardware, teléfono, vehículo) queda dicho explícitamente en el resumen.
