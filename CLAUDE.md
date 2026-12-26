@AGENTS.md

## Notas para Claude Code

- **Reglas, estructura y cómo probar:** todo está en `AGENTS.md` (importado arriba).
- **Equipo del desarrollador (Windows):** las herramientas viven en `C:\Tools`:

  | Herramienta | Ruta |
  |---|---|
  | .NET 10 SDK | `C:\Tools\dotnet` |
  | arduino-cli + core | `C:\Tools\arduino` |
  | clang++ para las pruebas C++ | `C:\Tools\llvm-mingw` |
  | Workload `maui-android` | dentro de `C:\Tools\dotnet` |
  | JDK 17 | `C:\Tools\jdk-17` |
  | Android SDK y adb | `C:\Tools\android` |
  | Caché de NuGet de `android/` | `C:\Tools\nuget` |

  Los scripts y `android/Directory.Build.props` las encuentran solos. El `dotnet` del `PATH` de ese equipo es **solo el runtime** (sin SDK): usa
  `C:\Tools\dotnet\dotnet.exe` o deja que `verify.ps1` lo resuelva.
- **La ruta del repo en ese equipo contiene "ñ"**. Algunos toolchains fallan con ella. Por eso las
  pruebas C++ compilan en `C:\Tools\_build`. Para herramientas nuevas, compila o instala en `C:\Tools`.
- **App Android en el teléfono del usuario** (Samsung Galaxy S23, adb inalámbrico): sigue
  `docs/ANDROID-DEBUG.md`.
  - **La app publicada (`io.github.jorgem726.obdreader`) tiene los datos reales del usuario: nunca la desinstales, borres sus datos ni instales encima.** Las
    pruebas van en la de depuración (`….dev`), que convive con ella y es la que usa el script.
  - Usa siempre `pwsh tools/android-debug.ps1 … -Seconds N` o `-Dump`, nunca el modo que sigue el log sin fin.
  - Las capturas (`screenshot`) quedan en `.debug/screenshots/` y puedes abrirlas con Read.
  - Si el teléfono no está conectado, pídele al usuario que active la depuración inalámbrica y corre `connect`.
- **Sesión en la nube** (Claude Code en la web o iniciada desde la app de Claude):
  - El contenedor es Linux y no trae las herramientas. Si `dotnet --list-sdks` no muestra 10.x, corre
    `bash tools/setup-linux.sh` y luego `source ~/.obdreader-env`. Tarda varios minutos: instala .NET 10,
    PowerShell, `maui-android`, JDK 17, el Android SDK y g++.
  - Si una descarga falla por red, avisa al usuario: el entorno necesita acceso a `dot.net`,
    `builds.dotnet.microsoft.com`, `api.nuget.org`, `dl.google.com` y los repositorios de apt.
  - Desde la nube **no** hay acceso al teléfono, al adaptador ni al vehículo. Valida con `verify.ps1`, las pruebas
    de presentación y el simulador. Deja el APK de depuración accesible (en el PR o como artefacto) y entrega al
    usuario la lista de pruebas manuales de `docs/ANDROID.md` §9.4.
  - La WPF y la compilación del UNO R4 se omiten en Linux: es normal.
- **Commits y push:** solo cuando el usuario lo pida.
