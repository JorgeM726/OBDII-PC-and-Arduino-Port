# Vectores de prueba compartidos

Las dos suites de pruebas leen estos archivos:

- C#: `pc/tests/ObdReader.Core.Tests/SharedVectorTests.cs`
- C++: `arduino/ObdReader/tests/host/test_main.cpp`

Formato:

- Una línea por caso, con los campos separados por ` | `.
- Las líneas vacías y las que empiezan con `#` se ignoran.
- Cuando un campo es una lista de líneas del adaptador, las líneas se separan con ` / `.
- `-` significa "resultado vacío".

| Archivo | Campos |
|---|---|
| `dtc_decode.txt` | bytes hex · código |
| `dtc_describe.txt` | código · descripción exacta |
| `pid_decode.txt` | PID hex · datos hex · `value:N`, `text:...` o `none` |
| `parse.txt` | familia · líneas · mensajes `ECU=PAYLOAD` separados por ` ; ` |
| `clean.txt` | comando · respuesta cruda (admite `\r` `\n` `\0`) · líneas limpias |
| `dtc_response.txt` | familia · servicio hex · líneas · `CODIGO@ECU` separados por `, ` |
| `vin_response.txt` | familia · líneas · VIN |
| `monitor.txt` | 4 bytes hex · `MIL=0/1 COUNT=n CI=0/1` · `AVAILABLE=…` · `INCOMPLETE=…` |
| `dpn.txt` | respuesta de ATDPN · número de protocolo |
| `read_only.txt` | comando (admite `\r` `\n`) · `SI`/`NO`: se puede enviar en modo de solo lectura en cualquier momento · `SI`/`NO`: lo puede enviar el núcleo por su cuenta |
| `fuel_diesel.txt` | RPM · carga % · mm³ a plena carga · calibración · L/h |
| `km_per_gallon.txt` | km/h · L/h · km por galón |
| `fuel_calibration.txt` | litros cargados · litros estimados · calibración |
| `fuel_log.txt` | capacidad · calibración inicial · llenados `odómetro,litros,T/P,km medidos,L medidos` separados por ` / ` · medido ahora · tanques que calibraron · calibración · margen · km por litro · quedan L mín. · máx. · autonomía km mín. · máx. |
| `shift.txt` | lecturas `segundos,RPM,carga,marcha[,°C]` separadas por ` / ` · flecha tras cada una: `S`, `B` o `-` |
| `harsh_events.txt` | lecturas `segundos,km/h` separadas por ` / ` · sucesos `F`/`A`,inicio,pico,antes,después separados por ` / ` |
| `speed_check.txt` | lecturas `segundos,km/h del vehículo,km/h del GPS` separadas por ` / ` · cuántas sirvieron · GPS ÷ vehículo |
| `maintenance.txt` | cada cuántos km · km desde la última vez · cada cuántos días · días desde la última vez · progreso · km que faltan · días que faltan · `BIEN`/`PRONTO`/`TOCA` |
| `trip.txt` | lecturas `segundos,RPM,km/h,L/h` separadas por ` / ` · km · L · segundos encendido · en ralentí · velocidad máxima · RPM máximas · km por galón |
| `gear.txt` | RPM por km/h aprendidas · lecturas `segundos,RPM,km/h` · marcha tras cada lectura · aprendido al final |

Familias: `can11`, `can29`, `kwp`, `j1850`.

Para agregar un caso, agrégalo aquí. Las dos suites lo recogen automáticamente.
