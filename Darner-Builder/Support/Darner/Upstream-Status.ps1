function Read-NvidiaFetchResult([int]$ExitCode,[string[]]$Lines) {
    $detail=$Lines -join "`n"
    $reason=''
    $message=''
    if ($ExitCode -ne 0) {
        if ($detail -match '(?i)DMCA|takedown') {
            $reason='Takedown'
            $message='Updates unavailable: Upstream reports that the upstream repository is disabled following a DMCA takedown.'
        } elseif ($detail -match '(?i)error: 403|returned error: 403|access denied') {
            $reason='AccessDenied'
            $message='Updates unavailable: upstream returned access denied (403). The latest version cannot be checked.'
        } elseif ($detail -match '(?i)repository not found|returned error: 404') {
            $reason='NotFound'
            $message='Updates unavailable: the configured upstream repository cannot be found or accessed. The latest version cannot be checked.'
        } else {
            $reason='FetchFailed'
            $message='Update check failed while contacting upstream. The installed engine was not changed.'
        }
    }
    return [pscustomobject]@{Available=($ExitCode -eq 0);Reason=$reason;Message=$message;Lines=$Lines;ExitCode=$ExitCode}
}

function Get-NvidiaUpstream([string]$Repo) {
    $savedPreference=$ErrorActionPreference
    try {
        # Windows PowerShell wraps native stderr in ErrorRecord objects.
        # Capture it as text rather than throwing before the cause is known.
        $ErrorActionPreference='Continue'
        $PSNativeCommandUseErrorActionPreference=$false
        $lines=@(& git -c "safe.directory=$Repo" -c core.hooksPath=NUL -C $Repo fetch --no-tags 'https://git.gtahub.st/TrustNo1/Darner.git' '+refs/heads/main:refs/remotes/nvidia-upstream/main' 2>&1 | ForEach-Object {$_.ToString()})
        $code=$LASTEXITCODE
    } finally {$ErrorActionPreference=$savedPreference}
    return Read-NvidiaFetchResult $code $lines
}
