# Verifica todo el contrato de paridad PC ↔ Android ↔ Arduino. Funciona en Windows y en Linux (pwsh 7+).
#   1. que las tablas generadas estén al día con spec/*.csv
#   2. pruebas C# del núcleo (incluye los vectores compartidos)
#   3. pruebas de los ViewModels de la app Android contra el simulador (no necesitan el workload de Android)
#   4. compilación de la app de escritorio (solo en Windows; WPF no compila fuera de Windows)
#   5. compilación de la app Android (si está el workload maui-android)
#   6. pruebas C++ de la librería Arduino en el host (mismos vectores + autoprueba)
#   7. compilación de todos los ejemplos para el UNO R4 WiFi (si hay arduino-cli)
# Un paso cuya herramienta no está instalada queda como OMITIDO (no falla), salvo con -Strict. Lo que se omite a propósito (-Skip…) nunca falla.
# Uso: pwsh -File verify.ps1 [-SkipArduinoBuild] [-SkipAndroid] [-Strict]
param([switch] $SkipArduinoBuild, [switch] $SkipAndroid, [switch] $Strict)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

# dotnet con SDK: $env:DOTNET, el del PATH o el portable de C:\Tools\dotnet (equipo de desarrollo).
# Ojo: un dotnet en el PATH puede ser solo el runtime (sin SDK); esos se descartan.
function Test-DotnetSdk([string]$exe) {
    if (-not $exe) { return $false }
    try { return [bool](& $exe --list-sdks 2>$null | Select-Object -First 1) } catch { return $false }
}
$dotnet = $null
foreach ($candidate in @($env:DOTNET, (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source, 'C:\Tools\dotnet\dotnet.exe')) {
    if ($candidate -and (Test-Path $candidate) -and (Test-DotnetSdk $candidate)) { $dotnet = $candidate; break }
}
if ($dotnet) { $env:DOTNET_ROOT = Split-Path $dotnet -Parent }

$results = [ordered]@{}
function Step([string]$name, [scriptblock]$action) {
    Write-Host "`n=== $name ===" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    $outcome = @(& $action)
    if ($outcome.Count -eq 1 -and "$($outcome[0])".StartsWith('OMITIDO')) {
        Write-Host $outcome[0] -ForegroundColor Yellow
        $results[$name] = if ($Strict -and $outcome[0] -notlike 'OMITIDO: -Skip*') { 'FALLA (falta herramienta)' } else { $outcome[0] }
        return
    }
    $outcome | ForEach-Object { Write-Host $_ }
    $results[$name] = if ($LASTEXITCODE -eq 0) { 'OK' } else { 'FALLA' }
}
# De un programa se muestra solo lo que coincide con el patrón; si falla, todo: en GitHub Actions no hay otra forma de saber qué pasó.
function Show-Summary([string]$pattern, [scriptblock]$command) {
    $lines = @(& $command 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { $lines } else { $lines | Select-String $pattern | ForEach-Object Line }
}
function P([string]$relative) { Join-Path $root $relative }
. (P 'tools/telemetry.ps1')

Step 'Tablas generadas al día' {
    # Si regenerar cambia los archivos, alguien editó spec/*.csv sin correr spec/generate.ps1.
    $generated = @((P 'pc/src/ObdReader.Core/Generated/SpecTables.g.cs'), (P 'arduino/ObdReader/src/obd/SpecTables.cpp'))
    $before = $generated | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }
    pwsh -NoProfile -File (P 'spec/generate.ps1') | Out-Null
    $after = $generated | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }
    if (Compare-Object $before $after) {
        Write-Host 'Las tablas generadas estaban desactualizadas respecto a spec/*.csv; ya se regeneraron.'
        $global:LASTEXITCODE = 1
    }
}

Step 'Pruebas C# del núcleo' {
    if (-not $dotnet) { return 'OMITIDO: no hay .NET SDK' }
    Show-Summary 'Passed!|Failed!|error' { & $dotnet test (P 'pc/tests/ObdReader.Core.Tests/ObdReader.Core.Tests.csproj') }
}

