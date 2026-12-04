param([switch]$UpdateLockHeld,[ValidateSet('release','diag')][string]$Profile='release')
$ErrorActionPreference='Stop'
$workspace=$PSScriptRoot
$repo=Join-Path $workspace 'Source'
. (Join-Path $workspace 'Engine-Install.ps1')
$lock=$null
if (-not $UpdateLockHeld) { $lock=Open-EngineLock $workspace }
try {
    if (-not (Test-Path -LiteralPath (Join-Path $repo 'Cargo.toml'))) {
        Write-Output 'Project source is missing. Downloading the configured upstream checkout before building...'
        & (Join-Path $workspace 'Clone-Upstream.ps1') -ProjectRoot $workspace
        if (-not (Test-Path -LiteralPath (Join-Path $repo 'Cargo.toml'))) { throw 'Source restoration did not provide Cargo.toml.' }
    }
    $data=Split-Path -Parent ([string](Get-Item -LiteralPath (Join-Path $workspace 'launcher-data') -Force).Target)
    $shared=Join-Path (Split-Path -Parent $workspace) 'tools'
    $bin=Join-Path $shared 'cargo\bin'
    if (Test-Path -LiteralPath (Join-Path $bin 'cargo.exe')) { $env:PATH="$bin;$env:PATH" }
    if (-not (Get-Command rustup.exe -ErrorAction SilentlyContinue)) { throw 'Rust/rustup is required. Install it from https://rustup.rs/ and reopen the launcher.' }
    $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $devShell=Join-Path $shared 'BuildTools\Common7\Tools\Launch-VsDevShell.ps1'
    if (Test-Path -LiteralPath $vswhere) {
        $vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if ($vs) { $devShell=Join-Path $vs 'Common7\Tools\Launch-VsDevShell.ps1' }
    }
    if (-not (Test-Path -LiteralPath $devShell)) { throw 'Visual Studio C++ Build Tools and Windows SDK are required.' }
    & $devShell -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
    $env:CARGO_HOME=Join-Path $data 'tools\cargo'
    $env:RUSTUP_HOME=Join-Path $data 'tools\rustup'
    $env:CARGO_TARGET_DIR=Join-Path $data 'build\native'
    $env:TEMP=Join-Path $data 'temp'; $env:TMP=$env:TEMP
    New-Item -ItemType Directory -Path $env:TEMP -Force | Out-Null
    $match=[regex]::Match((Get-Content (Join-Path $repo 'rust-toolchain.toml') -Raw),'(?m)^channel\s*=\s*"([A-Za-z0-9.\-]+)"')
    if (-not $match.Success) { throw 'Invalid upstream Rust toolchain.' }
    $channel=$match.Groups[1].Value
    Write-LauncherSignal 'phase' 'toolchain' 'Checking compiler tools...'
    & rustup.exe toolchain install $channel --profile minimal --target x86_64-pc-windows-msvc --no-self-update
    if ($LASTEXITCODE -ne 0) { throw 'Rust toolchain setup failed.' }
    Push-Location $repo
    try {
        $package=if (Test-Path -LiteralPath (Join-Path $repo 'apps\darner\Cargo.toml')) {'darner'} else {'victory'}
        $buildArgs=@(("+"+$channel),'build','--locked','--profile',$Profile,'-p',$package,'--target','x86_64-pc-windows-msvc')
        if ($Profile -eq 'diag') { $buildArgs+=@('--features','diagnostics') }
        Write-Output "Building upstream $Profile profile."
        Write-LauncherSignal 'phase' 'compile' 'Compiling, optimizing and linking. Quiet periods of several minutes are normal.'
        & cargo.exe @buildArgs
        if ($LASTEXITCODE -ne 0) { throw 'VIctory-NVIDIA build failed; installed engine preserved.' }
        $commit=& git -c "safe.directory=$repo" -C $repo rev-parse HEAD
        if ($LASTEXITCODE -ne 0) { throw 'Cannot identify source revision.' }
        Publish-Engine $workspace (Join-Path $env:CARGO_TARGET_DIR "x86_64-pc-windows-msvc\$Profile\$package.exe") $commit -Diagnostics ($Profile -eq 'diag')
        Write-LauncherSignal 'phase' 'complete' 'Engine installed successfully.'
    } finally { Pop-Location }
} finally { if ($lock) { $lock.Dispose() } }
