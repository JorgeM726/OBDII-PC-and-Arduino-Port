# Depurar la app Android en el teléfono (adb inalámbrico, Samsung Galaxy S23)

Con esto, una sesión de Claude Code **en la PC** (app de escritorio o terminal) puede instalar la app en el
teléfono, abrirla, leer sus logs en vivo y tomar capturas de pantalla, sin cable. Puedes seguir y dirigir esa sesión
desde el teléfono con **Remote Control**.

> Una sesión **en la nube** (iniciada desde la app de Claude) no puede ver el teléfono: compila el APK y tú lo
> instalas. Este flujo es para sesiones locales en la PC.

Todo se hace con [`tools/android-debug.ps1`](../tools/android-debug.ps1). En la PC de desarrollo, `adb` ya está en
`C:\Tools\android\platform-tools`. En otra PC, descarga *Android SDK Platform-Tools* de developer.android.com y
define `$env:ADB`, o agrégalo al `PATH`.

> **Hay dos apps en el teléfono, y conviven.** La **publicada** (`io.github.jorgem726.obdreader`, "Lector OBD2") tiene los viajes, llenados y ajustes
> reales. La de **depuración** (`io.github.jorgem726.obdreader.dev`, "Lector OBD2 (dev)") es la que instala este script, con sus propios datos.
> **Nunca desinstales la publicada ni borres sus datos** para resolver un problema de instalación: sin un respaldo no se recuperan. El script se niega a
> hacerlo.

---

## 1. Preparar el S23 (una sola vez)

1. **Activar las opciones de desarrollador:** Ajustes → *Acerca del teléfono* → *Información de software* → toca
   **Número de compilación** 7 veces y pon tu PIN.
2. **Apagar el Bloqueador automático** (*Auto Blocker*, One UI 6 en adelante): Ajustes → *Seguridad y privacidad* →
   *Bloqueador automático* → **desactivado**. Si está activo, bloquea la instalación de apps por adb.
3. **Activar la depuración inalámbrica:** Ajustes → *Opciones de desarrollador* → **Depuración inalámbrica** →
   activar. El teléfono debe estar en una **red WiFi**, la misma que la PC. Acepta *Permitir siempre en esta red*.
4. **Vincular la PC:** dentro de *Depuración inalámbrica* toca **Vincular dispositivo con código de vinculación**.
   Aparecen un **código de 6 dígitos** y una **IP:puerto de vinculación**. En la PC:

   ```powershell
   pwsh tools/android-debug.ps1 pair 192.168.1.23:37123 482915
   ```

   El código caduca en unos segundos: córrelo con la ventana abierta en el teléfono.
   El puerto de vinculación **no** es el de conexión.

La primera vez, Windows puede preguntar si permite a `adb` en redes privadas: **Permitir**. Si no, la búsqueda
automática (mDNS) no encuentra el teléfono y hay que darle la dirección a mano.

## 2. Conectar (cada sesión)

```powershell
pwsh tools/android-debug.ps1 connect                    # busca el teléfono en la red
pwsh tools/android-debug.ps1 connect 192.168.1.23:41235 # o la "Dirección IP y puerto" de Depuración inalámbrica
pwsh tools/android-debug.ps1 status                     # modelo, Android, One UI, app instalada y versión
```

El **puerto de conexión cambia** cada vez que se reactiva la depuración inalámbrica, se cambia de red o se reinicia
el teléfono. `connect` sin dirección lo encuentra solo. La dirección queda en `.adb-device`, ignorado por git.

## 3. Ciclo de depuración

| Comando | Qué hace |
|---|---|
| `run -Seconds 90` | Instala el último APK (lo compila si hace falta), limpia el log, abre la app y captura 90 s de log |
| `install -Apk ruta\app-Signed.apk` | Instala un APK **de depuración** hecho en otro lado (por ejemplo, en una sesión en la nube). El publicado lo rechaza: ese va con KingInstaller ([`ANDROID.md`](ANDROID.md) §10.1) |
| `install -GrantPermissions` | Instala concediendo todos los permisos (para probar sin los diálogos) |
| `launch` / `stop` | Abre o detiene la app |
| `logs -Seconds 60` | Captura 60 s del log de la app (sigue al proceso de la app) |
| `logs -Dump` | Vuelca el log actual y termina (si la app ya se cerró, muestra los errores del runtime y de .NET) |
| `screenshot` | Captura de pantalla en `.debug/screenshots/` |
| `clear` | Borra los datos de la app de depuración, como recién instalada |
| `uninstall` / `disconnect` | Desinstala la app de depuración / se desconecta |

Logs y capturas quedan en `.debug/` (ignorado por git).

Para ver el log de la app publicada, sin cambiarla: `logs -Dump -Package io.github.jorgem726.obdreader`.

> **Privacidad:** el log puede contener el VIN. Enmascáralo antes de compartirlo o de convertirlo en vectores.

**Para sesiones de Claude Code:**

- usa siempre `-Seconds` o `-Dump` (sin ellos el log sigue hasta Ctrl+C y la sesión se queda esperando);
- las capturas son PNG que puedes abrir con Read para ver la pantalla.

Ejemplo de petición a la sesión:

> "Voy a conectar el adaptador al Ciaz. Corre `pwsh tools/android-debug.ps1 run -Seconds 180`, yo elijo
> Bluetooth clásico + Búsqueda profunda en el teléfono, y después revisa el log y la captura."

