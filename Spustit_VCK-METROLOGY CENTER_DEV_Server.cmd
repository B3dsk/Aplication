@echo off
title VCK-METROLOGY CENTER - DEV SERVER - LEN NA VYVOJ
setlocal
set "CCKMC_DEV_LAUNCHER=%~f0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -Command "try { $s=[IO.File]::ReadAllText($env:CCKMC_DEV_LAUNCHER); & ([ScriptBlock]::Create(($s -split '(?m)^# CCKMC-DEV-START\r?\n',2)[1])) } catch { Write-Host $_.Exception.Message; exit 1 }"
set "CCKMC_EXIT=%ERRORLEVEL%"
echo.
echo DEV server launcher ended. Exit code: %CCKMC_EXIT%
pause
exit /b %CCKMC_EXIT%
# CCKMC-DEV-START
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
$base=Join-Path $env:LOCALAPPDATA 'VCK-METROLOGY CENTER\dev-server'
$legacyBase=Join-Path $env:LOCALAPPDATA 'CCK-MC\dev-server'
$localName='VCK-METROLOGY-CENTER-DEV-Server-win-x64.zip'
$cache=Join-Path $base 'versions'
$pointer=Join-Path $base 'current.txt'
$mutex=New-Object Threading.Mutex($false,'Local\CCKMC_DEV_Server_Launcher')
$locked=$false
$work=$null
function Find-Verified($hash) {
    if ($hash -notmatch '^[A-Fa-f0-9]{64}$') { return $null }
    $folder=Join-Path $cache $hash
    $archive=Join-Path $folder $localName
    # Reuse an existing installation without touching its database or removing its offline copy.
    if (!(Test-Path -LiteralPath $archive -PathType Leaf)) {
        $legacy=Join-Path (Join-Path (Join-Path $legacyBase 'versions') $hash) 'CCK-MC-DEV-Server-win-x64.zip'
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
    $archive=$null
    Write-Host 'VCK-METROLOGY CENTER: Checking local DEV server release...'
    try {
        $releases=Invoke-RestMethod -Uri 'https://api.github.com/repos/B3dsk/Aplication/releases?per_page=100' -Headers @{'User-Agent'='CCK-MC-Launcher';'Accept'='application/vnd.github+json'} -TimeoutSec 20
        $release=@($releases | Where-Object { !$_.draft -and $_.prerelease -and $_.tag_name -cmatch '^local-dev-[0-9a-f]{12}$' -and @($_.assets | Where-Object { $_.name -ceq 'CCK-MC-DEV-Server-win-x64.zip' -and $_.digest -match '^sha256:[a-fA-F0-9]{64}$' }).Count -eq 1 } | Sort-Object published_at -Descending | Select-Object -First 1)[0]
        if (!$release) { throw 'No published local DEV server found.' }
        $assets=@($release.assets | Where-Object { $_.name -ceq 'CCK-MC-DEV-Server-win-x64.zip' })
        if ($assets.Count -ne 1 -or $assets[0].digest -notmatch '^sha256:([a-fA-F0-9]{64})$') { throw 'Release archive or digest missing.' }
        $hash=$Matches[1].ToUpperInvariant()
        $archive=Find-Verified $hash
        if (!$archive) {
            $url=$assets[0].browser_download_url
            if ($url -notmatch '^https://github\.com/B3dsk/Aplication/releases/download/[^/]+/CCK-MC-DEV-Server-win-x64\.zip$') { throw 'Unexpected release URL.' }
            $work=Join-Path $base ([Guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory $work | Out-Null
            $download=Join-Path $work $localName
            Write-Host 'VCK-METROLOGY CENTER: Downloading DEV server...'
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
        $exe=Join-Path $run 'VCK-METROLOGY CENTER.DevServer.exe'
        if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { $exe=Join-Path $run 'CCK-MC.DevServer.exe' }
        if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'DEV server EXE missing.' }
        Write-Host 'VCK-METROLOGY CENTER: Starting local DEV server...'
        # Cache only an archive with a valid executable layout.
        Set-Content -LiteralPath $pointer -Value ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash) -Encoding Ascii
        Push-Location -LiteralPath $run
        try {
            & $exe
            if ($LASTEXITCODE -ne 0) { throw ('DEV server exit code: '+$LASTEXITCODE) }
            Write-Host "DEV server stopped or cancelled."
        } finally { Pop-Location }
    } finally { if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force } }
} finally {
    if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force }
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
