<#
.SYNOPSIS
  Depuración de la app Android en un teléfono por adb inalámbrico (pensado para Samsung Galaxy S23, Android 13+).
  Guía paso a paso: docs/ANDROID-DEBUG.md

.EXAMPLE
  pwsh tools/android-debug.ps1 pair 192.168.1.23:37123 482915   # una vez por PC: IP:puerto y código de "Vincular con código"
  pwsh tools/android-debug.ps1 connect                          # cada sesión; sin dirección la busca en la red (mDNS)
  pwsh tools/android-debug.ps1 connect 192.168.1.23:41235       # o con la dirección de la pantalla "Depuración inalámbrica"
  pwsh tools/android-debug.ps1 status                           # teléfono, Android, app instalada y versión
  pwsh tools/android-debug.ps1 run -Seconds 60                  # compila si hace falta, instala, abre y captura 60 s de log
  pwsh tools/android-debug.ps1 logs -Dump                       # vuelca el log actual de la app y termina
  pwsh tools/android-debug.ps1 screenshot                       # captura en .debug/screenshots/
  pwsh tools/android-debug.ps1 install -Apk ruta\app-Signed.apk # instalar un APK de pruebas hecho en otro lado; el publicado, no
  pwsh tools/android-debug.ps1 car                              # Android Auto en la PC (Desktop Head Unit); ver la guía §7

.NOTES
  Para agentes: usa siempre -Seconds o -Dump con "logs"/"run" (sin ellos el log sigue hasta Ctrl+C).
  La dirección del último teléfono conectado se guarda en .adb-device (ignorado por git).
  Trabaja con la app de depuración (…obdreader.dev). La publicada (…obdreader) tiene los viajes y llenados reales del usuario: con
  -Package se puede abrir y leer su log, pero este script se niega a instalarla, borrar sus datos o desinstalarla.
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('pair', 'connect', 'status', 'install', 'launch', 'logs', 'run', 'screenshot', 'stop', 'clear', 'uninstall', 'disconnect', 'car')]
    [string] $Action = 'status',
    [Parameter(Position = 1)] [string] $Address,
    [Parameter(Position = 2)] [string] $Code,
    [string] $Apk,
    [string] $Package = 'io.github.jorgem726.obdreader.dev',
    [int] $Seconds = 0,
    [switch] $Dump,
    [string] $Out,
    [switch] $Build,
    [switch] $GrantPermissions
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$stateFile = Join-Path $root '.adb-device'

# La app publicada guarda datos que no se pueden recuperar sin un respaldo, y lleva otra firma: nada de aquí la cambia ni la borra.
$publishedPackage = 'io.github.jorgem726.obdreader'
if ($Package.Trim() -eq $publishedPackage -and $Action -in 'install', 'run', 'clear', 'uninstall') {
    throw "'$Action' no se permite con la app publicada ($publishedPackage): tiene los viajes y llenados del usuario. Usa la de depuración, sin -Package."
}

# ------------------------------------------------------------------ adb
function Find-Adb {
    $exe = $IsWindows ? 'adb.exe' : 'adb'
    $candidates = @(
        $env:ADB,
        (Get-Command adb -ErrorAction SilentlyContinue)?.Source,
        ($env:ANDROID_HOME ? (Join-Path $env:ANDROID_HOME "platform-tools/$exe") : $null),
        'C:\Tools\android\platform-tools\adb.exe',
        (Join-Path ($env:LOCALAPPDATA ?? '') 'Android/Sdk/platform-tools/adb.exe')
    )
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    throw 'No se encontró adb. Instala Android platform-tools (ver docs/ANDROID-DEBUG.md) o define $env:ADB.'
}
$adb = Find-Adb

# El primer comando de adb arranca un servidor en segundo plano que hereda la salida del proceso que lo lanzó.
# Si se arranca con la salida redirigida, PowerShell se queda esperando para siempre: se arranca aparte, sin
# redirección, antes de cualquier otro comando.
$startArgs = @{ FilePath = $adb; ArgumentList = 'start-server'; Wait = $true }
if ($IsWindows) { $startArgs.WindowStyle = 'Hidden' }
Start-Process @startArgs

