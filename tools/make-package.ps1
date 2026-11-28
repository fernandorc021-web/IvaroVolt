# Arma la carpeta lista para enviar: paquete\IvaroVolt-v<versión>\ y su .zip.
# Requiere haber publicado antes: dotnet publish IvaroVolt.csproj -c Release -o dist
# y haber ejecutado las pruebas (generan la captura del panel en %TEMP%\ivarovolt-test\panel.png).
param([string]$PanelImage = (Join-Path $env:TEMP 'ivarovolt-test\panel.png'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'dist\IvaroVolt.exe'
if (-not (Test-Path $exe)) { throw "No existe $exe. Ejecuta antes dotnet publish." }
if (-not (Test-Path $PanelImage)) { throw "No existe $PanelImage. Ejecuta antes: dotnet run --project tests -c Release" }

$version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''
$name = "IvaroVolt-v$version"
$out = Join-Path $root "paquete\$name"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null

# Icono de 256 px: la última entrada del .ico es un PNG
$ico = [IO.File]::ReadAllBytes((Join-Path $root 'assets\ivarovolt.ico'))
$count = [BitConverter]::ToUInt16($ico, 4)
$entry = 6 + 16 * ($count - 1)
$len = [BitConverter]::ToUInt32($ico, $entry + 8)
$off = [BitConverter]::ToUInt32($ico, $entry + 12)
$iconPng = New-Object byte[] $len
[Array]::Copy($ico, $off, $iconPng, 0, $len)

$html = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'guia-template.html'), [Text.Encoding]::UTF8)
$html = $html.Replace('{{ICON}}', [Convert]::ToBase64String($iconPng))
$html = $html.Replace('{{PANEL}}', [Convert]::ToBase64String([IO.File]::ReadAllBytes($PanelImage)))
$iconsImage = Join-Path (Split-Path $PanelImage -Parent) 'iconos-barra.png'
$html = $html.Replace('{{ICONS}}', [Convert]::ToBase64String([IO.File]::ReadAllBytes($iconsImage)))
$html = $html.Replace('{{VERSION}}', $version)

$utf8 = New-Object Text.UTF8Encoding($true)
[IO.File]::WriteAllText((Join-Path $out 'Guía de IvaroVolt.html'), $html, $utf8)
Copy-Item $exe (Join-Path $out 'IvaroVolt.exe')
# La licencia obliga a acompañar cada copia con sus términos y el aviso de copyright.
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt')

$leeme = @"
IvaroVolt $version
Creado por Fernando
==============================

1. Abre "Guía de IvaroVolt.html" (se abre en el navegador): instalación, uso,
   qué hacer si algo falla y cómo funciona.

2. Para empezar ya: copia esta carpeta a Documentos y abre IvaroVolt.exe.
   Si Windows avisa, pulsa "Más información" -> "Ejecutar de todas formas".
   Los iconos aparecen junto al reloj (flecha ^ si no se ven).

3. ¿Algo no funciona o tu dispositivo no aparece? Clic derecho en el icono ->
   "Generar diagnóstico..." y adjunta el archivo del Escritorio en
   https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose

https://github.com/fernandorc021-web/IvaroVolt · © 2026 Fernando
"@
[IO.File]::WriteAllText((Join-Path $out 'LÉEME.txt'), $leeme, $utf8)

$zip = Join-Path $root "paquete\$name.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $out -DestinationPath $zip -CompressionLevel Optimal
Get-ChildItem $out | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 2) } }
"Carpeta: $out"
"Zip:     $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
