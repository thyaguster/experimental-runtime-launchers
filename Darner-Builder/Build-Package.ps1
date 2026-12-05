param([string]$Version='0.1.2',[string]$OutputRoot=(Join-Path $PSScriptRoot 'artifacts'),[string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') {throw 'Use a three-part numeric version.'}
$root=$PSScriptRoot
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
$work=Join-Path $OutputRoot ('build-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_HOME=Join-Path $work 'dotnet-home'
$env:TEMP=Join-Path $work 'temp'; $env:TMP=$env:TEMP
New-Item -ItemType Directory -Path $env:TEMP -Force | Out-Null
# Resolve runtime versions before embedding their exact license notices.
& $Dotnet restore (Join-Path $root 'Launcher\DarnerBuilder.csproj') -r win-x64 "-p:BaseIntermediateOutputPath=$work\obj\"
if ($LASTEXITCODE -ne 0) {throw 'Launcher restore failed.'}
$packageRoot=$env:NUGET_PACKAGES
if (-not $packageRoot) {$packageRoot=((& $Dotnet nuget locals global-packages --list) -replace '^global-packages:\s*','').Trim()}
$assets=Get-Content -LiteralPath (Join-Path $work 'obj\project.assets.json') -Raw | ConvertFrom-Json
$notices=Join-Path $root 'Support\runtime-notices'
New-Item -ItemType Directory -Path $notices -Force | Out-Null
foreach ($dependency in $assets.project.frameworks.'net10.0-windows'.downloadDependencies | Where-Object name -in @('Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
    $runtimeVersion=([regex]::Match($dependency.version,'\d+\.\d+\.\d+')).Value
    $package=$dependency.name.ToLowerInvariant()
    $folder=Join-Path $packageRoot "$package\$runtimeVersion"
    $noticeFiles=@(Get-ChildItem -LiteralPath $folder -File | Where-Object Name -Match '(?i)license|third.party.notices')
    if (-not ($noticeFiles | Where-Object Name -Match '(?i)license')) {throw "Missing .NET notices: $package"}
    foreach ($notice in $noticeFiles) {Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $notices ($package+'-'+$notice.Name)) -Force}
}
$sources=@('Build-Package.ps1','README.md','LICENSE','THIRD_PARTY_NOTICES.md')
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $root 'Launcher') -File | Where-Object Extension -in @('.cs','.csproj','.manifest') | ForEach-Object {'Launcher/'+$_.Name})
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $root 'Support\Darner') -File | Where-Object Extension -in @('.ps1','.json') | ForEach-Object {'Support/Darner/'+$_.Name})
$sources+=@(Get-ChildItem -LiteralPath $notices -File | ForEach-Object {'Support/runtime-notices/'+$_.Name})
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $root 'Support\licenses') -File | ForEach-Object {'Support/licenses/'+$_.Name})
$sources+=@('tests/Test-LauncherReplacement.ps1')
$sources+=@('tests/Test-ProjectMove.ps1')
$sources+=@('tests/Test-EngineInstall.ps1')
$sources+=@('docs/images/launcher.png','docs/images/first-time-setup.png')
foreach ($file in $sources) {
    $item=Get-Item -LiteralPath (Join-Path $root $file) -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw "Release input must not be a link: $file"}
    if ($file -like '*.ps1') {
        $tokens=$null; $errors=$null
        [Management.Automation.Language.Parser]::ParseFile($item.FullName,[ref]$tokens,[ref]$errors) | Out-Null
        if ($errors.Count) {throw "Invalid script: $file : $($errors[0].Message)"}
    }
}
$publish=Join-Path $work 'publish'
& $Dotnet publish (Join-Path $root 'Launcher\DarnerBuilder.csproj') -c Release -r win-x64 --self-contained true --no-restore "-p:Version=$Version" "-p:AssemblyVersion=$Version.0" -p:DebugType=None "-p:BaseIntermediateOutputPath=$work\obj\" "-p:OutputPath=$work\bin\" -o $publish
if ($LASTEXITCODE -ne 0) {throw 'Launcher build failed.'}
$binary=Join-Path $publish 'Darner Builder.exe'
if (-not (Test-Path -LiteralPath $binary)) {throw 'Portable executable was not produced.'}
# All runtime tests use a fresh copy; no user installation or upstream code runs.
$test=Join-Path $work 'clean-test'
New-Item -ItemType Directory -Path $test | Out-Null
Copy-Item -LiteralPath $binary -Destination $test
$testExe=Join-Path $test 'Darner Builder.exe'
$process=Start-Process -FilePath $testExe -ArgumentList '--self-test' -PassThru
if (-not $process.WaitForExit(60000)) { $process.Kill($true); throw 'Clean package checks timed out.' }
if ($process.ExitCode -ne 0) {throw (Get-Content -LiteralPath (Join-Path $test 'verification.txt') -Raw)}
Copy-Item -LiteralPath (Join-Path $test 'verification.txt') -Destination (Join-Path $OutputRoot 'verification.txt')
& (Join-Path $root 'tests\Test-LauncherReplacement.ps1') -OutputRoot $work
$migrationReport=@(& (Join-Path $root 'tests\Test-ProjectMove.ps1') -OutputRoot $work)
$migrationReport | Write-Output
$migrationReport | Where-Object {$_ -like 'PASS:*'} | Add-Content -LiteralPath (Join-Path $OutputRoot 'verification.txt')
$installReport=@(& (Join-Path $root 'tests\Test-EngineInstall.ps1') -OutputRoot $work)
$installReport | Write-Output
$installReport | Where-Object {$_ -like 'PASS:*'} | Add-Content -LiteralPath (Join-Path $OutputRoot 'verification.txt')
$folder=Join-Path $work 'portable-folder'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath $binary -Destination $folder
foreach ($name in @('README.md','LICENSE','THIRD_PARTY_NOTICES.md')) {Copy-Item -LiteralPath (Join-Path $root $name) -Destination $folder}
foreach ($file in $sources | Where-Object {$_ -like 'docs/*'}) {
    $target=Join-Path $folder $file
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
}
foreach ($file in $sources | Where-Object {$_ -like 'Support/*'}) {
    $relative=$file.Substring(8)
    $target=Join-Path $folder "Support\$Version\$relative"
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
}
$sourceStage=Join-Path $work 'source'
foreach ($file in $sources) {
    $target=Join-Path $sourceStage $file
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$exe=Join-Path $OutputRoot "darner-builder-$Version-win-x64.exe"
$zip=Join-Path $OutputRoot "darner-builder-$Version-win-x64.zip"
$src=Join-Path $OutputRoot "darner-builder-$Version-source.zip"
foreach ($target in @($exe,$zip,$src)) {if (Test-Path -LiteralPath $target) {throw "Release asset already exists: $target"}}
Copy-Item -LiteralPath $binary -Destination $exe
[IO.Compression.ZipFile]::CreateFromDirectory($folder,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
[IO.Compression.ZipFile]::CreateFromDirectory($sourceStage,$src,[IO.Compression.CompressionLevel]::Optimal,$false)
$hashes=foreach ($target in @($exe,$zip,$src)) { (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($target) }
$hashes | Set-Content -LiteralPath (Join-Path $OutputRoot 'SHA256SUMS.txt') -Encoding ASCII
Write-Output "Verified portable EXE, folder ZIP and corresponding source: $OutputRoot"
Write-Output 'Nothing was uploaded. No Darner binaries, game files, personal data or compiler downloads were packaged.'
