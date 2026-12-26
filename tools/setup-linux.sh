#!/usr/bin/env bash
# Prepara un entorno Linux (Ubuntu/Debian) para compilar y probar el repo, incluida la app Android MAUI.
# Pensado para sesiones de Claude Code en la nube, otros agentes y CI. Es idempotente: se puede correr varias veces.
#
# Instala en $HOME (sin tocar el sistema, salvo apt para JDK, g++ y unzip):
#   - .NET 10 SDK            -> ~/.dotnet
#   - PowerShell 7 (pwsh)    -> herramienta global de dotnet
#   - workload maui-android
#   - JDK 17                 -> apt (openjdk-17-jdk-headless)
#   - Android SDK            -> ~/android-sdk (con el target InstallAndroidDependencies de .NET)
#   - g++                    -> apt (pruebas C++ de la librería Arduino)
# Al final escribe ~/.obdreader-env con las variables de entorno; cárgalo con:  source ~/.obdreader-env
#
# Requiere internet a: dot.net, builds.dotnet.microsoft.com, api.nuget.org, dl.google.com y los repositorios de apt.
set -euo pipefail

DOTNET_DIR="${DOTNET_DIR:-$HOME/.dotnet}"
ANDROID_SDK_DIR="${ANDROID_SDK_DIR:-$HOME/android-sdk}"
SUDO=""
if [ "$(id -u)" -ne 0 ] && command -v sudo >/dev/null 2>&1; then SUDO="sudo"; fi

echo "==> Paquetes del sistema (JDK 17, g++, unzip, curl)"
if command -v apt-get >/dev/null 2>&1; then
  $SUDO apt-get update -y
  $SUDO apt-get install -y --no-install-recommends openjdk-17-jdk-headless g++ unzip curl ca-certificates
else
  echo "AVISO: no hay apt-get; instala a mano JDK 17, g++ y unzip." >&2
fi
JAVA_HOME_DIR="$(dirname "$(dirname "$(readlink -f "$(command -v javac)")")")"

echo "==> .NET 10 SDK en $DOTNET_DIR"
if [ ! -x "$DOTNET_DIR/dotnet" ] || ! "$DOTNET_DIR/dotnet" --list-sdks | grep -q '^10\.'; then
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$DOTNET_DIR"
fi
export DOTNET_ROOT="$DOTNET_DIR"
export PATH="$DOTNET_DIR:$DOTNET_DIR/tools:$HOME/.dotnet/tools:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "==> PowerShell 7"
command -v pwsh >/dev/null 2>&1 || dotnet tool install --global PowerShell

echo "==> Workload maui-android"
dotnet workload list | grep -q 'maui-android' || dotnet workload install maui-android

echo "==> Android SDK en $ANDROID_SDK_DIR"
mkdir -p "$ANDROID_SDK_DIR"
# InstallAndroidDependencies necesita un proyecto Android: el de la app si ya existe, si no uno temporal.
PROBE_PROJECT="android/ObdReader.Android/ObdReader.Android.csproj"
if [ ! -f "$PROBE_PROJECT" ]; then
  PROBE_DIR="$(mktemp -d)/androidprobe"
  dotnet new android -o "$PROBE_DIR" >/dev/null
  PROBE_PROJECT="$PROBE_DIR/androidprobe.csproj"
fi
dotnet build "$PROBE_PROJECT" -t:InstallAndroidDependencies -f net10.0-android \
  -p:AndroidSdkDirectory="$ANDROID_SDK_DIR" -p:JavaSdkDirectory="$JAVA_HOME_DIR" -p:AcceptAndroidSDKLicenses=True

cat > "$HOME/.obdreader-env" <<EOF
export DOTNET_ROOT="$DOTNET_DIR"
export PATH="$DOTNET_DIR:$DOTNET_DIR/tools:\$HOME/.dotnet/tools:\$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export JAVA_HOME="$JAVA_HOME_DIR"
export ANDROID_HOME="$ANDROID_SDK_DIR"
export AndroidSdkDirectory="$ANDROID_SDK_DIR"
export JavaSdkDirectory="$JAVA_HOME_DIR"
export CXX="\${CXX:-g++}"
EOF

echo "==> Listo. Carga las variables con:  source ~/.obdreader-env"
echo "    Luego:  pwsh -File verify.ps1"
