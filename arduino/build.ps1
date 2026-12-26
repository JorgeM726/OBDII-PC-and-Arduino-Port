# Compila todos los ejemplos de la librería ObdReader para el Arduino UNO R4 WiFi,
# en cada variante de transporte (1 = BLE, 2 = WiFi, 3 = simulador).
# Uso: pwsh -File arduino/build.ps1 [-Cli <ruta a arduino-cli>] [-Config <arduino-cli.yaml>]
# Por defecto usa $env:ARDUINO_CLI / $env:ARDUINO_CLI_CONFIG, luego arduino-cli del PATH y, en el equipo de
# desarrollo, C:\Tools\arduino. Requiere el core arduino:renesas_uno y la librería ArduinoBLE instalados.
param(
    [string] $Cli = $(if ($env:ARDUINO_CLI) { $env:ARDUINO_CLI }
                      elseif (Get-Command arduino-cli -ErrorAction SilentlyContinue) { (Get-Command arduino-cli).Source }
                      else { 'C:\Tools\arduino\bin\arduino-cli.exe' }),
    [string] $Config = $(if ($env:ARDUINO_CLI_CONFIG) { $env:ARDUINO_CLI_CONFIG }
                         elseif (Test-Path 'C:\Tools\arduino\arduino-cli.yaml') { 'C:\Tools\arduino\arduino-cli.yaml' }
                         else { '' }),
    [string] $Fqbn = 'arduino:renesas_uno:unor4wifi'
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Cli) -and -not (Get-Command $Cli -ErrorAction SilentlyContinue)) { throw "No se encontró arduino-cli ($Cli)." }
$library = Join-Path $PSScriptRoot 'ObdReader'
$examples = Get-ChildItem (Join-Path $library 'examples') -Directory

# Los ejemplos con selector de transporte se compilan en las tres variantes.
$results = @()
foreach ($example in $examples) {
    $ino = Join-Path $example.FullName "$($example.Name).ino"
    $hasSelector = (Get-Content -LiteralPath $ino -Raw) -match '#ifndef OBD_TRANSPORT'
    $variants = if ($hasSelector) { 1, 2, 3 } else { 0 }
    foreach ($variant in $variants) {
        $label = switch ($variant) { 1 { 'BLE' } 2 { 'WiFi' } 3 { 'Simulador' } default { '-' } }
        $args = @()
        if ($Config) { $args += @('--config-file', $Config) }
        $args += @('compile', '--fqbn', $Fqbn, '--library', $library, '--warnings', 'default')
        if ($variant -gt 0) { $args += @('--build-property', "compiler.cpp.extra_flags=-DOBD_TRANSPORT=$variant") }
        $args += $example.FullName
        $output = & $Cli @args 2>&1 | Out-String
        $ok = $LASTEXITCODE -eq 0
        $flash = if ($output -match 'Sketch uses (\d+) bytes \((\d+)%\)') { "$($Matches[2])% flash" } else { '' }
        $ram = if ($output -match 'Global variables use (\d+) bytes \((\d+)%\)') { "$($Matches[1]) B RAM ($($Matches[2])%)" } else { '' }
        $results += [pscustomobject]@{ Ejemplo = $example.Name; Transporte = $label; OK = $ok; Flash = $flash; RAM = $ram }
        if (-not $ok) {
            Write-Host "---- $($example.Name) [$label] ----" -ForegroundColor Red
            Write-Host ($output -split "`n" | Where-Object { $_ -match 'error|Error' } | Select-Object -First 15 | Out-String)
        }
    }
}
$results | Format-Table -AutoSize
if ($results.OK -contains $false) { exit 1 }
