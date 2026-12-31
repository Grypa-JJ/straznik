# Builds Straznik.exe with the C# compiler that ships with Windows (.NET Framework 4.8). Downloads nothing.
param([string]$Out)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'csc.exe from .NET Framework 4.x was not found.' }
if (-not $Out) { $Out = Join-Path $here 'Straznik.exe' }
$wpf = Join-Path (Split-Path $csc) 'WPF'
$src = Get-ChildItem (Join-Path $here 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /unsafe+ /codepage:65001 /warn:4 `
    "/out:$Out" "/win32manifest:$(Join-Path $here 'src\app.manifest')" "/win32icon:$(Join-Path $here 'look\straznik.ico')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
    /r:System.Management.dll /r:System.IO.Compression.dll /r:Microsoft.CSharp.dll /r:System.Xaml.dll `
    "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" "/r:$wpf\WindowsFormsIntegration.dll" "/r:$wpf\UIAutomationTypes.dll" "/r:$wpf\UIAutomationProvider.dll" `
    "/resource:$(Join-Path $here 'lang\pl.txt'),pl.txt" `
    "/resource:$(Join-Path $here 'rules\profiles.txt'),profiles.txt" `
    "/resource:$(Join-Path $here 'look\cat.xaml'),cat.xaml" `
    "/resource:$(Join-Path $here 'look\home.xaml'),home.xaml" `
    "/resource:$(Join-Path $here 'look\page.xaml'),page.xaml" `
    "/resource:$(Join-Path $here 'look\question.xaml'),question.xaml" `
    "/resource:$(Join-Path $here 'look\styles.xaml'),styles.xaml" `
    "/resource:$(Join-Path $here 'look\straznik.ico'),straznik.ico" `
    $src
if ($LASTEXITCODE -ne 0) { throw "Build failed (code $LASTEXITCODE). If Straznik is running, close it first." }
Write-Output "Done: $Out"
