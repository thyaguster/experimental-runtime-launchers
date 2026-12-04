param([Parameter(Mandatory=$true)][string]$OutputRoot)
$ErrorActionPreference='Stop'
$output=[IO.Path]::GetFullPath($OutputRoot)
$fixture=Join-Path $output ('update-test-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $fixture '.launcher-updates\new') -Force | Out-Null
$code='using System; using System.IO; class Test { static void Main() { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"started.txt"),"new launcher"); } }'
$source=Join-Path $fixture 'mock.cs'; [IO.File]::WriteAllText($source,$code)
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$staged=Join-Path $fixture '.launcher-updates\new\Darner Builder.exe'
& $compiler /nologo /target:winexe /platform:x64 ("/out:"+$staged) $source
if ($LASTEXITCODE -ne 0) {throw 'Cannot compile updater test fixture.'}
$target=Join-Path $fixture 'Darner Builder.exe'
[IO.File]::WriteAllText($target,'original fixture, not executable')
$oldHash=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
$newHash=(Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash
$script=Join-Path (Split-Path -Parent $PSScriptRoot) 'Support\Darner\Apply-LauncherUpdate.ps1'
& $script -Staged $staged -Target $target -ExpectedSha256 $newHash -LauncherId 2147483647 -StartTicks 1 -NonInteractive
$watch=[Diagnostics.Stopwatch]::StartNew()
while (-not (Test-Path -LiteralPath (Join-Path $fixture 'started.txt')) -and $watch.ElapsedMilliseconds -lt 5000) {Start-Sleep -Milliseconds 50}
if (-not (Test-Path -LiteralPath (Join-Path $fixture 'started.txt'))) {throw 'Updated fixture did not restart.'}
if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $newHash -or (Get-FileHash -LiteralPath ($target+'.previous') -Algorithm SHA256).Hash -ne $oldHash) {throw 'Replacement or backup did not match.'}
Copy-Item -LiteralPath $target -Destination $staged
$refused=$false
try {& $script -Staged $staged -Target $target -ExpectedSha256 ('0'*64) -LauncherId 2147483647 -StartTicks 1 -NonInteractive} catch {$refused=$true}
if (-not $refused -or (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $newHash) {throw 'A hash mismatch altered the installed fixture.'}
Write-Output 'PASS: verified EXE replacement, restart, exact previous-EXE backup, and checksum mismatch refusal.'
