param([Parameter(Mandatory=$true)][string]$ProjectRoot,[Parameter(Mandatory=$true)][string]$Destination,[Parameter(Mandatory=$true)][string]$LauncherExe,[int]$LauncherId=0,[long]$StartTicks=0,[switch]$NonInteractive,[switch]$NoRestart,[switch]$ForceCopy)
$ErrorActionPreference='Stop'
$ProjectRoot=[IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
$Destination=[IO.Path]::GetFullPath($Destination).TrimEnd('\')
$LauncherExe=[IO.Path]::GetFullPath($LauncherExe)
$base=Split-Path -Parent $LauncherExe
$config=Join-Path $base 'darner-project.json'
$guard=$null; $form=$null; $old=''; $renamed=$false; $committed=$false
function Assert-PlainPath([string]$Path) {
    $current=$Path
    while ($current) {
        $item=Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw "Storage path contains a link: $current"}
        $parent=Split-Path -Parent $current
        if ($parent -eq $current) {break}; $current=$parent
    }
}
function Progress-Text([string]$Text) {
    if ($form) {$label.Text=$Text; [Windows.Forms.Application]::DoEvents()}
    Write-Output $Text
}
function Plain-Tree([string]$Root) {
    $stack=New-Object 'Collections.Generic.Stack[string]'; $stack.Push($Root)
    while ($stack.Count) {
        $directory=$stack.Pop()
        foreach ($item in Get-ChildItem -LiteralPath $directory -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw "Project contains a link; no data was removed: $($item.FullName)"}
            $item
            if ($item.PSIsContainer) {$stack.Push($item.FullName)}
        }
        if ($form) {[Windows.Forms.Application]::DoEvents()}
    }
}
try {
    $guard=[IO.File]::Open($config+'.move-lock','OpenOrCreate','ReadWrite','None')
    if ($LauncherId) {
        $running=Get-Process -Id $LauncherId -ErrorAction SilentlyContinue
        if ($running -and $running.StartTime.ToUniversalTime().Ticks -eq $StartTicks) {
            if ($running.Path -ne $LauncherExe) {throw 'Unexpected launcher process.'}
            if (-not $running.WaitForExit(30000)) {throw 'Close the launcher before moving its project.'}
        }
    }
    $originalConfig=[IO.File]::ReadAllText($config)
    $location=$originalConfig | ConvertFrom-Json
    $old=[IO.Path]::GetFullPath([IO.Path]::Combine($base,[string]$location.DataRoot)).TrimEnd('\')
    foreach ($native in Get-CimInstance Win32_Process -Filter "Name='darner.exe'") {
        foreach ($engineRoot in @((Join-Path $old 'Engine')+'\',(Join-Path $ProjectRoot 'Engine')+'\')) {
            if ($native.ExecutablePath -and $native.ExecutablePath.StartsWith($engineRoot,[StringComparison]::OrdinalIgnoreCase)) {throw 'Close this Darner project''s game/preparation before moving its data.'}
        }
    }
    foreach ($path in @($old,$Destination)) {
        if ($path -eq [IO.Path]::GetPathRoot($path).TrimEnd('\')) {throw 'A drive root cannot be project storage.'}
        if ($path -eq $ProjectRoot -or $path.StartsWith($ProjectRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or $ProjectRoot.StartsWith($path+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Project data must be separate from the launcher support folder.'}
        Assert-PlainPath $path
    }
    foreach ($other in @($old,$ProjectRoot)) {
        if ($Destination -eq $other -or $Destination.StartsWith($other+'\',[StringComparison]::OrdinalIgnoreCase) -or $other.StartsWith($Destination+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Choose a separate, empty destination outside the current data and launcher support folders.'}
    }
    if ((Get-Content -LiteralPath (Join-Path $old '.darner-builder-data.json') -Raw | ConvertFrom-Json).format -ne 'darner-builder-v1') {throw 'Current data does not belong to Darner Builder.'}
    foreach ($pair in @(@('Source','source'),@('Engine','Engine'),@('launcher-data','launcher-data'))) {
        $link=Get-Item -LiteralPath (Join-Path $ProjectRoot $pair[0]) -Force
        if ($link.LinkType -ne 'Junction' -or [IO.Path]::GetFullPath([string]$link.Target) -ne (Join-Path $old $pair[1])) {throw 'Project links do not match the recorded data folder.'}
    }
    if ((Test-Path -LiteralPath $Destination) -and (Get-ChildItem -LiteralPath $Destination -Force)) {throw 'Destination is not empty. No existing files will be overwritten.'}
    # Refuse another launcher holding the same project open.
    $session=[IO.File]::Open((Join-Path $old 'launcher-data\launcher-session.lock'),'OpenOrCreate','ReadWrite','None'); $session.Dispose()
    if (-not $NonInteractive) {
        Add-Type -AssemblyName System.Windows.Forms
        $form=New-Object Windows.Forms.Form; $form.Text='Moving Darner project'; $form.Width=620; $form.Height=180; $form.StartPosition='CenterScreen'; $form.ControlBox=$false
        $label=New-Object Windows.Forms.Label; $label.Dock='Fill'; $label.Padding=20; $label.Text='Checking project storage...'; $form.Controls.Add($label); $form.Show()
    }
    Progress-Text 'Checking project contents. Caches and saves are included.'
    $tree=@(Plain-Tree $old)
    $files=@($tree | Where-Object {-not $_.PSIsContainer})
    $sameDrive=[IO.Path]::GetPathRoot($old) -eq [IO.Path]::GetPathRoot($Destination)
    New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force | Out-Null
    if ($sameDrive -and -not $ForceCopy) {
        Progress-Text 'Moving the existing folder on the same drive; no duplicate project copy is needed.'
        if (Test-Path -LiteralPath $Destination) {[IO.Directory]::Delete($Destination)}
        [IO.Directory]::Move($old,$Destination); $renamed=$true
    } else {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        foreach ($item in $tree | Where-Object PSIsContainer) {New-Item -ItemType Directory -Path (Join-Path $Destination $item.FullName.Substring($old.Length+1)) -Force | Out-Null}
        $count=0
        foreach ($file in $files) {
            $copy=Join-Path $Destination $file.FullName.Substring($old.Length+1)
            Copy-Item -LiteralPath $file.FullName -Destination $copy
            if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash) {throw 'Copy verification failed; original data is retained.'}
            $count++; if ($count % 50 -eq 0) {Progress-Text "Copied and verified $count / $($files.Count) files."}
        }
        if (@(Plain-Tree $Destination | Where-Object {-not $_.PSIsContainer}).Count -ne $files.Count) {throw 'Copy count verification failed; original data is retained.'}
    }
    Progress-Text 'Switching project storage and preserving your settings...'
    & (Join-Path $ProjectRoot 'Initialize-Project.ps1') -ProjectRoot $ProjectRoot -DataRoot $Destination -Attach
    $relative=New-Object Uri (($base.TrimEnd('\')+'\'))
    $targetUri=New-Object Uri (($Destination.TrimEnd('\')+'\'))
    $record=if ($relative.IsBaseOf($targetUri)) {[Uri]::UnescapeDataString($relative.MakeRelativeUri($targetUri).ToString()).TrimEnd('/').Replace('/','\')} else {$Destination}
    @{DataRoot=$record} | ConvertTo-Json | Set-Content -LiteralPath ($config+'.tmp') -Encoding UTF8
    [IO.File]::Replace($config+'.tmp',$config,$config+'.before-folder-change'); $committed=$true
    if (-not $renamed) {
        # Both absolute paths were checked disjoint; ownership and all descendants
        # are checked again before removing only the verified original project.
        Assert-PlainPath $old
        if ((Get-Content -LiteralPath (Join-Path $old '.darner-builder-data.json') -Raw | ConvertFrom-Json).format -ne 'darner-builder-v1') {throw 'Original data ownership changed; old copy retained.'}
        $again=@(Plain-Tree $old | Where-Object {-not $_.PSIsContainer})
        if ($again.Count -ne $files.Count) {throw 'Original project changed; old copy retained.'}
        Remove-Item -LiteralPath $old -Recurse -Force
    }
    'Project data moved to '+$Destination | Set-Content -LiteralPath (Join-Path $base 'folder-change.log') -Encoding UTF8
    Progress-Text 'Move complete. Reopening Darner Builder.'
} catch {
    $message=$_.Exception.Message
    if ($old -and -not $committed) {
        if ($renamed -and (Test-Path -LiteralPath $Destination) -and -not (Test-Path -LiteralPath $old)) {[IO.Directory]::Move($Destination,$old)}
        if (Test-Path -LiteralPath (Join-Path $old '.darner-builder-data.json')) {
            & (Join-Path $ProjectRoot 'Initialize-Project.ps1') -ProjectRoot $ProjectRoot -DataRoot $old -Attach
            if ($originalConfig) {[IO.File]::WriteAllText($config,$originalConfig)}
        }
    }
    $message | Set-Content -LiteralPath (Join-Path $base 'folder-change.log') -Encoding UTF8
    if ($NonInteractive) {throw}
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.MessageBox]::Show($message,'Darner project folder change') | Out-Null
} finally {
    if ($form) {$form.Close(); $form.Dispose()}
    if ($guard) {$guard.Dispose()}
    if (-not $NoRestart) {Start-Process -FilePath $LauncherExe -WorkingDirectory $base -WindowStyle Hidden}
}