function Invoke-Adb([string[]] $arguments, [switch] $Quiet) {
    $output = & $adb @arguments 2>&1 | ForEach-Object { "$_" }
    if (-not $Quiet) { $output | ForEach-Object { Write-Host $_ } }
    return $output
}

function Get-Serial {
    if ($env:ANDROID_SERIAL) { return $env:ANDROID_SERIAL }
    if (Test-Path $stateFile) { return (Get-Content $stateFile -Raw).Trim() }
    $devices = Invoke-Adb @('devices') -Quiet | Where-Object { $_ -match '^\S+\s+device$' } | ForEach-Object { ($_ -split '\s+')[0] }
    if (@($devices).Count -eq 1) { return @($devices)[0] }
    throw 'No hay teléfono conectado. Corre:  pwsh tools/android-debug.ps1 connect'
}

function Assert-Connected([string] $serial) {
    $state = (Invoke-Adb @('-s', $serial, 'get-state') -Quiet | Select-Object -Last 1)
    if ($state -ne 'device') {
        throw "El teléfono $serial no está disponible ($state). La depuración inalámbrica se apaga al cambiar de red o reiniciar: vuelve a correr 'connect'."
    }
}

function Device([string[]] $arguments, [switch] $Quiet) {
    $serial = Get-Serial
    Assert-Connected $serial
    return Invoke-Adb (@('-s', $serial) + $arguments) -Quiet:$Quiet
}

function Get-AppPid {
    $p = (Device @('shell', 'pidof', '-s', $Package) -Quiet | Select-Object -First 1)
    if ($p -match '^\d+$') { return $p }
    return $null
}

# ------------------------------------------------------------------ APK
function Find-Apk {
    if ($Apk) {
        if (-not (Test-Path $Apk)) { throw "No existe el APK: $Apk" }
        return (Resolve-Path $Apk).Path
    }
    $androidDir = Join-Path $root 'android'
    if (Test-Path $androidDir) {
        # Por nombre: puede quedar un APK viejo con el ID de la app publicada.
        $found = Get-ChildItem $androidDir -Recurse -Filter "$Package-Signed.apk" -ErrorAction SilentlyContinue |
            Where-Object FullName -match '[\\/]bin[\\/]' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}

function Build-Apk {
    $project = Join-Path $root 'android/ObdReader.Android/ObdReader.Android.csproj'
    if (-not (Test-Path $project)) { throw 'Todavía no existe android/ObdReader.Android. Pasa un APK con -Apk.' }
    $dotnet = $env:DOTNET ?? (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
    if (-not $dotnet -or -not (& $dotnet --list-sdks 2>$null)) {
        if (Test-Path 'C:\Tools\dotnet\dotnet.exe') { $dotnet = 'C:\Tools\dotnet\dotnet.exe'; $env:DOTNET_ROOT = 'C:\Tools\dotnet' }
        else { throw 'No hay .NET SDK para compilar el APK.' }
    }
    Write-Host "Compilando $project …" -ForegroundColor Cyan
    & $dotnet build $project -f net10.0-android -c Debug -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'La compilación del APK falló (¿falta el workload? dotnet workload install maui-android).' }
}

# Un APK más viejo que el código probaría la versión anterior sin avisar.
function Test-ApkStale([string] $path) {
    $apkTime = (Get-Item -LiteralPath $path).LastWriteTime
    $newer = Get-ChildItem (Join-Path $root 'android'), (Join-Path $root 'pc/src/ObdReader.Core') -Recurse -File |
        Where-Object { $_.LastWriteTime -gt $apkTime -and $_.Extension -ne '.md' -and $_.FullName -notmatch '[\\/](bin|obj|ObdReader\.Mobile\.Presentation\.Tests)[\\/]' }
    return @($newer).Count -gt 0
}

# El ID es una cadena del manifiesto binario. Se busca con su cero final para no confundirlo con el de depuración, que empieza igual.
# Sin aapt2: no abre rutas con "ñ" o acentos.
function Assert-NotPublishedApk([string] $path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        $entry = $zip.GetEntry('AndroidManifest.xml')
        if (-not $entry) { throw "No es un APK: $path" }
        $stream = $entry.Open(); $memory = [IO.MemoryStream]::new(); $stream.CopyTo($memory); $stream.Dispose()
    }
    finally { $zip.Dispose() }
    $manifest = [Text.Encoding]::Latin1.GetString($memory.ToArray())
    foreach ($encoding in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) {
        if ($manifest.Contains([Text.Encoding]::Latin1.GetString($encoding.GetBytes("$publishedPackage`0")), [StringComparison]::Ordinal)) {
            throw "Ese APK lleva el ID de la app publicada, no el de pruebas. El de GitHub se instala desde el teléfono con KingInstaller (docs/ANDROID.md §10.1): por adb, Android Auto deja de abrirla."
        }
    }
}

