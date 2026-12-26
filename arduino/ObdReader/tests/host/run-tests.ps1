# Compila y corre las pruebas de la librería en el host (PC o Linux) con un compilador C++ del sistema.
# Busca el compilador en este orden: $env:CXX, g++, clang++ en el PATH, C:\Tools\llvm-mingw, C:\Tools\w64devkit.
# Uso: pwsh -File arduino/ObdReader/tests/host/run-tests.ps1
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$src = (Resolve-Path (Join-Path $here '../../src')).Path
$spec = (Resolve-Path (Join-Path $here '../../../../spec')).Path

$compiler = $env:CXX
if (-not $compiler) {
    $compiler = @('g++', 'clang++') | ForEach-Object { (Get-Command $_ -ErrorAction SilentlyContinue)?.Source } | Select-Object -First 1
}
foreach ($candidate in 'C:\Tools\llvm-mingw\bin\clang++.exe', 'C:\Tools\w64devkit\bin\g++.exe') {
    if (-not $compiler -and (Test-Path $candidate)) { $compiler = $candidate }
}
if (-not $compiler) { throw 'No hay compilador C++. Instala g++ (Linux) o llvm-mingw en C:\Tools\llvm-mingw (Windows), o define $env:CXX.' }

# Carpeta de trabajo sin acentos: algunos toolchains de Windows no manejan rutas con "ñ".
$work = if ($env:OBD_BUILD_DIR) { $env:OBD_BUILD_DIR }
        elseif ($IsWindows) { 'C:\Tools\_build\obdreader-host-tests' }
        else { Join-Path ([IO.Path]::GetTempPath()) 'obdreader-host-tests' }
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Join-Path $work 'src'), (Join-Path $work 'tests/host') | Out-Null
Copy-Item -Recurse (Join-Path $src '*') (Join-Path $work 'src')
Copy-Item (Join-Path $here 'test_main.cpp') (Join-Path $work 'tests/host')
Copy-Item -Recurse $spec (Join-Path $work 'spec')

$sources = @(Get-ChildItem (Join-Path $work 'src/obd') -Filter *.cpp | ForEach-Object FullName) + (Join-Path $work 'tests/host/test_main.cpp')
$exe = Join-Path $work ($IsWindows ? 'obd_tests.exe' : 'obd_tests')
$flags = @('-std=c++17', '-O1', '-Wall', '-Wextra', '-Wno-unused-parameter', '-finput-charset=UTF-8')
if ($IsWindows) { $flags += '-static' }  # llvm-mingw: evita depender de sus DLL en tiempo de ejecución
& $compiler @flags -o $exe @sources
if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }

& $exe (Join-Path $work 'spec')
exit $LASTEXITCODE
