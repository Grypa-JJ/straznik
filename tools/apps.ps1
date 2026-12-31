# Counts false alarms: installs ordinary apps, uses them the way people do, and lists everything Straznik would have reported.
# Meant for a throwaway machine (GitHub Actions). It installs programs and fills Documents with made-up files, so do not run it at home.
param([string]$Group = 'talk', [string]$Exe = '.\Straznik.exe', [int]$Seconds = 20)
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
if (-not $env:GITHUB_ACTIONS) { throw 'This script changes the computer it runs on. It only runs on GitHub Actions.' }
$docs = [Environment]::GetFolderPath('MyDocuments'); $pics = [Environment]::GetFolderPath('MyPictures')
$pf = $env:ProgramFiles; $px = ${env:ProgramFiles(x86)}; $la = $env:LOCALAPPDATA; $ra = $env:APPDATA
$ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.*' } | Select-Object -First 1).IPAddress

# ---- made-up files, so that apps have something to find ----
Add-Type -AssemblyName System.Drawing
$rnd = New-Object Random 7
New-Item -ItemType Directory -Force "$docs\Work", "$pics\Trip", "$env:USERPROFILE\.ssh" | Out-Null
1..150 | ForEach-Object { Set-Content "$docs\Work\note$_.txt" ("Meeting notes $_`r`n" + ('Lorem ipsum dolor sit amet. ' * $rnd.Next(100, 900))) }
1..60 | ForEach-Object { Set-Content "$docs\Work\table$_.csv" ("id;name;amount`r`n" + ((1..$rnd.Next(50, 500) | ForEach-Object { "$_;person $_;$($rnd.Next(1000))" }) -join "`r`n")) }
1..80 | ForEach-Object {
    $b = New-Object Drawing.Bitmap 900, 600; $g = [Drawing.Graphics]::FromImage($b)
    1..60 | ForEach-Object { $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($rnd.Next(256), $rnd.Next(256), $rnd.Next(256)))), $rnd.Next(900), $rnd.Next(600), 90, 60) }
    $g.Dispose(); $b.Save("$pics\Trip\photo$_.jpg", [Drawing.Imaging.ImageFormat]::Jpeg); $b.Dispose()
}
if (-not (Test-Path "$env:USERPROFILE\.ssh\id_ed25519")) { cmd /c "ssh-keygen -q -t ed25519 -N """" -f ""$env:USERPROFILE\.ssh\id_ed25519""" 2>$null }