# El APK de -Apk o el último compilado; compila si no hay ninguno, si el código es más nuevo o con -Build.
function Get-ApkToInstall {
    $path = Find-Apk
    if (-not $Apk -and ($Build -or -not $path -or (Test-ApkStale $path))) { Build-Apk | Out-Host; $path = Find-Apk }
    if (-not $path) { throw "No encontré el APK compilado ($Package-Signed.apk)." }
    Assert-NotPublishedApk $path
    return $path
}

# ------------------------------------------------------------------ logs
function Show-Logs {
    $serial = Get-Serial
    Assert-Connected $serial
    $appPid = $null
    for ($i = 0; $i -lt 15 -and -not $appPid; $i++) {
        $appPid = Get-AppPid
        if (-not $appPid -and -not $Dump) { Start-Sleep -Seconds 1 }
        if ($Dump) { break }
    }
    # Con la app viva: todo lo de su proceso. Sin ella: fallos, .NET y el runtime de Android.
    $filter = $appPid ? @("--pid=$appPid") : @('AndroidRuntime:E', 'DOTNET:V', 'monodroid:V', 'mono-rt:V', '*:S')
    if (-not $appPid) { Write-Host "La app ($Package) no está corriendo: muestro solo errores del runtime y de .NET." -ForegroundColor Yellow }
    $arguments = @('-s', $serial, 'logcat', '-v', 'time') + ($Dump ? @('-d') : @()) + $filter

    $outFile = $Out
    if (-not $outFile -and ($Seconds -gt 0 -or $Dump)) {
        $dir = Join-Path $root '.debug/logs'
        New-Item -ItemType Directory -Force $dir | Out-Null
        $outFile = Join-Path $dir ("logcat-{0:yyyyMMdd-HHmmss}.txt" -f (Get-Date))
    }

    if ($Seconds -gt 0 -and -not $Dump) {
        $psi = [System.Diagnostics.ProcessStartInfo]::new($adb)
        $arguments | ForEach-Object { $psi.ArgumentList.Add($_) }
        $psi.RedirectStandardOutput = $true
        $psi.UseShellExecute = $false
        $proc = [System.Diagnostics.Process]::Start($psi)
        $lines = [System.Collections.Generic.List[string]]::new()
        $deadline = (Get-Date).AddSeconds($Seconds)
        while ((Get-Date) -lt $deadline -and -not $proc.HasExited) {
            $task = $proc.StandardOutput.ReadLineAsync()
            if ($task.Wait([Math]::Max(1, ($deadline - (Get-Date)).TotalMilliseconds)) -and $null -ne $task.Result) {
                $lines.Add($task.Result); Write-Host $task.Result
            }
        }
        if (-not $proc.HasExited) { $proc.Kill() }
        $lines | Set-Content -LiteralPath $outFile -Encoding utf8
        Write-Host "`nLog guardado en $outFile ($($lines.Count) líneas)" -ForegroundColor Cyan
        return
    }

    if ($outFile) {
        & $adb @arguments 2>&1 | Tee-Object -FilePath $outFile
        Write-Host "`nLog guardado en $outFile" -ForegroundColor Cyan
    } else {
        Write-Host 'Siguiendo el log (Ctrl+C para salir)…' -ForegroundColor Cyan
        & $adb @arguments
    }
}

