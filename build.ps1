# Buduje Straznik.exe kompilatorem wbudowanym w Windows (.NET Framework 4.8). Niczego nie pobiera.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'Brak csc.exe z .NET Framework 4.x.' }
$out = Join-Path $here 'Straznik.exe'
$src = Get-ChildItem (Join-Path $here 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /unsafe+ /codepage:65001 /warn:4 `
    "/out:$out" "/win32manifest:$(Join-Path $here 'src\app.manifest')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll `
    $src
if ($LASTEXITCODE -ne 0) { throw "Kompilacja nie powiodla sie (kod $LASTEXITCODE)." }
Write-Output "Gotowe: $out"
