# Compila (si hace falta) y abre el Lector OBD2.
# Usa el .NET SDK instalado en el sistema o, si no hay, el portable de C:\Tools\dotnet.
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
if (-not $dotnet) {
    $dotnet = 'C:\Tools\dotnet\dotnet.exe'
    $env:DOTNET_ROOT = 'C:\Tools\dotnet'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
& $dotnet run --project (Join-Path $PSScriptRoot 'src\ObdReader.Desktop\ObdReader.Desktop.csproj') -c Release
