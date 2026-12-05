param([Parameter(Mandatory=$true)][string]$OutputRoot)
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'Support\Darner\Engine-Install.ps1')
foreach ($name in @('play-nvidia.ps1','build-darner.ps1')) {
    $root=Join-Path ([IO.Path]::GetFullPath($OutputRoot)) ('install-test-'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path (Join-Path $root 'Source\scripts'),(Join-Path $root 'build') -Force | Out-Null
    'Synthetic license' | Set-Content -LiteralPath (Join-Path $root 'Source\LICENSE')
    $binary=Join-Path $root 'build\darner.exe'; 'Synthetic binary; never executed' | Set-Content -LiteralPath $binary
    $script=Join-Path $root "Source\scripts\$name"
    @'
throw 'Upstream scripts must not be executed by the installer'
$settings = @{ DARNER_THIN='1'; DARNER_TEXTURE_POOL='1'; DARNER_PIPELINE_WORKERS=$pipelineWorkers }
'@ | Set-Content -LiteralPath $script
    Publish-Engine $root $binary ('a'*40)
    $current=Read-EngineManifest $root
    if ($current.commit -ne ('a'*40)) {throw 'Expected installer commit was not selected.'}
    $presetPath=Join-Path (Split-Path -Parent (Join-Path $root "Engine\$($current.executable)")) 'nvidia-preset.json'
    $preset=Get-Content -LiteralPath $presetPath -Raw | ConvertFrom-Json
    if ($preset.VICTORY_THIN -ne '1' -or $preset.PSObject.Properties.Name -contains 'VICTORY_PIPELINE_WORKERS') {throw 'Defaults parsing did not preserve native worker selection.'}
    '$settings = @{ DARNER_THIN=(Get-Date); DARNER_TEXTURE_POOL=''1'' }' | Set-Content -LiteralPath $script
    $refused=$false
    try {Publish-Engine $root $binary ('b'*40)} catch {$refused=$true}
    if (-not $refused -or (Read-EngineManifest $root).commit -ne ('a'*40)) {throw 'Unsafe defaults changed the selected installed engine.'}
    Write-Output "PASS: $name defaults parsed without executing upstream scripts; computed defaults refused; prior engine preserved on failure."
}
