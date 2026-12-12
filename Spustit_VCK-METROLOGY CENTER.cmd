@echo off
title VCK-METROLOGY CENTER
setlocal
set "CCKMC_LAUNCHER=%~f0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -Command "try { $s=[IO.File]::ReadAllText($env:CCKMC_LAUNCHER); & ([ScriptBlock]::Create(($s -split '(?m)^# CCKMC-START\r?\n',2)[1])) } catch { Write-Host $_.Exception.Message; exit 1 }"
if errorlevel 1 (pause & exit /b 1)
exit /b 0
# CCKMC-START
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
$base=Join-Path $env:LOCALAPPDATA 'CCK-MC'
$cache=Join-Path $base 'versions'
$pointer=Join-Path $base 'current.txt'
$mutex=New-Object Threading.Mutex($false,'Local\CCKMC_Launcher')
$locked=$false
$work=$null
function Find-Verified($hash) {
    if ($hash -notmatch '^[A-Fa-f0-9]{64}$') { return $null }
    $folder=Join-Path $cache $hash
    $archive=Join-Path $folder 'CCK-MC-win-x64.zip'
    if (!(Test-Path -LiteralPath $archive -PathType Leaf)) { return $null }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $hash) { return $null }
    return $archive
}
try {
    try { $locked=$mutex.WaitOne(120000) } catch [Threading.AbandonedMutexException] { $locked=$true }
    if (!$locked) { throw 'Another launcher is running.' }
    New-Item -ItemType Directory -Force $cache | Out-Null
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
            $download=Join-Path $work 'CCK-MC-win-x64.zip'
            Write-Host 'VCK-METROLOGY CENTER: Downloading application...'
            Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $download -TimeoutSec 180
            if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $hash) { throw 'Archive integrity check failed.' }
            $dest=Join-Path $cache $hash
            New-Item -ItemType Directory -Force $dest | Out-Null
            $archive=Join-Path $dest 'CCK-MC-win-x64.zip'
            Move-Item -LiteralPath $download -Destination $archive -Force
        }
    } catch {
        Write-Host ('Update unavailable: '+$_.Exception.Message)
        if (Test-Path -LiteralPath $pointer) { $archive=Find-Verified ((Get-Content -LiteralPath $pointer -Raw).Trim()) }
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
        Write-Host 'VCK-METROLOGY CENTER: Starting desktop application...'
        $process=Start-Process -FilePath $exe -WorkingDirectory $run -PassThru
        # Cache only an archive with a valid executable layout.
        Set-Content -LiteralPath $pointer -Value ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash) -Encoding Ascii
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw ('Application exit code: '+$process.ExitCode) }
    } finally { if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force } }
} finally {
    if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force }
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
