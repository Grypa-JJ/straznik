# Measures what protection costs: processor, memory and lost events while the computer is idle, copies many files and compiles.
param([string]$Exe = '.\Straznik.exe')
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
if (-not $env:GITHUB_ACTIONS) { throw 'This script fills the disk with test files. It only runs on GitHub Actions.' }
$inv = [Globalization.CultureInfo]::InvariantCulture
# The middle of three runs, each on a clean start, so that one hiccup does not decide.
function Time($do, $before) { $t = 1..3 | ForEach-Object { if ($before) { & $before }; (Measure-Command $do).TotalSeconds } | Sort-Object; $t[1] }
function Phase($name, $do, $before) {
    # The same work without and with Straznik, so that the slowdown can be seen.
    $plain = if ($name -ne 'idle') { Time $do $before } else { 0 }
    $out = Join-Path $env:RUNNER_TEMP "load-$name.tsv"; $stop = "$out.stop"
    $rec = Start-Process (Resolve-Path $Exe) "--record --out `"$out`" --stop `"$stop`" --seconds 600" -PassThru; Start-Sleep 4
    $with = if ($name -ne 'idle') { Time $do $before } else { (Measure-Command $do).TotalSeconds }
    Set-Content $stop 'x'; $null = $rec.WaitForExit(15000)
    $l = @(Import-Csv "$out.load" -Delimiter "`t" | Select-Object -Skip 2); $cpu = $l | ForEach-Object { [double]::Parse($_.'cpu percent of one core', $inv) }
    "{0,-22} without {1,6:0.0} s, with {2,6:0.0} s | CPU average {3,5:0.0}% of one core, highest {4,4:0}% | memory {5} MB | events {6}, lost {7}" -f $name, $plain, $with, ($cpu | Measure-Object -Average).Average, ($cpu | Measure-Object -Maximum).Maximum,
        ($l.'memory MB' | ForEach-Object { [int]$_ } | Measure-Object -Maximum).Maximum, $l[-1].events, $l[-1].lost
    Get-Content $out -Encoding UTF8 | Where-Object { $_ -notlike '#*' } | ForEach-Object { "    seen: $_" }
}
$src = Join-Path $env:RUNNER_TEMP 'many'; New-Item -ItemType Directory -Force $src | Out-Null
$py = Get-Item 'C:\hostedtoolcache\windows\Python\3*\x64' | Select-Object -Last 1
robocopy $py.FullName $src /E /NFL /NDL /NP /NJH /NJS | Out-Null
"test folder: $((Get-ChildItem $src -Recurse -File).Count) files, cores: $env:NUMBER_OF_PROCESSORS"
Phase 'idle' { Start-Sleep 40 }
Phase 'copy many files' { robocopy $src "$src-copy" /E /NFL /NDL /NP /NJH /NJS /MT:8 | Out-Null } { Remove-Item "$src-copy" -Recurse -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }
Phase 'compile' { 1..12 | ForEach-Object { ./build.ps1 -Out (Join-Path $env:RUNNER_TEMP "b$_.exe") | Out-Null } }
Phase 'search in files' { Get-ChildItem $src -Recurse -File -Include *.py | Select-String -Pattern 'zzzz' -SimpleMatch | Out-Null }
exit 0