function App($Name, $Choco, $Winget, $Path, $Arguments, $Do) { [pscustomobject]@{ Name = $Name; Choco = $Choco; Winget = $Winget; Path = $Path; Arguments = $Arguments; Do = $Do } }
$groups = @{
    talk = @(
        (App 'Chrome' '' '' "$pf\Google\Chrome\Application\chrome.exe" 'https://example.com')
        (App 'Edge' '' '' "$px\Microsoft\Edge\Application\msedge.exe" 'https://example.com')
        (App 'Firefox' '' '' "$pf\Mozilla Firefox\firefox.exe" 'https://example.com')
        (App 'Brave' 'brave' 'Brave.Brave' "$pf\BraveSoftware\Brave-Browser\Application\brave.exe" 'https://example.com')
        (App 'Opera' 'opera' 'Opera.Opera' "$la\Programs\Opera\opera.exe|$pf\Opera\opera.exe" 'https://example.com')
        (App 'Vivaldi' 'vivaldi' 'Vivaldi.Vivaldi' "$la\Vivaldi\Application\vivaldi.exe|$pf\Vivaldi\Application\vivaldi.exe" 'https://example.com')
        (App 'Discord' 'discord' 'Discord.Discord' "$la\Discord\app-*\Discord.exe" '')
        (App 'Slack' 'slack' 'SlackTechnologies.Slack' "$pf\Slack\slack.exe|$la\slack\slack.exe" '')
        (App 'Telegram' 'telegram' 'Telegram.TelegramDesktop' "$ra\Telegram Desktop\Telegram.exe" '')
        (App 'Signal' 'signal' 'OpenWhisperSystems.Signal' "$la\Programs\signal-desktop\Signal.exe" '')
        (App 'Zoom' 'zoom' 'Zoom.Zoom' "$pf\Zoom\bin\Zoom.exe|$ra\Zoom\bin\Zoom.exe" '')
        (App 'Thunderbird' 'thunderbird' 'Mozilla.Thunderbird' "$pf\Mozilla Thunderbird\thunderbird.exe" ''))
    backup = @(
        (App '7-Zip: pack Documents' '' '' "$pf\7-Zip\7z.exe" '' { & $exe a "$env:TEMP\docs.7z" "$docs\*" | Out-Null; & $exe x "$env:TEMP\docs.7z" "-o$env:TEMP\out" -y | Out-Null })
        (App 'Windows: zip Documents' '' '' "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '' { & $exe -NoProfile -Command "Compress-Archive -Force '$docs\Work' '$env:TEMP\work.zip'" })
        (App 'Robocopy: copy Documents' '' '' "$env:SystemRoot\System32\Robocopy.exe" '' { & $exe $docs C:\copy1 /E /NFL /NDL /NP | Out-Null })
        (App 'rclone: upload Documents' 'rclone' 'Rclone.Rclone' "$env:ChocolateyInstall\bin\rclone.exe|$la\Microsoft\WinGet\Links\rclone.exe" '' {
            New-Item -ItemType Directory -Force C:\srv | Out-Null
            Start-Process $exe "serve webdav --addr ${ip}:8088 C:\srv" -WindowStyle Hidden; Start-Sleep 3
            & $exe copy $docs ":webdav:docs" --webdav-url "http://${ip}:8088" 2>&1 | Out-Null })
        (App 'restic: back up over the network' 'restic' 'restic.restic' "$env:ChocolateyInstall\bin\restic.exe|$la\Microsoft\WinGet\Links\restic.exe" '' {
            New-Item -ItemType Directory -Force C:\srv2 | Out-Null; $env:RESTIC_PASSWORD = 'made-up'
            Start-Process "$env:ChocolateyInstall\bin\rclone.exe" "serve restic --addr ${ip}:8089 C:\srv2" -WindowStyle Hidden; Start-Sleep 3
            & $exe -r "rest:http://${ip}:8089/" init 2>&1 | Out-Null; & $exe -r "rest:http://${ip}:8089/" backup $docs $pics 2>&1 | Out-Null })
        (App 'Duplicati' 'duplicati' 'Duplicati.Duplicati' "$pf\Duplicati 2\Duplicati.CommandLine.exe" '' { & $exe backup 'file://C:\dup' $docs --no-encryption=true 2>&1 | Out-Null })
        (App 'Syncthing' 'syncthing' 'Syncthing.Syncthing' "$env:ChocolateyInstall\bin\syncthing.exe|$env:ChocolateyInstall\lib\syncthing\tools\*\syncthing.exe" '--no-browser')
        (App 'Dropbox' 'dropbox' 'Dropbox.Dropbox' "$px\Dropbox\Client\Dropbox.exe|$pf\Dropbox\Client\Dropbox.exe" '')
        (App 'Google Drive' 'googledrive' 'Google.GoogleDrive' "$pf\Google\Drive File Stream\*\GoogleDriveFS.exe" '')
        (App 'Nextcloud' 'nextcloud-client' 'Nextcloud.NextcloudDesktop' "$pf\Nextcloud\nextcloud.exe" '')
        (App 'Everything' 'everything' 'voidtools.Everything' "$pf\Everything\Everything.exe" '')
        (App 'Defender: scan Documents' '' '' "$pf\Windows Defender\MpCmdRun.exe" '' { & $exe -Scan -ScanType 3 -File $docs 2>&1 | Out-Null }))
    dev = @(
        (App 'Git: commit and push Documents' '' '' "$pf\Git\cmd\git.exe" '' {
            New-Item -ItemType Directory -Force C:\gitsrv | Out-Null; & $exe init --bare C:\gitsrv\d.git 2>&1 | Out-Null
            Start-Process $exe "daemon --export-all --enable=receive-pack --base-path=C:\gitsrv --listen=$ip --reuseaddr" -WindowStyle Hidden; Start-Sleep 2
            Push-Location $docs; & $exe init 2>&1 | Out-Null; & $exe add -A 2>&1 | Out-Null; & $exe -c user.name=x -c user.email=x@example.com commit -m x 2>&1 | Out-Null
            # without the setting a push to this small server never ends on Windows
            $push = Start-Process $exe "-c sendpack.sideband=false push git://$ip/d.git HEAD:refs/heads/x" -WindowStyle Hidden -PassThru
            if (-not $push.WaitForExit(60000)) { $push.Kill(); Write-Output 'the push did not end in a minute' }
            Pop-Location })
        (App 'Python: read a folder of tables' '' '' "$env:pythonLocation\python.exe|C:\hostedtoolcache\windows\Python\3*\x64\python.exe" '' { & $exe -c "import glob,csv,os,sys;print(sum(len(list(csv.reader(open(f)))) for f in glob.glob(os.path.join(sys.argv[1],'*.csv'))))" "$docs\Work" | Out-Null })
        (App 'Node: npm install' '' '' "$pf\nodejs\npm.cmd" '' { New-Item -ItemType Directory -Force "$docs\web" | Out-Null; Push-Location "$docs\web"; & $exe init -y 2>&1 | Out-Null; & $exe install express typescript eslint 2>&1 | Out-Null; Pop-Location })
        (App '.NET: build a project' '' '' "$pf\dotnet\dotnet.exe" '' { & $exe new console -o "$docs\app" 2>&1 | Out-Null; & $exe build "$docs\app" -nodeReuse:false -p:UseSharedCompilation=false 2>&1 | Out-Null })
        (App 'ssh with a key' '' '' "$env:SystemRoot\System32\OpenSSH\ssh.exe" '' { & $exe -o BatchMode=yes -o StrictHostKeyChecking=no -o ConnectTimeout=8 git@github.com 2>&1 | Out-Null })
        (App 'VS Code: open Documents' 'vscode' 'Microsoft.VisualStudioCode' "$pf\Microsoft VS Code\Code.exe|$la\Programs\Microsoft VS Code\Code.exe" "`"$docs`"")
        (App 'PuTTY' 'putty.install' 'PuTTY.PuTTY' "$pf\PuTTY\putty.exe" '')
        (App 'WinSCP' 'winscp.install' 'WinSCP.WinSCP' "$px\WinSCP\WinSCP.exe" '')
        (App 'KeePassXC: open a database' 'keepassxc' 'KeePassXCTeam.KeePassXC' "$pf\KeePassXC\KeePassXC.exe" '' {
            & "$pf\KeePassXC\keepassxc-cli.exe" db-create --set-key-file "$env:TEMP\made-up.key" "$docs\passwords.kdbx" 2>&1 | Out-Null
            Start-Process $exe "--keyfile `"$env:TEMP\made-up.key`" `"$docs\passwords.kdbx`""; Start-Sleep 12 })
        (App 'Bitwarden' 'bitwarden' 'Bitwarden.Bitwarden' "$la\Programs\Bitwarden\Bitwarden.exe|$pf\Bitwarden\Bitwarden.exe" '')
        (App 'GitHub Desktop' 'github-desktop' 'GitHub.GitHubDesktop' "$la\GitHubDesktop\GitHubDesktop.exe" '')
        (App 'Postman' 'postman' 'Postman.Postman' "$la\Postman\Postman.exe" ''))
    media = @(
        (App 'LibreOffice: convert 60 tables to PDF' 'libreoffice-fresh' 'TheDocumentFoundation.LibreOffice' "$pf\LibreOffice\program\soffice.exe" '' { Push-Location "$docs\Work"; $p = Start-Process $exe "--headless --convert-to pdf --outdir `"$docs\pdf`" $((1..60 | ForEach-Object { "table$_.csv" }) -join ' ')" -PassThru; $p.WaitForExit(90000) | Out-Null; Pop-Location })
        (App 'ImageMagick: resize 80 photos in place' 'imagemagick.app' 'ImageMagick.ImageMagick' "$pf\ImageMagick*\magick.exe" '' { & $exe mogrify -resize 50% "$pics\Trip\*.jpg" 2>&1 | Out-Null })
        (App 'IrfanView: convert 80 photos' 'irfanview' 'IrfanSkiljan.IrfanView' "$pf\IrfanView\i_view64.exe" '' { $p = Start-Process $exe "`"$pics\Trip\*.jpg`" /convert=`"$pics\Small\*.png`"" -PassThru; $p.WaitForExit(60000) | Out-Null })
        (App 'ffmpeg: video from photos' 'ffmpeg' 'Gyan.FFmpeg' "$env:ChocolateyInstall\bin\ffmpeg.exe|$la\Microsoft\WinGet\Links\ffmpeg.exe" '' { & $exe -y -loglevel error -i "$pics\Trip\photo%d.jpg" "$env:TEMP\trip.mp4" 2>&1 | Out-Null })
        (App 'Notepad++' 'notepadplusplus.install' 'Notepad++.Notepad++' "$pf\Notepad++\notepad++.exe" "`"$docs\Work\note1.txt`" `"$docs\Work\note2.txt`"")
        (App 'SumatraPDF' 'sumatrapdf.install' 'SumatraPDF.SumatraPDF' "$pf\SumatraPDF\SumatraPDF.exe|$la\SumatraPDF\SumatraPDF.exe" "`"$docs\pdf\table1.pdf`"")
        (App 'GIMP' 'gimp' 'GIMP.GIMP' "$pf\GIMP *\bin\gimp-?.exe|$pf\GIMP *\bin\gimp-?.*.exe" "`"$pics\Trip\photo1.jpg`"")
        (App 'VLC' 'vlc' 'VideoLAN.VLC' "$pf\VideoLAN\VLC\vlc.exe" "`"$env:TEMP\trip.mp4`"")
        (App 'Audacity' 'audacity' 'Audacity.Audacity' "$pf\Audacity\Audacity.exe" '')
        (App 'OBS Studio' 'obs-studio' 'OBSProject.OBSStudio' "$pf\obs-studio\bin\64bit\obs64.exe" '')
        (App 'calibre' 'calibre' 'calibre.calibre' "$pf\Calibre2\calibre.exe" '')
        (App 'ShareX' 'sharex' 'ShareX.ShareX' "$pf\ShareX\ShareX.exe" ''))
    ai = @(
        (App 'Claude' '' 'Anthropic.Claude' "$la\AnthropicClaude\claude.exe|$la\AnthropicClaude\app-*\claude.exe" '')
        (App 'Cursor: open Documents' 'cursoride' 'Anysphere.Cursor' "$la\Programs\cursor\Cursor.exe|$pf\cursor\Cursor.exe" "`"$docs`"")
        (App 'Windsurf: open Documents' '' 'Codeium.Windsurf' "$la\Programs\Windsurf\Windsurf.exe" "`"$docs`"")
        (App 'Ollama' 'ollama' 'Ollama.Ollama' "$la\Programs\Ollama\ollama app.exe" '')
        (App 'LM Studio' 'lm-studio' 'ElementLabs.LMStudio' "$la\Programs\LM Studio\LM Studio.exe|$pf\LM Studio\LM Studio.exe" '')
        (App 'Jan' '' 'Jan.Jan' "$la\Programs\jan\Jan.exe|$la\Jan\Jan.exe" '')
        (App 'Obsidian: open Documents' 'obsidian' 'Obsidian.Obsidian' "$la\Programs\Obsidian\Obsidian.exe|$pf\Obsidian\Obsidian.exe" '')
        (App 'Notion' 'notion' 'Notion.Notion' "$la\Programs\Notion\Notion.exe" '')
        (App 'Spotify' 'spotify' 'Spotify.Spotify' "$ra\Spotify\Spotify.exe" '')
        (App 'Steam' 'steam-client' 'Valve.Steam' "$px\Steam\steam.exe" '')
        (App 'Epic Games Launcher' 'epicgameslauncher' 'EpicGames.EpicGamesLauncher' "$px\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe|$pf\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe" '')
        (App 'qBittorrent' 'qbittorrent' 'qBittorrent.qBittorrent' "$pf\qBittorrent\qbittorrent.exe" ''))
    sync = @(
        (App 'OneDrive' '' 'Microsoft.OneDrive' "$la\Microsoft\OneDrive\OneDrive.exe|$pf\Microsoft OneDrive\OneDrive.exe" '')
        (App 'MEGAsync' 'megasync' 'Mega.MEGASync' "$la\MEGAsync\MEGAsync.exe|$pf\MEGAsync\MEGAsync.exe" '')
        (App 'pCloud Drive' 'pcloud' 'pCloudAG.pCloudDrive' "$pf\pCloud Drive\pCloud.exe" '')
        (App 'Box Drive' 'box-drive' 'Box.Box' "$pf\Box\Box\Box.exe" '')
        (App 'Proton Drive' 'protondrive' 'Proton.ProtonDrive' "$pf\Proton\Drive\ProtonDrive.exe|$la\Programs\Proton\Drive\ProtonDrive.exe" '')
        (App 'FreeFileSync' 'freefilesync' '' "$pf\FreeFileSync\FreeFileSync.exe" '')
        (App 'Kopia' 'kopiaui' 'Kopia.KopiaUI' "$la\Programs\KopiaUI\KopiaUI.exe|$pf\KopiaUI\KopiaUI.exe" ''))
}

function Find($patterns) { foreach ($p in $patterns -split '\|') { $f = Get-Item $p -ErrorAction SilentlyContinue | Select-Object -Last 1; if ($f) { return $f.FullName } } }
function NewProcesses($before) { Get-Process | Where-Object { $before -notcontains $_.Id -and $_.Id -ne $rec.Id -and $_.Id -ne $PID } }

$out = Join-Path $env:RUNNER_TEMP 'seen.tsv'; $stop = Join-Path $env:RUNNER_TEMP 'stop.txt'
$rec = Start-Process (Resolve-Path $Exe) "--record --out `"$out`" --stop `"$stop`" --seconds 2400" -PassThru
Start-Sleep 3
if ($rec.HasExited) { Write-Output 'The recorder did not start'; exit 1 }
$hasWinget = [bool](Get-Command winget -ErrorAction SilentlyContinue)
Write-Output "== APPS ($Group)"
foreach ($a in $groups[$Group]) {
    Write-Output "...$($a.Name)"
    $t = Get-Date; $exe = Find $a.Path
    if (-not $exe -and $a.Choco) { & choco install $a.Choco -y --no-progress --limit-output --timeout 240 2>&1 | Out-Null; $exe = Find $a.Path }
    if (-not $exe -and $a.Winget -and $hasWinget) { & winget install --id $a.Winget -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1 | Out-Null; $exe = Find $a.Path }
    if (-not $exe) { "NOT INSTALLED  $($a.Name)"; continue }
    $before = (Get-Process).Id; $start = Get-Date
    if ($a.Do) { & $a.Do; $alive = 'did its job' }
    else {
        if ($a.Arguments) { Start-Process $exe $a.Arguments } else { Start-Process $exe }
        Start-Sleep $Seconds
        $n = @(NewProcesses $before).Count; $alive = if ($n) { "$n processes" } else { 'EXITED EARLY' }
    }
    $sig = Get-AuthenticodeSignature $exe; $signed = "$($sig.Status) $(if ($sig.SignerCertificate) { $sig.SignerCertificate.GetNameInfo(0, $false) })".Trim()
    "{0,-14} {1}  [{2:HH:mm:ss}-{3:HH:mm:ss}] signature: {4}, installed in {5:0} s" -f $alive, $a.Name, $start, (Get-Date), $signed, ($start - $t).TotalSeconds
    Start-Sleep 2
    NewProcesses $before | Where-Object { $_.ProcessName -notmatch '^(svchost|conhost|MsMpEng|choco|WmiPrvSE|rclone)$' } | Stop-Process -Force -ErrorAction SilentlyContinue
}
Set-Content $stop 'x'; $null = $rec.WaitForExit(15000)
Write-Output '== SEEN'; Get-Content $out -Encoding UTF8
Write-Output '== LOAD'
$l = Import-Csv "$out.load" -Delimiter "`t"; $cpu = $l | ForEach-Object { [double]::Parse($_.'cpu percent of one core', [Globalization.CultureInfo]::InvariantCulture) }
"average CPU {0:0.0}% of one core, highest second {1:0}%, memory {2}-{3} MB, cores {4}" -f ($cpu | Measure-Object -Average).Average, ($cpu | Measure-Object -Maximum).Maximum, ($l.'memory MB' | ForEach-Object { [int]$_ } | Measure-Object -Minimum).Minimum, ($l.'memory MB' | ForEach-Object { [int]$_ } | Measure-Object -Maximum).Maximum, $env:NUMBER_OF_PROCESSORS
exit 0