# ------------------------------------------------------------------ acciones
switch ($Action) {
    'pair' {
        if (-not $Address -or -not $Code) { throw 'Uso: pair <ip:puerto-de-vinculación> <código de 6 dígitos>  (Depuración inalámbrica → Vincular dispositivo con código)' }
        $result = Invoke-Adb @('pair', $Address, $Code)
        if (-not ($result -match 'Successfully paired')) { throw 'No se pudo vincular. Revisa que el código siga en pantalla (caduca) y que la PC y el teléfono estén en la misma red WiFi.' }
        Write-Host 'Vinculado. Ahora:  pwsh tools/android-debug.ps1 connect' -ForegroundColor Green
    }
    'connect' {
        $target = $Address
        if (-not $target) {
            # El puerto de conexión cambia cada vez que se activa la depuración inalámbrica: se busca por mDNS.
            $services = Invoke-Adb @('mdns', 'services') -Quiet
            $target = $services | ForEach-Object { if ($_ -match '_adb-tls-connect\._tcp\.?\s+(\d{1,3}(\.\d{1,3}){3}:\d+)') { $Matches[1] } } | Select-Object -First 1
            if (-not $target) { throw 'No encontré el teléfono en la red. Pasa la dirección que muestra "Depuración inalámbrica" (IP y puerto):  connect 192.168.x.x:PUERTO' }
            Write-Host "Teléfono encontrado en la red: $target"
        }
        $result = Invoke-Adb @('connect', $target)
        if (-not ($result -match 'connected to')) { throw "No se pudo conectar a $target. ¿Ya lo vinculaste con 'pair'? ¿Misma red WiFi?" }
        Set-Content -LiteralPath $stateFile -Value $target -NoNewline
        Assert-Connected $target
        $model = Invoke-Adb @('-s', $target, 'shell', 'getprop', 'ro.product.model') -Quiet | Select-Object -First 1
        $release = Invoke-Adb @('-s', $target, 'shell', 'getprop', 'ro.build.version.release') -Quiet | Select-Object -First 1
        Write-Host "Conectado: $model (Android $release) en $target" -ForegroundColor Green
    }
    'status' {
        Invoke-Adb @('devices', '-l') | Out-Null
        $serial = Get-Serial
        Assert-Connected $serial
        $props = [ordered]@{
            'Teléfono'   = 'ro.product.model'
            'Fabricante' = 'ro.product.manufacturer'
            'Android'    = 'ro.build.version.release'
            'API'        = 'ro.build.version.sdk'
            'One UI'     = 'ro.build.version.oneui'
        }
        foreach ($k in $props.Keys) {
            $v = Device @('shell', 'getprop', $props[$k]) -Quiet | Select-Object -First 1
            if ($v) { '{0,-12} {1}' -f $k, $v }
        }
        $installed = Device @('shell', 'pm', 'list', 'packages', $Package) -Quiet | Where-Object { $_ -eq "package:$Package" }
        if ($installed) {
            $version = Device @('shell', 'dumpsys', 'package', $Package) -Quiet | Where-Object { $_ -match 'versionName=' } | Select-Object -First 1
            '{0,-12} instalada ({1}){2}' -f 'App', ($version -replace '.*versionName=', ''), ((Get-AppPid) ? ', corriendo' : '')
        } else {
            '{0,-12} no instalada ({1})' -f 'App', $Package
        }
    }
    'install' {
        $path = Get-ApkToInstall
        Write-Host "Instalando $path …" -ForegroundColor Cyan
        $installArgs = @('install', '-r', '-d') + ($GrantPermissions ? @('-g') : @()) + $path
        $result = Device $installArgs
        if (-not ($result -match 'Success')) {
            throw 'La instalación falló. En Samsung, revisa que "Bloqueador automático" (Auto Blocker) esté apagado: Ajustes → Seguridad y privacidad.'
        }
    }
    'launch' {
        Device @('shell', 'monkey', '-p', $Package, '-c', 'android.intent.category.LAUNCHER', '1') -Quiet | Out-Null
        Start-Sleep -Seconds 2
        if (Get-AppPid) { Write-Host "App abierta ($Package)." -ForegroundColor Green }
        else { Write-Host 'La app no quedó corriendo: revisa el log con  logs -Dump' -ForegroundColor Yellow }
    }
    'car' {
        $dhu = @($env:DHU, 'C:\Tools\android\extras\google\auto\desktop-head-unit.exe', ($env:ANDROID_HOME ? (Join-Path $env:ANDROID_HOME 'extras/google/auto/desktop-head-unit.exe') : $null)) |
            Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
        if (-not $dhu) { throw 'No encontré el Desktop Head Unit (paquete extras;google;auto del Android SDK). Ver docs/ANDROID-DEBUG.md §7.' }
        # El teléfono debe tener iniciado "Servidor de la unidad principal" en Android Auto: escucha en este puerto.
        Device @('forward', 'tcp:5277', 'tcp:5277') -Quiet | Out-Null
        Write-Host 'Abriendo el radio simulado. Si se queda en negro, inicia el servidor en Android Auto (⋮ → Iniciar servidor de la unidad principal).' -ForegroundColor Cyan
        $config = Join-Path (Split-Path $dhu -Parent) 'config/default.ini'
        Start-Process -FilePath $dhu -ArgumentList "--config=`"$config`"" -WorkingDirectory (Split-Path $dhu -Parent)
    }
    'logs' { Show-Logs }
    'run' {
        $path = Get-ApkToInstall
        Write-Host "Instalando $path …" -ForegroundColor Cyan
        $result = Device (@('install', '-r', '-d') + ($GrantPermissions ? @('-g') : @()) + $path)
        if (-not ($result -match 'Success')) { throw 'La instalación falló (ver mensaje de adb arriba).' }
        Device @('shell', 'am', 'force-stop', $Package) -Quiet | Out-Null
        Device @('logcat', '-c') -Quiet | Out-Null
        Device @('shell', 'monkey', '-p', $Package, '-c', 'android.intent.category.LAUNCHER', '1') -Quiet | Out-Null
        Show-Logs
    }
    'screenshot' {
        $serial = Get-Serial
        Assert-Connected $serial
        $file = $Out
        if (-not $file) {
            $dir = Join-Path $root '.debug/screenshots'
            New-Item -ItemType Directory -Force $dir | Out-Null
            $file = Join-Path $dir ("screen-{0:yyyyMMdd-HHmmss}.png" -f (Get-Date))
        }
        $psi = [System.Diagnostics.ProcessStartInfo]::new($adb)
        @('-s', $serial, 'exec-out', 'screencap', '-p') | ForEach-Object { $psi.ArgumentList.Add($_) }
        $psi.RedirectStandardOutput = $true
        $psi.UseShellExecute = $false
        $proc = [System.Diagnostics.Process]::Start($psi)
        $fs = [System.IO.File]::Create($file)
        try { $proc.StandardOutput.BaseStream.CopyTo($fs) } finally { $fs.Dispose() }
        $proc.WaitForExit()
        if ((Get-Item $file).Length -lt 1000) { throw 'La captura salió vacía (¿pantalla bloqueada o apagada?).' }
        Write-Host "Captura guardada: $file" -ForegroundColor Green
    }
    'stop' { Device @('shell', 'am', 'force-stop', $Package) -Quiet | Out-Null; Write-Host 'App detenida.' }
    'clear' { Device @('shell', 'pm', 'clear', $Package) | Out-Null; Write-Host 'Datos de la app borrados (ajustes y preferencias).' }
    'uninstall' { Device @('uninstall', $Package) | Out-Null }
    'disconnect' {
        $serial = Get-Serial
        Invoke-Adb @('disconnect', $serial) | Out-Null
        Remove-Item -LiteralPath $stateFile -ErrorAction SilentlyContinue
    }
}
