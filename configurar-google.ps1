# Guarda nos user-secrets o cliente OAuth do Google baixado como JSON. Não mostra a chave.
param(
    [string]$Json,
    [string]$Projeto = (Join-Path $PSScriptRoot 'src\EzioHost')
)
$ErrorActionPreference = 'Stop'

if (-not $Json) {
    $achado = Get-ChildItem (Join-Path $env:USERPROFILE 'Downloads') -Filter 'client_secret*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $achado) { Write-Host 'Não achei nenhum client_secret*.json em Downloads. Use: .\configurar-google.ps1 -Json "<caminho>"'; exit 1 }
    $Json = $achado.FullName
}
$cliente = (Get-Content $Json -Raw -Encoding UTF8 | ConvertFrom-Json).installed
if (-not $cliente.client_id -or -not $cliente.client_secret) { Write-Host 'Esse JSON não é de um aplicativo para computador (Desktop app).'; exit 1 }

# Pela entrada padrão, para a chave não aparecer na linha de comando.
@{ 'Google:ClientId' = $cliente.client_id; 'Google:ClientSecret' = $cliente.client_secret } | ConvertTo-Json | dotnet user-secrets set --project $Projeto | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host 'Não consegui guardar a chave.'; exit 1 }

Write-Host "Chave guardada, a partir de $Json"
Write-Host 'Agora apague esse arquivo, feche e abra o Ezio, e diga: "Ezio, conecta a minha conta Google".'
