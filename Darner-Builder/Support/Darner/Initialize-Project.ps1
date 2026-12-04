param([Parameter(Mandatory=$true)][string]$ProjectRoot,[Parameter(Mandatory=$true)][string]$DataRoot,[string]$GameExe='',[switch]$Attach)
$ErrorActionPreference='Stop'
$ProjectRoot=[IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
$DataRoot=[IO.Path]::GetFullPath($DataRoot).TrimEnd('\')
if (-not [IO.Path]::IsPathRooted($DataRoot) -or $DataRoot -eq [IO.Path]::GetPathRoot($DataRoot).TrimEnd('\') -or $DataRoot.StartsWith($ProjectRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or $ProjectRoot.StartsWith($DataRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or $DataRoot -eq $ProjectRoot) {throw 'Choose a separate project data folder.'}
if ($GameExe -and -not (Test-Path -LiteralPath $GameExe -PathType Leaf)) {throw 'The game EXE does not exist.'}
if ($GameExe) { $gameFolder=Split-Path -Parent ([IO.Path]::GetFullPath($GameExe)); if ($DataRoot -eq $gameFolder -or $gameFolder.StartsWith($DataRoot+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'The project data folder cannot contain or replace the game folder.'} }
$marker=Join-Path $DataRoot '.darner-builder-data.json'
if ($Attach) {
    if (-not (Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json).format -ne 'darner-builder-v1') {throw 'Project data is missing or not a Darner Builder data folder. It was not overwritten.'}
} elseif ((Test-Path -LiteralPath $DataRoot) -and (Get-ChildItem -LiteralPath $DataRoot -Force)) {throw 'First-time setup requires an empty data folder.'}
New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
foreach ($pair in @(@('Source','source'),@('Engine','Engine'),@('launcher-data','launcher-data'))) {
    $target=Join-Path $DataRoot $pair[1]; $link=Join-Path $ProjectRoot $pair[0]
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    $existing=Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
    if ($existing) {
        if ($existing.LinkType -ne 'Junction') {throw "Expected project junction: $link"}
        if ([IO.Path]::GetFullPath([string]$existing.Target) -eq [IO.Path]::GetFullPath($target)) {continue}
        # Remove only the directory link, never its target or project data.
        [IO.Directory]::Delete($link)
    }
    New-Item -ItemType Junction -Path $link -Target $target | Out-Null
}
if (-not $Attach) {
    @{format='darner-builder-v1'} | ConvertTo-Json | Set-Content -LiteralPath $marker -Encoding UTF8
    @{GameExe=$GameExe;UpstreamDefaults=$true;SeriesS=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $DataRoot 'launcher-data\settings.json') -Encoding UTF8
}
Write-Output 'Project storage ready. No game files or caches were removed.'
