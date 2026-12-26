<#
.SYNOPSIS
  Hace el APK para publicar: versión final, firmada con la llave propia del proyecto. Explicación: docs/ANDROID.md §7

.EXAMPLE
  pwsh tools/android-release.ps1 -NewKey   # una sola vez: crea la llave; keytool pide la contraseña
  pwsh tools/android-release.ps1           # compila, firma y revisa; queda en dist/

.NOTES
  La llave vive fuera del repo: en $env:OBDREADER_KEYSTORE o, en Windows, en C:\Tools\llaves\obdreader.keystore.
  La contraseña se pide en la consola y solo existe mientras corre este script. No la escribas en un archivo ni en un comando.
#>
param([switch] $NewKey, [switch] $TestKey)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'telemetry.ps1')
$root = Split-Path $PSScriptRoot -Parent
$key = $env:OBDREADER_KEYSTORE ?? ($IsWindows ? 'C:\Tools\llaves\obdreader.keystore' : (Join-Path $HOME '.obdreader/obdreader.keystore'))
$jdk = $env:JAVA_HOME ?? 'C:\Tools\jdk-17'
$sdk = $env:ANDROID_HOME ?? 'C:\Tools\android'
$dotnet = $env:DOTNET ?? ((Test-Path 'C:\Tools\dotnet\dotnet.exe') ? 'C:\Tools\dotnet\dotnet.exe' : 'dotnet')
$ext = $IsWindows ? '.exe' : ''

if ([IO.Path]::GetFullPath($key).StartsWith([IO.Path]::GetFullPath($root) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "La llave no puede estar dentro del repo: $key"
}

if ($NewKey) {
    if (Test-Path $key) { throw "Ya hay una llave en $key. Si se reemplaza, nadie podrá actualizar la app que ya tiene instalada." }
    New-Item -ItemType Directory -Force (Split-Path $key -Parent) | Out-Null
    Write-Host 'Elige una contraseña larga y guárdala en tu administrador de contraseñas. No se ve al escribirla.'
    & (Join-Path $jdk "bin/keytool$ext") -genkeypair -alias obdreader -keyalg RSA -keysize 4096 -validity 10950 -dname 'CN=Lector OBD2' -storetype PKCS12 -keystore $key
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $key)) { throw 'No se creó la llave.' }
    Write-Host "`nLlave creada en $key."
    Write-Host 'Haz ahora una copia de ese archivo en otro lugar seguro. Sin él, o sin la contraseña, no se puede publicar ninguna actualización.'
    return
}

# Se compila desde una copia limpia del último commit: el APK corresponde al código publicado, y a una ruta sin "ñ" ni acentos, que el compilador final
# no acepta.
if (-not $TestKey -and (git -C $root status --porcelain)) { throw 'Hay cambios sin commit. La descarga debe salir de un commit.' }
$source = Join-Path (($IsWindows -and (Test-Path 'C:\Tools')) ? 'C:\Tools\_build' : [IO.Path]::GetTempPath()) 'obdreader-publicar'
if (Test-Path $source) { Remove-Item $source -Recurse -Force }
New-Item -ItemType Directory $source | Out-Null
git -C $root archive --format=zip -o "$source.zip" HEAD
if ($LASTEXITCODE -ne 0) { throw 'No se pudo copiar el código.' }
Expand-Archive "$source.zip" $source
Remove-Item "$source.zip"
$project = Join-Path $source 'android/ObdReader.Android/ObdReader.Android.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
if ($TestKey) {
    # Para probar la versión final sin la llave propia: queda firmada con la de desarrollo y con el ID de pruebas (….dev), al lado de la publicada.
    $env:OBDREADER_KEYSTORE = ''
}
else {
    if (-not (Test-Path $key)) { throw "No hay llave en $key. Créala una sola vez con:  pwsh tools/android-release.ps1 -NewKey" }
    $env:OBDREADER_KEYSTORE = $key
    if (-not $env:OBDREADER_KEYSTORE_PASS) { $env:OBDREADER_KEYSTORE_PASS = Read-Host 'Contraseña de la llave' -MaskInput; $asked = $true }
}
try {
    $env:DOTNET_ROOT = (Test-Path $dotnet) ? (Split-Path $dotnet -Parent) : $env:DOTNET_ROOT
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:DOTNET_NOLOGO = '1'
    if ($IsWindows) {
        # El compilador final deja archivos en la carpeta temporal, y tampoco acepta que su ruta lleve "ñ" o acentos.
        $env:TMP = $env:TEMP = (New-Item -ItemType Directory -Force (Join-Path (Split-Path $source -Parent) 'tmp')).FullName
    }
    # Sin símbolos y con las rutas cambiadas: si no, el APK lleva escrita la carpeta de esta PC.
    & $dotnet publish $project -c Release -f net10.0-android -p:DebugType=none -p:DebugSymbols=false "-p:PathMap=$source=/obdreader" "-p:TestBuild=$([bool]$TestKey)" -v quiet -nologo
    if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }
}
finally {
    if ($asked) { $env:OBDREADER_KEYSTORE_PASS = $null }
}

