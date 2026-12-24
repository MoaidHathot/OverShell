#Requires -Version 7.4
# Only the write job runs this script. It receives verified metadata, never an
# archive, script or diff from the discovery job.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot 'Update-ConPty.ps1')

$repo = $env:GITHUB_REPOSITORY
if ($repo -ne 'MoaidHathot/OverShell' -or $env:GITHUB_REF -ne 'refs/heads/main' -or
    (git rev-parse HEAD) -ne $env:GITHUB_SHA -or (git status --porcelain --untracked-files=no)) {
    throw 'ConPTY proposals require a clean checkout of the triggering main commit'
}
$update = $env:CONPTY_PROPOSAL | ConvertFrom-Json
Write-ConPtyPin (Join-Path $PWD 'Directory.Packages.props') $update
$branch = "deps/conpty-$($update.Source.ToLowerInvariant())-$($update.Version)"
$head = "${env:GITHUB_REPOSITORY_OWNER}:$branch"
# Respect a maintainer's decision to close a proposal. A later NuGet handoff
# for the same version is a separate proposal with its own branch.
$existing = gh api --method GET "repos/$repo/pulls" -f state=all -f base=main -f "head=$head" --jq '.[0].html_url // empty'
if ($existing) {
    "Already proposed: $existing" >> $env:GITHUB_STEP_SUMMARY
    return
}

$title = "deps: use Microsoft ConPTY $($update.Version) from $($update.Source)"
$refs = @(git ls-remote origin refs/heads/main "refs/heads/$branch")
if ("$env:GITHUB_SHA`trefs/heads/main" -notin $refs) { throw 'main moved during verification. Run ConPTY updates again.' }
git add -- Directory.Packages.props
git diff --cached --check
if ($refs.Count -gt 1) {
    # Recover a run interrupted between push and PR creation without overwriting edits.
    git fetch --no-tags origin "refs/heads/$branch"
    if ((git rev-parse 'FETCH_HEAD^{tree}') -ne (git write-tree)) { throw "Unexpected changes on $branch" }
} else {
    git -c 'user.name=github-actions[bot]' -c 'user.email=41898282+github-actions[bot]@users.noreply.github.com' commit -m $title
    git push origin "HEAD:refs/heads/$branch"
}

# A pull_request run from GITHUB_TOKEN can require manual approval. Dispatch
# CI on the proposed branch directly; its workflow uses only contents: read.
gh workflow run ci.yml --repo $repo --ref $branch
$source = if ($update.Source -eq 'GitHub') {
    'NuGet.org does not yet list this build. Pin the official release asset, tag and SHA-256 together.'
} else {
    'All signed package payloads match on GitHub and NuGet.org. Restore normally and let Dependabot propose future gallery updates.'
}
$body = @"
Current: $($update.Previous). Proposed: $($update.Version) from [Windows Terminal $($update.Tag)](https://github.com/microsoft/terminal/releases/tag/$($update.Tag)).

$source

Verified the Microsoft package author, both x64 Authenticode signatures and the GitHub asset SHA-256: $($update.Sha256).

CI was dispatched on this branch. Review the upstream release notes and CI results before merging.
"@
$url = gh api --method POST "repos/$repo/pulls" -f base=main -f "head=$branch" -f "title=$title" -f "body=$body" --jq '.html_url'
"Opened $url and dispatched CI." >> $env:GITHUB_STEP_SUMMARY
