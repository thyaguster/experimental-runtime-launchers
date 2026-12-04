param([ValidateSet('Check', 'Update', 'Rollback')][string]$Action = 'Check')
$ErrorActionPreference = 'Stop'
$workspace = $PSScriptRoot
$repo = Join-Path $workspace 'Source'
. (Join-Path $workspace 'Engine-Install.ps1')
$engineLock = Open-EngineLock $workspace
try {
    if ($Action -eq 'Rollback') { Write-LauncherSignal 'phase' 'install' 'Restoring the previous installed engine...'; Restore-PreviousEngine $workspace; Write-LauncherSignal 'phase' 'complete' 'Previous engine restored.'; return }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw 'Git is required to check for updates.' }
    if (-not (Test-Path -LiteralPath (Join-Path $repo '.git'))) {
        if ($Action -eq 'Check') {
            Write-LauncherSignal 'availability' 'unavailable' 'Source is missing. Use Restore source, then Check updates.'
            Write-Output 'Project source is missing or was deleted. Select Update engine to download it again and build the engine; Clone upstream also restores source separately.'
            return
        }
        Write-Output 'Project source is missing. Restoring the configured upstream checkout before updating...'
        & (Join-Path $workspace 'Clone-Upstream.ps1') -ProjectRoot $workspace
    }
    function Invoke-RepoGit {
        $output = & git -c "safe.directory=$repo" -c core.hooksPath=NUL -C $repo @args
        if ($LASTEXITCODE -ne 0) { throw "Git failed (exit $LASTEXITCODE): $args" }
        return $output
    }
    $env:GIT_TERMINAL_PROMPT = '0'
    Write-LauncherSignal 'phase' 'fetch' 'Checking the latest upstream version...'
    Write-Output 'Checking TrustNo1 / Darner on GTA HUB (main)...'
    Write-Output 'Source: https://git.gtahub.st/TrustNo1/Darner; maintainer repository.'
    # Keep upstream availability separate from build/source failures.
    . (Join-Path $workspace 'Upstream-Status.ps1')
    $fetch=Get-NvidiaUpstream $repo
    if (-not $fetch.Available) {
        Write-LauncherSignal 'availability' 'unavailable' $fetch.Message
        Write-Output $fetch.Message
        $installed=Read-EngineManifest $workspace
        if ($installed) {Write-Output "Installed engine retained: $($installed.commit). Launch game remains available."}
        Write-Output 'Build engine can rebuild the source already on disk; it cannot obtain newer upstream changes while the repository is unavailable.'
        foreach ($line in $fetch.Lines) {Write-Output $line}
        exit 2
    }
    foreach ($line in $fetch.Lines) {Write-Output $line}
    $latest = Invoke-RepoGit rev-parse refs/remotes/nvidia-upstream/main
    $source = Invoke-RepoGit rev-parse HEAD
    $installed = Read-EngineManifest $workspace
    Write-Output "Latest upstream: $latest"
    Write-Output "Local source:    $source"
    if ($installed) { Write-Output "Installed engine: $($installed.commit)" }
    else { Write-Output 'Installed engine: legacy build (select Update engine to register it)' }
    if ($installed -and $installed.commit -eq $latest -and $installed.diagnostics -eq $false -and (Test-Path -LiteralPath (Join-Path $workspace "Engine\$($installed.executable)"))) {
        Write-LauncherSignal 'availability' 'current' 'Up to date. Your installed engine matches the checked upstream version.' $latest $installed.commit
        Write-Output 'Your installed engine is up to date.'
        return
    }
    if ($Action -eq 'Check') {
        $installedCommit=if($installed) {$installed.commit} else {''}
        Write-LauncherSignal 'availability' 'available' 'An engine update or build is available. Select Update engine to install it.' $latest $installedCommit
        Write-Output 'An engine update/build is available. Select Update engine to install it.'
        Invoke-RepoGit log -5 --format='%h %s' refs/remotes/nvidia-upstream/main
        return
    }
    . (Join-Path $workspace 'Source-Update.ps1')
    Write-LauncherSignal 'phase' 'source' 'Updating the source checkout...'
    Sync-NvidiaSource $repo $latest
    Write-Output 'Building upstream release engine. The installed version remains available until this succeeds.'
    & (Join-Path $workspace 'Build-VIctory-NVIDIA.ps1') -UpdateLockHeld
    if (-not $?) { throw 'Engine build failed; the previous installed engine remains selected.' }
    Write-Output 'Update complete. Your game files, saves and settings were preserved.'
    $completed=Read-EngineManifest $workspace
    Write-LauncherSignal 'availability' 'current' 'Update installed successfully. Your game is ready to launch.' $latest $completed.commit
} catch {
    Write-LauncherSignal 'availability' 'unavailable' 'The operation did not complete. Check the log, then check for updates again.'
    throw
} finally { $engineLock.Dispose() }