$apk = Get-ChildItem (Join-Path $source 'android/ObdReader.Android/bin/Release') -Recurse -Filter '*-Signed.apk' | Sort-Object LastWriteTime | Select-Object -Last 1
$signer = Get-ChildItem (Join-Path $sdk 'build-tools') -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$env:JAVA_HOME = $jdk
$certificate = & (Join-Path $signer.FullName ($IsWindows ? 'apksigner.bat' : 'apksigner')) verify --print-certs $apk.FullName 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "La firma no es válida: $certificate" }
$isDevelopment = [bool]($certificate -match 'Android Debug')
if ($isDevelopment -ne [bool]$TestKey) { throw 'El APK no quedó firmado con la llave que se pidió.' }
if (($apk.Name -like '*.dev-Signed.apk') -ne [bool]$TestKey) { throw "El APK no lleva el ID que toca: $($apk.Name)" }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($apk.FullName)
try {
    # Lo mismo que revisa verify.ps1, y que no salga el usuario de esta PC.
    if (-not ($zip.Entries.FullName -match 'car-app-api\.level')) { throw 'Al APK le falta car-app-api.level: Android Auto no la abriría.' }
    if ($sends = Test-Telemetry $zip) { throw $sends }
    # Cada byte como una letra: así se busca igual en binarios que en texto.
    $bytewise = [Text.Encoding]::Latin1
    $needles = foreach ($encoding in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode, $bytewise) { $bytewise.GetString($encoding.GetBytes("Users\$([Environment]::UserName)")) }
    foreach ($entry in $zip.Entries) {
        $stream = $entry.Open(); $memory = [IO.MemoryStream]::new(); $stream.CopyTo($memory); $stream.Dispose()
        $content = $bytewise.GetString($memory.ToArray())
        foreach ($needle in $needles) {
            if ($content.Contains($needle, [StringComparison]::Ordinal)) { throw "El APK lleva escrita la carpeta de esta PC, en $($entry.FullName)." }
        }
    }
}
finally { $zip.Dispose() }

$dist = New-Item -ItemType Directory -Force (Join-Path $root 'dist')
$out = Join-Path $dist "LectorOBD2-$version$($TestKey ? '-prueba' : '').apk"
Copy-Item $apk.FullName $out -Force
Write-Host "`n$out"
Write-Host "Commit: $(git -C $root rev-parse --short HEAD)"
Write-Host "SHA-256 del archivo: $((Get-FileHash $out -Algorithm SHA256).Hash.ToLowerInvariant())"
$certificate | Select-String 'certificate (DN|SHA-256)' | ForEach-Object { Write-Host $_.Line.Trim() }
