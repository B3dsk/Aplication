@echo off
title VCK-METROLOGY CENTER - DEV - LEN NA VYVOJ
setlocal
set "CCKMC_LAUNCHER=%~f0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -Command "try { $s=[IO.File]::ReadAllText($env:CCKMC_LAUNCHER); & ([ScriptBlock]::Create(($s -split '(?m)^# CCKMC-START\r?\n',2)[1])) } catch { Write-Host $_.Exception.Message; exit 1 }"
if errorlevel 1 (pause & exit /b 1)
exit /b 0
# CCKMC-START
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
Write-Host 'VCK-METROLOGY CENTER | DEV - LEN NA VYVOJ A TESTOVANIE' -ForegroundColor Yellow
Write-Host 'Pouzivajte iba anonymizovane testovacie udaje.'
Write-Host '1  Aplikacia bez servera (predvolene)'
Write-Host '2  Aplikacia + DEV server pre mobil'
Write-Host '3  Len DEV server'
Write-Host '0  Koniec'
do {
    $mode=Read-Host 'Volba [1]'
    if ($null -eq $mode -or $mode -eq '0') { return }
    if ($mode -eq '') { $mode='1' }
} until ($mode -in '1','2','3')
if ($mode -ne '1') {
    Write-Host 'Server: iba doveryhodna sukromna siet, HTTP bez sifrovania, port 8765.' -ForegroundColor Yellow
}
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
$base=Join-Path $env:LOCALAPPDATA 'VCK-METROLOGY CENTER'
$legacyBase=Join-Path $env:LOCALAPPDATA 'CCK-MC'
$localName='VCK-METROLOGY-CENTER-win-x64.zip'
$cache=Join-Path $base 'versions'
$pointer=Join-Path $base 'current.txt'
$lockName=if ($mode -eq '3') { 'Local\VCK_ServerOnly' } else { 'Local\CCKMC_Launcher' }
$mutex=New-Object Threading.Mutex($false,$lockName)
$locked=$false
$work=$null
function Find-Verified($hash) {
    if ($hash -notmatch '^[A-Fa-f0-9]{64}$') { return $null }
    $folder=Join-Path $cache $hash
    $archive=Join-Path $folder $localName
    # Reuse an existing installation without touching its database or removing its offline copy.
    if (!(Test-Path -LiteralPath $archive -PathType Leaf)) {
        $legacy=Join-Path (Join-Path (Join-Path $legacyBase 'versions') $hash) 'CCK-MC-win-x64.zip'
        if (!(Test-Path -LiteralPath $legacy -PathType Leaf)) { return $null }
        if ((Get-FileHash -LiteralPath $legacy -Algorithm SHA256).Hash -ne $hash) { return $null }
        New-Item -ItemType Directory -Force $folder | Out-Null
        Copy-Item -LiteralPath $legacy -Destination $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $hash) { return $null }
    return $archive
}
try {
    try { $locked=$mutex.WaitOne(120000) } catch [Threading.AbandonedMutexException] { $locked=$true }
    if (!$locked) { throw 'Another launcher is running.' }
    New-Item -ItemType Directory -Force $cache | Out-Null
    $env:VCK_UPDATE_RESTART='1'
    do {
        $restart=$false
        $archive=$null
        Write-Host 'VCK-METROLOGY CENTER: Checking desktop development release...'
        try {
            $release=Invoke-RestMethod -Uri 'https://api.github.com/repos/B3dsk/Aplication/releases/tags/desktop-dev' -Headers @{'User-Agent'='VCK-METROLOGY-CENTER-Launcher';'Accept'='application/vnd.github+json'} -TimeoutSec 20
            if ($release.draft -or $release.tag_name -cne 'desktop-dev' -or !$release.prerelease) { throw 'Unexpected release channel.' }
            $assets=@($release.assets | Where-Object { $_.name -ceq 'CCK-MC-win-x64.zip' })
            if ($assets.Count -ne 1 -or $assets[0].digest -notmatch '^sha256:([a-fA-F0-9]{64})$') { throw 'Release archive or digest missing.' }
            $hash=$Matches[1].ToUpperInvariant()
            $archive=Find-Verified $hash
            if (!$archive) {
                $url=$assets[0].browser_download_url
                if ($url -notmatch '^https://github\.com/B3dsk/Aplication/releases/download/[^/]+/CCK-MC-win-x64\.zip$') { throw 'Unexpected release URL.' }
                $work=Join-Path $base ([Guid]::NewGuid().ToString('N'))
                New-Item -ItemType Directory $work | Out-Null
                $download=Join-Path $work $localName
                Write-Host 'VCK-METROLOGY CENTER: Downloading application...'
                Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $download -TimeoutSec 180
                if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $hash) { throw 'Archive integrity check failed.' }
                $dest=Join-Path $cache $hash
                New-Item -ItemType Directory -Force $dest | Out-Null
                $archive=Join-Path $dest $localName
                Move-Item -LiteralPath $download -Destination $archive -Force
            }
        } catch {
            Write-Host ('Update unavailable: '+$_.Exception.Message)
            $archive=$null
            foreach ($candidate in @($pointer,(Join-Path $legacyBase 'current.txt'))) {
                if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                    $archive=Find-Verified ((Get-Content -LiteralPath $candidate -Raw).Trim())
                    if ($archive) { break }
                }
            }
            if (!$archive) { throw 'No verified release available. First launch requires a published release and internet.' }
            Write-Host 'Using last verified cached release.'
        }
        # Re-extract verified archive on every launch; never run unchecked loose files.
        $run=Join-Path $base ('run-'+[Guid]::NewGuid().ToString('N'))
        try {
            Expand-Archive -LiteralPath $archive -DestinationPath $run
            $exe=Join-Path $run 'VCK-METROLOGY CENTER.exe'
            # Old verified releases predate the executable rename.
            if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { $exe=Join-Path $run 'CCK-MC.exe' }
            if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Application EXE missing.' }
            $serverDir=Join-Path $run 'DEV-Server'
            $serverExe=Join-Path $serverDir 'VCK-METROLOGY CENTER.DevServer.exe'
            if ($mode -ne '1' -and !(Test-Path -LiteralPath $serverExe -PathType Leaf)) {
                throw 'Tento starsi balik nema DEV server. Pripojte sa na internet a skuste znova.'
            }
            Set-Content -LiteralPath $pointer -Value ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash) -Encoding Ascii
            if ($mode -eq '3') {
                & $serverExe
                if ($LASTEXITCODE -ne 0) { throw 'DEV server skoncil s chybou.' }
                return
            }
            $desktop=Start-Process -FilePath $exe -WorkingDirectory $run -PassThru
            $server=$null
            try {
                if ($mode -eq '2') {
                    try {
                        Write-Host 'V okne servera skontrolujte databazu a potvrdte DEV. Zatvorenim aplikacie sa vypne aj tento server.'
                        $server=Start-Process -FilePath $serverExe -WorkingDirectory $serverDir -ArgumentList @('--desktop-pid',$desktop.Id) -PassThru
                    } catch { Write-Warning $_.Exception.Message }
                }
                while (!$desktop.WaitForExit(1000)) {
                    if ($server -and $server.HasExited) {
                        if ($server.ExitCode -ne 0) { Write-Warning 'DEV server sa nespustil. Skontrolujte databazu a port 8765 vo volbe 3.' }
                        else { Write-Host 'DEV server je vypnuty.' }
                        $server.Dispose()
                        $server=$null
                    }
                }
                if ($desktop.ExitCode -eq 42) { $restart=$true }
                elseif ($desktop.ExitCode -ne 0) { throw ('Application exit code: '+$desktop.ExitCode) }
            } finally {
                if ($server) {
                    if (!$server.WaitForExit(5000)) { $server.Kill(); $server.WaitForExit() }
                    $server.Dispose()
                }
                $desktop.Dispose()
            }
        } finally { if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force } }
        if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force }
        $work=$null
    } while ($restart)
} finally {
    if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force }
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
