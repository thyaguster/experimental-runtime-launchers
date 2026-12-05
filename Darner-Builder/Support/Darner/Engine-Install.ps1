# Shared engine installation functions. Each build has its own directory;
# current.json switches versions only after a successful build and copy.
. (Join-Path $PSScriptRoot 'Launcher-Progress.ps1')
function Read-EngineManifest([string]$Workspace, [string]$Name = 'current.json') {
    $path = Join-Path $Workspace "Engine\$Name"
    if (Test-Path -LiteralPath $path) { return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json }
    return $null
}

function Write-EngineManifest([string]$Workspace, $Manifest) {
    $engineRoot = Join-Path $Workspace 'Engine'
    New-Item -ItemType Directory -Path $engineRoot -Force | Out-Null
    $current = Join-Path $engineRoot 'current.json'
    $temporary = Join-Path $engineRoot ('manifest-' + [guid]::NewGuid().ToString('N') + '.tmp')
    $Manifest | ConvertTo-Json | Set-Content -LiteralPath $temporary -Encoding UTF8
    if (Test-Path -LiteralPath $current) {
        [IO.File]::Replace($temporary, $current, (Join-Path $engineRoot 'previous.json'))
    } else { [IO.File]::Move($temporary, $current) }
}

function Publish-Engine([string]$Workspace, [string]$Binary, [string]$Commit, [bool]$Diagnostics=$false) {
    if ($Commit -notmatch '^[a-f0-9]{40}$') { throw 'Invalid source commit.' }
    if (-not (Test-Path -LiteralPath $Binary -PathType Leaf)) { throw "Built engine not found: $Binary" }
    Write-LauncherSignal 'phase' 'install' 'Installing the completed engine and verifying its bundle...'
    $version = $Commit.Substring(0, 12) + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $engineName=[IO.Path]::GetFileName($Binary)
    if ($engineName -notin @('victory.exe','darner.exe')) {throw 'Unsupported engine executable name.'}
    $relative = "versions\$version\$engineName"
    $destination = Join-Path $Workspace "Engine\$relative"
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    foreach ($name in @($engineName)) {
        $source=Join-Path (Split-Path -Parent $Binary) $name
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Required VIctory-NVIDIA binary missing: $name" }
        Copy-Item -LiteralPath $source -Destination (Split-Path -Parent $destination) -ErrorAction Stop
    }
    Copy-Item -LiteralPath (Join-Path $Workspace 'Source\LICENSE') -Destination (Join-Path (Split-Path -Parent $destination) 'LICENSE-VIctory-NVIDIA.txt')
    # Upstream has used both names, with either name forwarding to the other.
    # Detect the defaults format from its contents, not a filename. Parse data
    # only: never execute or follow arbitrary paths from an upstream script.
    $modern=$false
    $preset=$null
    foreach ($script in @('build-darner.ps1','play-nvidia.ps1','play-foxhound.ps1','play.ps1')) {
    $scriptPath=Join-Path $Workspace "Source\scripts\$script"
    if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) { continue }
    $tokens=$null; $errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile($scriptPath,[ref]$tokens,[ref]$errors)
    if ($errors.Count) { throw "Upstream NVIDIA launch script cannot be parsed: $script" }
    foreach ($node in $ast.FindAll({param($node) $node -is [Management.Automation.Language.HashtableAst]},$true)) {
        $assignment=$node.Parent
        while ($assignment -and $assignment -isnot [Management.Automation.Language.AssignmentStatementAst]) { $assignment=$assignment.Parent }
        if (-not $assignment -or $assignment.Left -isnot [Management.Automation.Language.VariableExpressionAst] -or $assignment.Left.VariablePath.UserPath -ne 'settings') { continue }
        $keys=@($node.KeyValuePairs | ForEach-Object {$_.Item1.SafeGetValue() -replace '^DARNER_','VICTORY_'})
        $modern=$keys -contains 'VICTORY_THIN' -and $keys -contains 'VICTORY_TEXTURE_POOL'
        $legacy=$keys -contains 'VICTORY_DYNAMIC_SLOTS' -and $keys -contains 'VICTORY_RENDER_SCALE'
        if (-not $modern -and -not $legacy) { continue }
        $candidate=@{}
        foreach ($pair in $node.KeyValuePairs) {
            $key=$pair.Item1.SafeGetValue() -replace '^DARNER_','VICTORY_'
            $pipeline=$pair.Item2
            if ($pipeline -isnot [Management.Automation.Language.PipelineAst] -or $pipeline.PipelineElements.Count -ne 1 -or $pipeline.PipelineElements[0] -isnot [Management.Automation.Language.CommandExpressionAst]) { throw 'Unsupported computed NVIDIA default; installed engine preserved.' }
            $value=$pipeline.PipelineElements[0].Expression
            # Let the engine choose its hardware-dependent worker count. The
            # native play startup owns this setting; never run upstream code.
            if ($modern -and $key -eq 'VICTORY_PIPELINE_WORKERS' -and $value -is [Management.Automation.Language.VariableExpressionAst] -and $value.VariablePath.UserPath -eq 'pipelineWorkers') { continue }
            if ($value -isnot [Management.Automation.Language.StringConstantExpressionAst]) { throw 'Unsupported computed NVIDIA default; installed engine preserved.' }
            $candidate[$key]=$value.Value
        }
        if (($modern -and $candidate.ContainsKey('VICTORY_THIN') -and $candidate.ContainsKey('VICTORY_TEXTURE_POOL')) -or (-not $modern -and $candidate.ContainsKey('VICTORY_DYNAMIC_SLOTS') -and $candidate.ContainsKey('VICTORY_RENDER_SCALE'))) { $preset=$candidate; break }
    }
    if ($preset) { break }
    }
    if (-not $preset) { throw 'Cannot find literal NVIDIA defaults in the upstream launcher.' }
    foreach ($key in $preset.Keys) {
        if ($key -notmatch '^VICTORY_[A-Z0-9_]+$' -or $key -in @('VICTORY_HOME','VICTORY_GAME_DIR','VICTORY_CACHE_DIR','VICTORY_DATA_DIR','VICTORY_CONFIG','VICTORY_TEST_TITLES') -or $preset[$key] -isnot [string] -or $preset[$key].Length -gt 128) { throw 'Unsupported upstream NVIDIA default; installed engine preserved.' }
    }
    $preset | ConvertTo-Json | Set-Content -LiteralPath (Join-Path (Split-Path -Parent $destination) 'nvidia-preset.json') -Encoding UTF8
    if ($modern) {
        'foxhound' | Set-Content -LiteralPath (Join-Path (Split-Path -Parent $destination) 'nvidia-launcher-format.txt') -Encoding ASCII
    } else {
        $skip=(Get-Content -LiteralPath (Join-Path $Workspace 'Source\scripts\rt_off_hashes.txt') -Raw).Trim()
        if ($skip -notmatch '^[a-fA-F0-9]{16}(,[a-fA-F0-9]{16})*$') { throw 'Unexpected ray-pass skip-list format.' }
        $skip | Set-Content -LiteralPath (Join-Path (Split-Path -Parent $destination) 'rt_off_hashes.txt') -Encoding ASCII
    }
    Write-EngineManifest $Workspace ([ordered]@{
        commit = $Commit; executable = $relative
        builtUtc = [DateTime]::UtcNow.ToString('o'); diagnostics = $Diagnostics
        buildProfile = $(if ($Diagnostics) {'diag'} else {'release'})
        runtime = $(if ($engineName -eq 'darner.exe') {'darner'} else {'victory'})
    })
    Write-Output "Installed engine: $destination"
}

