# Prueba de humo de la interfaz con el simulador, usando UI Automation de Windows.
# Uso: pwsh -File tools\ui-smoke-test.ps1 [-Exe <ruta a ObdReader.exe>] [-DeepSearch]
#   -DeepSearch: usa el simulador K-line difícil y la 'Búsqueda profunda'.
param(
    [string] $Exe = (Get-ChildItem (Join-Path $PSScriptRoot "..\src\ObdReader.Desktop\bin") -Recurse -Filter ObdReader.exe |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName,
    [switch] $DeepSearch
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

function Find-ByName($root, [string]$name) {
    $cond = [System.Windows.Automation.PropertyCondition]::new($AE::NameProperty, $name)
    $root.FindFirst($TS::Descendants, $cond)
}
function Invoke-Button($root, [string]$name) {
    $el = Find-ByName $root $name
    if (-not $el) { throw "No se encontró el botón '$name'" }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Select-Tab($root, [string]$name) {
    $el = Find-ByName $root $name
    $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
}
function Wait-Status($root, [string]$pattern, [int]$seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $texts = $root.FindAll($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))
        foreach ($t in $texts) { if ($t.Current.Name -match $pattern) { return $t.Current.Name } }
        Start-Sleep -Milliseconds 250
    }
    throw "Tiempo agotado esperando '$pattern'"
}

$env:DOTNET_ROOT = if ($env:DOTNET_ROOT) { $env:DOTNET_ROOT } else { "C:\Tools\dotnet" }
$proc = Start-Process -FilePath $Exe -PassThru
try {
    Start-Sleep -Seconds 4
    $win = $AE::RootElement.FindFirst($TS::Children, [System.Windows.Automation.PropertyCondition]::new($AE::ProcessIdProperty, $proc.Id))

    # Tipo de conexión = Simulador
    $combo = $win.FindFirst($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox))
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 300
    $typeName = if ($DeepSearch) { "Simulador: vehículo K-line difícil (para probar la búsqueda profunda)" } else { "Simulador (sin adaptador)" }
    (Find-ByName $combo $typeName).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300

    if ($DeepSearch) {
        # Protocolo = Búsqueda profunda (último ComboBox visible de la pestaña Conexión)
        $combos = $win.FindAll($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox))
        $protocolCombo = $combos[$combos.Count - 1]
        $protocolCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        Start-Sleep -Milliseconds 300
        $items = $protocolCombo.FindAll($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))
        $deep = $items | Where-Object { $_.Current.Name -like 'Búsqueda profunda*' } | Select-Object -First 1
        if (-not $deep) { throw "No se encontró la opción 'Búsqueda profunda'" }
        $deep.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 300
    }

    Invoke-Button $win "Conectar"
    if ($DeepSearch) {
        "Estado: " + (Wait-Status $win '^Conectado con la variante' 60)
        "Proto.: " + (Wait-Status $win 'Variante:')
    } else {
        "Estado: " + (Wait-Status $win '^Conectado usando')
    }

    Select-Tab $win "  Códigos de falla  "
    Invoke-Button $win "Leer códigos"
    "Estado: " + (Wait-Status $win 'código\(s\)\.$|Sin códigos')
    "MIL:    " + (Wait-Status $win '^Luz de falla')
    $grid = $win.FindFirst($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataGrid))
    $rows = $grid.GetCurrentPattern([System.Windows.Automation.GridPattern]::Pattern)
    for ($r = 0; $r -lt $rows.Current.RowCount; $r++) {
        $cells = 0..3 | ForEach-Object { $rows.GetItem($r, $_).Current.Name }
        "  DTC:  " + ($cells -join " | ")
    }

    Select-Tab $win "  Vehículo  "
    Invoke-Button $win "Leer VIN y monitores"
    "Estado: " + (Wait-Status $win '^Información del vehículo actualizada')
    $vin = $win.FindAll($TS::Descendants, [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)) |
        ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } | Where-Object { $_ -match '^[A-Z0-9]{17}$' } | Select-Object -First 1
    "VIN:    $vin"
    "Monit.: " + (Wait-Status $win 'Encendido por')
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
}
