# Copia os logs reais do Ezio (de %LOCALAPPDATA%) para uma pasta do projeto, para análise.
$origem = Join-Path $env:LOCALAPPDATA 'Ezio\logs'
$destino = Join-Path $PSScriptRoot '.logs-copia'
New-Item -ItemType Directory -Force $destino | Out-Null
Copy-Item (Join-Path $origem '*.log') $destino -Force
Get-ChildItem $destino | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