function Restore-PreviousEngine([string]$Workspace) {
    $previous = Read-EngineManifest $Workspace 'previous.json'
    if (-not $previous) { throw 'No previous engine is available yet.' }
    $root = [IO.Path]::GetFullPath((Join-Path $Workspace 'Engine')) + [IO.Path]::DirectorySeparatorChar
    $binary = [IO.Path]::GetFullPath((Join-Path $root $previous.executable))
    if (-not $binary.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $binary -PathType Leaf)) {
        throw 'Previous engine manifest is invalid or the executable is missing.'
    }
    $format=Join-Path (Split-Path -Parent $binary) 'nvidia-launcher-format.txt'
    $extra=if ((Test-Path -LiteralPath $format) -and (Get-Content -LiteralPath $format -Raw).Trim() -eq 'foxhound') {'nvidia-launcher-format.txt'} else {'rt_off_hashes.txt'}
    foreach ($file in @('nvidia-preset.json',$extra)) {
        if (-not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $binary) $file) -PathType Leaf)) { throw 'Previous NVIDIA engine bundle is incomplete.' }
    }
    Write-EngineManifest $Workspace $previous
    Write-Output "Restored engine: $($previous.commit)"
}

function Open-EngineLock([string]$Workspace) {
    New-Item -ItemType Directory -Path (Join-Path $Workspace 'launcher-data') -Force | Out-Null
    try { return [IO.File]::Open((Join-Path $Workspace 'launcher-data\engine-update.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { throw 'Another engine build or update is running. Wait for it to finish.' }
}
