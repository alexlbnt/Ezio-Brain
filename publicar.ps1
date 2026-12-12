# Publica o núcleo e a ilha numa pasta só (publish\), framework-dependent (usa o .NET 10 instalado).
# A ilha procura o EzioHost.exe na própria pasta; a chave Run do "Abrir ao iniciar" aponta para cá.
$ErrorActionPreference = 'Stop'

$saida = Join-Path $PSScriptRoot 'publish'

foreach ($projeto in 'src\EzioHost', 'src\Ezio.Ilha') {
    dotnet publish (Join-Path $PSScriptRoot $projeto) -c Release -o $saida --self-contained false
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Falha ao publicar $projeto."
        exit $LASTEXITCODE
    }
}

Write-Host ''
Write-Host "Pronto: $(Join-Path $saida 'Ezio.Ilha.exe')"
