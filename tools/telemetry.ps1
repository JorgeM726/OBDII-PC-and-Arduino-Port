# La app promete que no envía nada. ONNX Runtime, que lee la foto de la factura, trae encendido un envío de datos de uso a Microsoft: aquí se comprueba, en el APK
# ya hecho, que siga apagado por las dos vías (AndroidManifest.xml y entorno.txt). Lo usan verify.ps1 y android-release.ps1.

# Devuelve qué está mal, o nada si está bien.
function Test-Telemetry([IO.Compression.ZipArchive] $apk) {
    function Read-Entry([string] $name) {
        $entry = $apk.GetEntry($name)
        if (-not $entry) { return '' }
        $stream = $entry.Open(); $memory = [IO.MemoryStream]::new(); $stream.CopyTo($memory); $stream.Dispose()
        # Sin ceros, el texto de dos bytes por letra del manifiesto se lee igual que el de uno.
        return [Text.Encoding]::Latin1.GetString($memory.ToArray()).Replace("`0", '')
    }
    if ((Read-Entry 'AndroidManifest.xml').Contains('TelemetryInitializer')) { return 'el APK trae la pieza de ONNX Runtime que envía datos a Microsoft (AndroidManifest.xml).' }
    if (-not (Read-Entry 'lib/arm64-v8a/libxamarin-app.so').Contains('ORT_DISABLE_TELEMETRY')) { return 'al APK le falta ORT_DISABLE_TELEMETRY (Platforms/Android/entorno.txt).' }
}