## 4. En el auto

**Cierra por completo la app que no vas a usar.** El adaptador atiende a una sola, y las dos intentan conectarse al abrirlas. Lo que se grabe con la de
depuración no aparece en la publicada.

Hacen falta el teléfono y la laptop en la **misma red WiFi**. En el auto no hay red, así que:

- **Laptop como punto de acceso:** Windows → Ajustes → *Red e internet* → **Zona con cobertura inalámbrica móvil**
  → activar. Conecta el S23 a esa red y vuelve a correr `connect`.
- **No sirve** el punto de acceso del propio teléfono: la depuración inalámbrica exige que el teléfono sea
  *cliente* de una red WiFi.

| Adaptador ELM327 | ¿adb inalámbrico? |
|---|---|
| **Bluetooth clásico** (tu adaptador actual) o **BLE** | ✅ El WiFi del teléfono queda libre para adb |
| **WiFi** | ❌ El WiFi del teléfono queda conectado al adaptador. Usa cable USB: *Opciones de desarrollador* → *Depuración USB*. El mismo script funciona con cable: si hay un solo teléfono conectado, lo usa |

## 5. Problemas comunes

| Síntoma | Solución |
|---|---|
| `connect` no encuentra el teléfono | Misma red WiFi; permitir `adb` en el firewall de Windows; o pasar la dirección a mano |
| "No está disponible (offline)" | La depuración inalámbrica se apagó (cambio de red o reinicio): reactívala y corre `connect` |
| La instalación falla | Bloqueador automático activo (§1.2). Si dice `INSTALL_FAILED_UPDATE_INCOMPATIBLE`, la app de **depuración** instalada viene de otra PC, con otra firma: `uninstall` quita solo esa, con sus datos de prueba, y se instala de nuevo. **La publicada no se desinstala** |
| La captura sale vacía | La pantalla estaba bloqueada o apagada |
| Pide vincular de nuevo | Se revocaron las autorizaciones (*Opciones de desarrollador → Revocar autorizaciones*): repite §1.4 |
| Usas la app de Claude en el mismo S23 para dirigir la sesión | Funciona, pero `screenshot` captura lo que esté en pantalla: cambia a la app OBD antes de pedir la captura |

## 6. Compilar el APK en esta PC (opcional)

`run` e `install` compilan si no hay un APK o si el código es más nuevo; con `-Build` compilan siempre. Hace falta, una vez (~1.5 GB de descarga):

```powershell
C:\Tools\dotnet\dotnet.exe workload install maui-android
# JDK 17 (por ejemplo, Microsoft Build of OpenJDK, zip en C:\Tools\jdk-17) y luego:
C:\Tools\dotnet\dotnet.exe build android/ObdReader.Android -t:InstallAndroidDependencies -f net10.0-android `
  -p:AndroidSdkDirectory=C:\Tools\android -p:JavaSdkDirectory=C:\Tools\jdk-17 -p:AcceptAndroidSDKLicenses=True
```

`android/Directory.Build.props` encuentra solo `C:\Tools\jdk-17` y `C:\Tools\android`, y usa `C:\Tools\nuget` como caché de
NuGet si esa carpeta existe.

Usa rutas en `C:\Tools` (sin la "ñ" del perfil de usuario) para evitar problemas del toolchain. Si no quieres
instalarlo, descarga el APK que genere la sesión en la nube y usa `install -Apk`.

No instales con `dotnet build -t:Install -c Release`: esa versión lleva el ID de la app publicada y la firma de desarrollo.

## 7. Android Auto en la PC (Desktop Head Unit)

El radio simulado de Google (*Desktop Head Unit*, DHU 2.0) está en `C:\Tools\android\extras\google\auto`. En otra PC se instala con
`sdkmanager "extras;google;auto"`. Usa el Android Auto real del teléfono.

**Una sola vez, en el S23:**

1. Ajustes → busca **Android Auto** → baja hasta **Versión** y tócala 10 veces → acepta el modo de desarrollador.
2. En esa misma pantalla, menú **⋮** → *Configuración de desarrollador* → activa **Orígenes desconocidos**.

**Cada vez:**

1. `pwsh tools/android-debug.ps1 connect`
2. En Android Auto: menú **⋮** → **Iniciar servidor de la unidad principal**. El teléfono debe quedar desbloqueado mientras conecta.
3. `pwsh tools/android-debug.ps1 car`
4. En la ventana del radio, abre el menú de apps y elige **Lector OBD2 (dev)**, la del mapache. En el menú el nombre sale cortado.

- La primera vez, Android Auto pide permisos en el teléfono.
- Si el radio se cierra al conectar, corre `car` otra vez. Si se queda en negro, detén e inicia de nuevo el servidor en el teléfono: atiende una sola conexión, y una
  prueba del puerto 5277 desde la PC basta para dejarlo ocupado.
- Al instalar otra versión con el radio abierto sale "detectó un error inesperado" o "no responde": da Salir y ábrela de nuevo.
- Para probar otra pantalla, abre el DHU con otro archivo de su carpeta `config` (`--config=config\default_720p.ini`).
- Las teclas `d` y `n` del DHU cambian entre día y noche, si en Más → Auto los colores están en "Según el radio".
- El DHU **no** revisa quién instaló la app; un radio de verdad, sí (`ANDROID.md` §10.1).
