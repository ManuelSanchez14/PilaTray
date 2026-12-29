# Compila PilaTray.exe en .\dist (o en la carpeta que indiques con -Out).
# No hace falta instalar nada: usa el compilador de C# que trae Windows.
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$exe = Join-Path $Out 'PilaTray.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object FullName
& $csc /nologo /codepage:65001 /target:winexe /optimize+ "/out:$exe" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll @src
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar. Si PilaTray está abierto, ciérralo (clic derecho > Salir) y repite.' }
Write-Host "OK -> $exe"
