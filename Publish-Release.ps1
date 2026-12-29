# Run after committing and pushing the verified build to main. Use -DryRun to check only.
param([switch]$DryRun, [string]$Notes)
$ErrorActionPreference = 'Stop'
$repository = 'joshuaschaible/MouseJiggler'
$gh = (Get-Command gh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (-not $gh) { $gh = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe' }
if (-not (Test-Path -LiteralPath $gh -PathType Leaf)) { throw 'Install GitHub CLI before publishing.' }

function Invoke-ReleaseGit {
    $output = & git @args
    if ($LASTEXITCODE -ne 0) { throw "Git check failed: git $args" }
    return $output
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if ((Invoke-ReleaseGit branch --show-current) -cne 'main') { throw 'Check out main before publishing.' }
    $commit = Invoke-ReleaseGit rev-parse --verify HEAD
    if ($commit -notmatch '^[0-9a-f]{40}$') { throw 'Expected the full commit SHA.' }
    $assets = @('MouseJiggler.exe', 'app-build.json')
    Invoke-ReleaseGit ls-files --error-unmatch @assets | Out-Null
    if (Invoke-ReleaseGit status --porcelain=v1 --untracked-files=no) {
        throw 'Commit or restore all tracked changes before publishing.'
    }

    $build = & .\Verify-Installation.ps1 -SkipConnection | ConvertFrom-Json
    if (-not $build.buildVerified -or -not $build.sourceVerified -or $build.appVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
        throw 'A verified build with both source files and a three-part app version is required.'
    }
    $tag = "v$($build.appVersion)"
    if (Invoke-ReleaseGit tag --list $tag) { throw "Tag $tag already exists locally." }
    $refs = @(Invoke-ReleaseGit ls-remote --refs "https://github.com/$repository.git" refs/heads/main "refs/tags/$tag")
    if ($refs -match '\srefs/tags/') { throw "Tag $tag already exists on GitHub." }
    if ($refs -cnotcontains "$commit`trefs/heads/main") { throw "HEAD must match $repository main on GitHub." }

    Write-Output "Verified $repository $tag at $commit"
    if ($DryRun) { return }
    $release = @('release', 'create', $tag) + $assets + @('--repo', "github.com/$repository", '--target', $commit, '--latest', '--title', "Mouse Jiggler $($build.appVersion)")
    if ([string]::IsNullOrWhiteSpace($Notes)) { $release += '--generate-notes' }
    else { $release += @('--notes', $Notes) }
    & $gh @release
    if ($LASTEXITCODE -ne 0) { throw 'Release creation failed. Check GitHub for a partial draft before retrying.' }
}
finally { Pop-Location }
