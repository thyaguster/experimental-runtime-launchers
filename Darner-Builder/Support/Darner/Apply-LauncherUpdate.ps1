param([Parameter(Mandatory=$true)][string]$Staged,[Parameter(Mandatory=$true)][string]$Target,[Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,[Parameter(Mandatory=$true)][int]$LauncherId,[Parameter(Mandatory=$true)][long]$StartTicks,[switch]$NonInteractive)
$ErrorActionPreference='Stop'
$Target=[IO.Path]::GetFullPath($Target); $Staged=[IO.Path]::GetFullPath($Staged)
$base=Split-Path -Parent $Target
$allowed=[IO.Path]::GetFullPath((Join-Path $base '.launcher-updates'))+'\'
if (-not $Staged.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($Staged) -ne 'Darner Builder.exe') {throw 'Unexpected staged launcher path.'}
foreach ($file in @($Staged,$Target)) {
    for ($dir=Get-Item -LiteralPath $file -Force; $dir; $dir=$dir.Parent) {if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Launcher update paths must not be links.'}}
}
$previous=$Target+'.previous'
try {
    if ((Get-FileHash -LiteralPath $Staged -Algorithm SHA256).Hash -ne $ExpectedSha256) {throw 'Staged launcher checksum changed; update cancelled.'}
    $running=Get-Process -Id $LauncherId -ErrorAction SilentlyContinue
    if ($running -and $running.StartTime.ToUniversalTime().Ticks -eq $StartTicks) {
        if ($running.Path -ne $Target) {throw 'Unexpected running launcher.'}
        if (-not $running.WaitForExit(30000)) {throw 'Launcher is still running; no update installed.'}
    }
    if ((Get-FileHash -LiteralPath $Staged -Algorithm SHA256).Hash -ne $ExpectedSha256) {throw 'Staged launcher checksum changed while waiting; update cancelled.'}
    $installed=$false
    for ($attempt=0; $attempt -lt 10; $attempt++) {
        try { [IO.File]::Replace($Staged,$Target,$previous); $installed=$true; break }
        catch { if ($attempt -eq 9) {throw}; Start-Sleep -Milliseconds 500 }
    }
    if (-not $installed) {throw 'Launcher replacement failed.'}
    try {Start-Process -FilePath $Target -WorkingDirectory $base -WindowStyle Normal -ErrorAction Stop}
    catch { [IO.File]::Replace($previous,$Target,$null); throw }
    'Launcher updated; previous executable retained next to it.' | Set-Content -LiteralPath (Join-Path $base 'launcher-update.log')
} catch {
    $_.Exception.Message | Set-Content -LiteralPath (Join-Path $base 'launcher-update.log')
    if ($NonInteractive) {throw}
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.MessageBox]::Show($_.Exception.Message,'Darner Builder update failed') | Out-Null
}
