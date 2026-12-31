# Builds Straznik.exe with the C# compiler that ships with Windows (.NET Framework 4.8). Downloads nothing.
param([string]$Out)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'csc.exe from .NET Framework 4.x was not found.' }
if (-not $Out) { $Out = Join-Path $here 'Straznik.exe' }
$src = Get-ChildItem (Join-Path $here 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /unsafe+ /codepage:65001 /warn:4 `
    "/out:$Out" "/win32manifest:$(Join-Path $here 'src\app.manifest')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
    /r:System.Management.dll /r:System.IO.Compression.dll /r:Microsoft.CSharp.dll `
    "/resource:$(Join-Path $here 'lang\pl.txt'),pl.txt" `
    "/resource:$(Join-Path $here 'rules\profiles.txt'),profiles.txt" `
    $src
if ($LASTEXITCODE -ne 0) { throw "Build failed (code $LASTEXITCODE). If Straznik is running, close it first." }
Write-Output "Done: $Out"
