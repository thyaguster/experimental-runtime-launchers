param([Parameter(Mandatory=$true)][string]$OutputRoot)
$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path -Parent $PSScriptRoot) 'Support\Darner'
foreach ($copy in @($false,$true)) {
    $fixture=Join-Path ([IO.Path]::GetFullPath($OutputRoot)) ('folder-test-'+[guid]::NewGuid().ToString('N'))
    $project=Join-Path $fixture 'Support\Darner'; New-Item -ItemType Directory -Path $project -Force | Out-Null
    foreach ($name in @('Initialize-Project.ps1','Move-ProjectData.ps1')) {Copy-Item -LiteralPath (Join-Path $source $name) -Destination $project}
    $old=Join-Path $fixture 'old-data'; $dest=Join-Path $fixture 'new-data'
    & (Join-Path $project 'Initialize-Project.ps1') -ProjectRoot $project -DataRoot $old
    @{DataRoot=$old} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $fixture 'darner-project.json') -Encoding UTF8
    $cache=Join-Path $old 'launcher-data\cache\darner'; New-Item -ItemType Directory -Path $cache -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $cache 'shader.bin'),'synthetic shader fixture')
    $saves=Join-Path $old 'launcher-data\saves'; New-Item -ItemType Directory -Path $saves -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $saves 'save.bin'),'synthetic save fixture')
    $hash=(Get-FileHash -LiteralPath (Join-Path $old 'launcher-data\settings.json') -Algorithm SHA256).Hash
    $script=Join-Path $project 'Move-ProjectData.ps1'
    & $script -ProjectRoot $project -Destination $dest -LauncherExe (Join-Path $fixture 'Darner Builder.exe') -NoRestart -NonInteractive -ForceCopy:$copy
    if (Test-Path -LiteralPath $old) {throw 'Original project folder was not moved.'}
    foreach ($file in @('cache\darner\shader.bin','saves\save.bin')) {if (-not (Test-Path -LiteralPath (Join-Path $dest "launcher-data\$file"))) {throw 'A cache/save fixture was lost.'}}
    if ((Get-FileHash -LiteralPath (Join-Path $dest 'launcher-data\settings.json') -Algorithm SHA256).Hash -ne $hash) {throw 'Settings changed during folder migration.'}
    $config=Get-Content -LiteralPath (Join-Path $fixture 'darner-project.json') -Raw | ConvertFrom-Json
    if ([IO.Path]::GetFullPath([IO.Path]::Combine($fixture,[string]$config.DataRoot)).TrimEnd('\') -ne $dest) {throw 'Storage location was not persisted.'}
    if ([string](Get-Item -LiteralPath (Join-Path $project 'launcher-data') -Force).Target -ne (Join-Path $dest 'launcher-data')) {throw 'Runtime storage link did not move.'}
    $occupied=Join-Path $fixture 'occupied'; New-Item -ItemType Directory -Path $occupied | Out-Null
    [IO.File]::WriteAllText((Join-Path $occupied 'unrelated.txt'),'keep')
    $refused=$false
    try {& $script -ProjectRoot $project -Destination $occupied -LauncherExe (Join-Path $fixture 'Darner Builder.exe') -NoRestart -NonInteractive} catch {$refused=$true}
    if (-not $refused -or [IO.File]::ReadAllText((Join-Path $occupied 'unrelated.txt')) -ne 'keep' -or -not (Test-Path -LiteralPath $dest)) {throw 'Occupied destination was not safely refused.'}
    foreach ($invalid in @($project,(Join-Path $dest 'nested'),$fixture)) {
        $refused=$false
        try {& $script -ProjectRoot $project -Destination $invalid -LauncherExe (Join-Path $fixture 'Darner Builder.exe') -NoRestart -NonInteractive} catch {$refused=$true}
        if (-not $refused -or -not (Test-Path -LiteralPath (Join-Path $dest 'launcher-data\saves\save.bin'))) {throw 'Unsafe parent/child destination was not refused.'}
    }
    $outside=Join-Path $fixture 'unrelated-data'; New-Item -ItemType Directory -Path $outside | Out-Null
    [IO.File]::WriteAllText((Join-Path $outside 'keep.txt'),'keep unrelated')
    $link=Join-Path $dest 'linked-data'; New-Item -ItemType Junction -Path $link -Target $outside | Out-Null
    $refused=$false
    try {& $script -ProjectRoot $project -Destination (Join-Path $fixture 'refused-link-move') -LauncherExe (Join-Path $fixture 'Darner Builder.exe') -NoRestart -NonInteractive} catch {$refused=$true}
    if (-not $refused -or [IO.File]::ReadAllText((Join-Path $outside 'keep.txt')) -ne 'keep unrelated') {throw 'A linked directory escaped migration boundaries.'}
    [IO.Directory]::Delete($link)
    $nativeFolder=Join-Path $dest 'Engine\guard-fixture'; New-Item -ItemType Directory -Path $nativeFolder -Force | Out-Null
    $native=Join-Path $nativeFolder 'darner.exe'; $nativeSource=Join-Path $fixture 'guard.cs'
    [IO.File]::WriteAllText($nativeSource,'class Guard { static void Main() { System.Threading.Thread.Sleep(30000); } }')
    & (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:winexe /platform:x64 ("/out:"+$native) $nativeSource
    if ($LASTEXITCODE -ne 0) {throw 'Cannot compile active-project guard fixture.'}
    $worker=Start-Process -FilePath $native -PassThru -WindowStyle Hidden
    try {
        $refused=$false
        try {& $script -ProjectRoot $project -Destination (Join-Path $fixture 'active-move') -LauncherExe (Join-Path $fixture 'Darner Builder.exe') -NoRestart -NonInteractive} catch {$refused=$true}
        if (-not $refused -or -not (Test-Path -LiteralPath $dest)) {throw 'An active project engine did not block migration.'}
    } finally {if (-not $worker.HasExited) {$worker.Kill()}; $worker.Dispose()}
    Write-Output "PASS: project move (verified copy=$copy), caches/saves/settings preserved, config/link switch, occupied destination refused."
}
