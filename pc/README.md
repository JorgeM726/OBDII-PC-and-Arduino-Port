# Lector OBD2 – aplicación de PC

Aplicación de escritorio para Windows (C# / .NET 10 / WPF) que se conecta a adaptadores **ELM327**
(Bluetooth clásico, **Bluetooth LE**, WiFi o USB),
incluidos los clones baratos, y lee el diagnóstico OBD-II de un vehículo.

## Funciones (v0.1)

| Pestaña | Qué hace |
|---|---|
| **Conexión** | Bluetooth clásico o USB (puerto COM), **Bluetooth LE** (mismo transporte que el Arduino), WiFi (TCP) o simulador. Opción **Búsqueda profunda** (25 variantes K-line/CAN para vehículos que no conectan, p. ej. Suzuki) y variantes forzables desde la lista de protocolos; botón Cancelar. Reinicia el adaptador, lo configura y **detecta el protocolo** automáticamente: primero `ATSP0` y, si el clon falla, prueba uno por uno en este orden: CAN, KWP, ISO 9141, J1850. Muestra la versión del adaptador, el voltaje y los comandos AT que no soporta. |
| **Códigos de falla** | Lee códigos **confirmados** (modo 03), **pendientes** (07) y **permanentes** (0A) de todas las ECU que respondan. Los **borra** (modo 04) previa confirmación. |
| **Datos en vivo** | Consulta qué PIDs soporta el vehículo (0100, 0120, …) y los lee en bucle: RPM, velocidad, temperaturas, cargas, ajustes de combustible, sensores O2, etc. (~60 PIDs estándar decodificados). |
| **Vehículo** | **VIN** (modo 09), estado de la **luz MIL** y **monitores de readiness**, y **freeze frame** (modo 02). |
| **Terminal** | Envía comandos directos al adaptador (`ATI`, `ATRV`, `010C`, …). |
| **Registro** | Todo el tráfico con el adaptador, con marca de tiempo. Se puede guardar en .txt. |

## Requisitos

- Windows 10/11.
- .NET 10 SDK y PowerShell 7 (`pwsh`).

## Cómo ejecutarlo

```powershell
pwsh -File run.ps1
```

O manualmente:

```powershell
dotnet run --project src\ObdReader.Desktop -c Release
```

Pruebas:

```powershell
dotnet test ObdReader.slnx                       # incluye los vectores compartidos de ../spec
pwsh -File tools\ui-smoke-test.ps1               # prueba la interfaz con el simulador
pwsh -File tools\ui-smoke-test.ps1 -DeepSearch   # ídem, con el vehículo K-line difícil y la búsqueda profunda
```

## Conectar un adaptador Bluetooth clásico

1. Conecta el adaptador al puerto OBD del auto y pon la llave en **ON** (o arranca el motor).
2. En Windows: **Configuración → Bluetooth y dispositivos → Agregar dispositivo**. El adaptador suele
   llamarse `OBDII`, `OBD2` o `V-LINK`; el PIN habitual es `1234` o `0000`.
3. Windows crea **dos puertos COM**. El que sirve es el **saliente**: lo ves en *Más opciones de Bluetooth
   → Puertos COM*.
4. En la app: *Bluetooth o USB (puerto COM)*, elige ese puerto y pulsa **Conectar**. La velocidad se ignora en Bluetooth.

Si no conecta: prueba el otro puerto COM, quita y vuelve a emparejar el adaptador, y revisa la pestaña **Registro**.

## Arquitectura

```
src/ObdReader.Core          Librería sin interfaz (reutilizable)
  Transports/               Canal de bytes multiplataforma: TcpTransport, SimulatorTransport (el núcleo también lo usa Android)
  Elm/Elm327Connection      Protocolo ELM327: comando + '\r', lectura hasta '>', half-duplex
  Elm/ObdProtocols          Protocolos 0-9, orden de búsqueda, ATDPN
  Obd/ResponseParser        Cabeceras CAN11/CAN29/J1850/KWP y reensamblado ISO-TP
  Obd/ObdClient             Conexión, detección de protocolo y servicios OBD (01, 02, 03, 04, 07, 09, 0A)
  Obd/PidDefinitions        Fórmulas SAE J1979 del modo 01
  Obd/Dtc, MonitorStatus    Decodificación de códigos y monitores de readiness
  Simulation/Elm327Simulator  ELM327 + auto CAN simulado, para pruebas sin hardware
src/ObdReader.Desktop       Interfaz WPF en español + transportes de Windows: SerialPortTransport (COM / BT clásico), BleTransport (WinRT)
tests/ObdReader.Core.Tests  Pruebas xUnit: decodificación, parser y flujos completos contra el simulador
tools/ui-smoke-test.ps1     Prueba de la interfaz real con UI Automation + simulador
```

## Descripciones de códigos

Trae descripciones en español para ~60 códigos genéricos comunes. Los demás muestran su categoría
estándar (sistema, genérico o de fabricante, subsistema). Para agregar más, crea
`dtc-descriptions.csv` junto a `ObdReader.exe` con líneas `P0123;Descripción`.

## Origen

Implementación propia basada en estándares públicos: SAE J1979 / ISO 15031-5 (servicios OBD),
ISO 15031-6 (formato de DTC), ISO 15765-4 (CAN e ISO-TP) y los comandos AT documentados del ELM327.
También se estudió la app comercial *Car Scanner ELM OBD2* como referencia de cómo comportarse con
adaptadores clon; no se copió su código, sus textos ni sus bases de datos.

## Dependencias

| Paquete | Versión | Licencia | Dónde |
|---|---|---|---|
| System.IO.Ports | 10.0.0 | MIT | App |
| .NET 10 y WPF | los del SDK | MIT; los binarios para Windows traen partes con licencia de Microsoft | Todo |
| Microsoft.Windows.SDK.NET.Ref (Bluetooth LE) | 10.0.19041 | Términos del Windows SDK, de Microsoft | App |
| xunit, xunit.runner.visualstudio | 2.9.2, 2.8.2 | Apache-2.0 | Solo pruebas |
| Microsoft.NET.Test.Sdk | 17.12.0 | MIT | Solo pruebas |

El proyecto es [GPL-3.0](../LICENSE). Hoy solo se publica el código. Antes de repartir un `.exe` hay que revisar que esas partes de Microsoft se puedan distribuir con él.

## Siguientes fases posibles

- Lectura de módulos adicionales (ABS, airbag, transmisión) por UDS `19 02` / KWP `18`, ECU por ECU.
- Gráficas de datos en vivo y grabación a CSV.
- Ejecutable autocontenido (`dotnet publish -r win-x64 --self-contained`).
