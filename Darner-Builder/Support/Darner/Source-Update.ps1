function Sync-NvidiaSource([string]$Repo,[string]$Latest) {
    if ($Latest -notmatch '^[a-f0-9]{40}$') {throw 'Invalid upstream revision.'}
    function SourceGit {
        $result=& git -c "safe.directory=$Repo" -c core.hooksPath=NUL -C $Repo @args
        if ($LASTEXITCODE) {throw "Source Git operation failed: $args"}
        return $result
    }
    if (SourceGit status --porcelain) {throw 'Local source changes found. Update stopped to preserve them; commit or move those changes first.'}
    $branch=SourceGit symbolic-ref --short HEAD
    if ($branch -ne 'main') {throw "Source is on branch '$branch'. Switch to main before updating."}
    $source=SourceGit rev-parse HEAD
    if ($source -eq $Latest) {Write-Output 'Source already matches upstream.'; return}
    & git -c "safe.directory=$Repo" -c core.hooksPath=NUL -C $Repo merge-base --is-ancestor $source $Latest
    $ancestry=$LASTEXITCODE
    if ($ancestry -gt 1) {throw 'Cannot determine upstream/source ancestry.'}
    if ($ancestry -eq 0) {
        SourceGit merge --ff-only --no-edit $Latest
    } else {
        # A check may already have fetched the rewritten branch. Its reflog
        # retains earlier tips fetched from our fixed upstream URL. Only a
        # clean checkout at one of those tips may be recovered automatically.
        $history=@(SourceGit reflog show '--format=%H %gs' refs/remotes/nvidia-upstream/main)
        $prefixes=@(($source+' fetch --no-tags https://github.com/trustno1-coder/VIctory-NVIDIA.git '), ($source+' fetch --no-tags https://codefloe.com/TrustNo1/Darner.git '))
        $prefixes+=($source+' fetch --no-tags https://git.gtahub.st/github/codefloe.com--TrustNo1--Darner.git ')
        $prefixes+=($source+' fetch --no-tags https://git.gtahub.st/TrustNo1/Darner.git ')
        $known=@($history | Where-Object {$line=$_; @($prefixes | Where-Object {$line.StartsWith($_,[StringComparison]::Ordinal)}).Count -gt 0}).Count -gt 0
        if (-not $known) {throw 'Source contains commits not recorded as an upstream tip. Update stopped to preserve local commits.'}
        $backup='launcher-backup/main-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+$source.Substring(0,12)+'-'+[guid]::NewGuid().ToString('N').Substring(0,6)
        SourceGit branch -m main $backup
        try {SourceGit switch --no-track -c main $Latest}
        catch {
            # If checkout failed before main was made, restore the original
            # branch name too. Both histories remain reachable in any case.
            & git -c "safe.directory=$Repo" -C $Repo show-ref --verify --quiet refs/heads/main
            if ($LASTEXITCODE -eq 1) {SourceGit branch -m $backup main}
            throw
        }
        Write-Output "Upstream history was rewritten. Previous source retained at local branch $backup ($source)."
    }
    if ((SourceGit rev-parse HEAD) -ne $Latest) {throw 'Source did not reach the requested upstream revision. Engine installation stopped.'}
}