Step 'Pruebas de presentación (app Android)' {
    if (-not $dotnet) { return 'OMITIDO: no hay .NET SDK' }
    Show-Summary 'Passed!|Failed!|error' { & $dotnet test (P 'android/ObdReader.Mobile.Presentation.Tests/ObdReader.Mobile.Presentation.Tests.csproj') }
}

Step 'Compilación app de escritorio (WPF)' {
    if (-not $dotnet) { return 'OMITIDO: no hay .NET SDK' }
    if (-not $IsWindows) { return 'OMITIDO: WPF solo compila en Windows' }
    Show-Summary 'error|Build succeeded|Compilación correcta' { & $dotnet build (P 'pc/src/ObdReader.Desktop/ObdReader.Desktop.csproj') -v quiet -nologo }
}

Step 'Compilación app Android (MAUI)' {
    $project = P 'android/ObdReader.Android/ObdReader.Android.csproj'
    if ($SkipAndroid) { return 'OMITIDO: -SkipAndroid' }
    if (-not $dotnet) { return 'OMITIDO: no hay .NET SDK' }
    $workloads = & $dotnet workload list 2>&1 | Out-String
    if ($workloads -notmatch 'maui-android|android') { return 'OMITIDO: falta el workload (dotnet workload install maui-android)' }
    Show-Summary 'error|Build succeeded|Compilación correcta' { & $dotnet build $project -f net10.0-android -v quiet -nologo }
    if ($LASTEXITCODE -ne 0) { return }
    # Con el ID de la app publicada, una prueba chocaría en el teléfono con la que tiene los datos del usuario.
    $apk = Get-ChildItem (P 'android/ObdReader.Android/bin/Debug') -Recurse -Filter '*.obdreader.dev-Signed.apk' | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $apk) { 'error: el APK de depuración no lleva su propio ID (…obdreader.dev).'; $global:LASTEXITCODE = 1; return }
    # Sin este archivo, Android Auto dice que la app no responde, y nada más lo delata.
    $zip = [System.IO.Compression.ZipFile]::OpenRead($apk.FullName)
    try {
        $complete = $null -ne $zip.GetEntry('car-app-api.level')
        $sends = Test-Telemetry $zip
    }
    finally { $zip.Dispose() }
    if ($sends) { "error: $sends"; $global:LASTEXITCODE = 1; return }
    if ($complete) { 'El APK trae lo que pide Android Auto.' }
    else { 'error: al APK le falta car-app-api.level: no abriría en Android Auto.'; $global:LASTEXITCODE = 1 }
}

Step 'Pruebas C++ (librería Arduino en el host)' {
    $hasCompiler = $env:CXX -or (Get-Command g++ -ErrorAction SilentlyContinue) -or (Get-Command clang++ -ErrorAction SilentlyContinue) -or
                   (Test-Path 'C:\Tools\llvm-mingw\bin\clang++.exe') -or (Test-Path 'C:\Tools\w64devkit\bin\g++.exe')
    if (-not $hasCompiler) { return 'OMITIDO: no hay compilador C++' }
    $lines = @(pwsh -NoProfile -File (P 'arduino/ObdReader/tests/host/run-tests.ps1') 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { $lines } else { $lines | Select-Object -Last 3 }
}

Step 'Compilación UNO R4 WiFi' {
    if ($SkipArduinoBuild) { return 'OMITIDO: -SkipArduinoBuild' }
    $hasCli = $env:ARDUINO_CLI -or (Get-Command arduino-cli -ErrorAction SilentlyContinue) -or (Test-Path 'C:\Tools\arduino\bin\arduino-cli.exe')
    if (-not $hasCli) { return 'OMITIDO: no hay arduino-cli' }
    pwsh -NoProfile -File (P 'arduino/build.ps1')
}

Write-Host "`n=== Resumen ===" -ForegroundColor Cyan
$results.GetEnumerator() | ForEach-Object { '{0,-42} {1}' -f $_.Key, $_.Value }
if ($results.Values | Where-Object { $_ -like 'FALLA*' }) { exit 1 }
